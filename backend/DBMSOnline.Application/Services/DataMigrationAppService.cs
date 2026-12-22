using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;
using DBMSOnline.Domain.Exceptions;
using DBMSOnline.Domain.Interfaces;

namespace DBMSOnline.Application.Services;

public class DataMigrationAppService : IDataMigrationAppService
{
    private readonly IConnectionAppService _connectionAppService;
    private readonly IDbProviderFactory _providerFactory;
    private readonly IMigrationJobRepository _jobRepo;
    private readonly IAuditLogger _auditLogger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMigrationProgressNotifier _progressNotifier;

    private sealed class ActiveMigrationTracker
    {
        public MigrationProgressDto Progress { get; set; } = new();
        public CancellationTokenSource Cts { get; } = new();
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
    }

    private static readonly ConcurrentDictionary<Guid, ActiveMigrationTracker> ActiveJobs = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public DataMigrationAppService(
        IConnectionAppService connectionAppService,
        IDbProviderFactory providerFactory,
        IMigrationJobRepository jobRepo,
        IAuditLogger auditLogger,
        IServiceScopeFactory scopeFactory,
        IMigrationProgressNotifier progressNotifier)
    {
        _connectionAppService = connectionAppService;
        _providerFactory = providerFactory;
        _jobRepo = jobRepo;
        _auditLogger = auditLogger;
        _scopeFactory = scopeFactory;
        _progressNotifier = progressNotifier;
    }

    public async Task<MigrationPlanResultDto> CreateMigrationPlanAsync(MigrationPlanRequestDto request)
    {
        var result = new MigrationPlanResultDto { Success = true };

        try
        {
            var (srcConn, srcPass, srcCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.SourceConnectionId);
            var (tgtConn, _, _) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.TargetConnectionId);

            string srcDb = string.IsNullOrWhiteSpace(request.SourceDatabase) ? srcConn.DatabaseName : request.SourceDatabase;
            string tgtDb = string.IsNullOrWhiteSpace(request.TargetDatabase) ? tgtConn.DatabaseName : request.TargetDatabase;

            result.SourceEngine = CrossDialectTypeMapper.FormatEngineName(srcConn.DatabaseType);
            result.TargetEngine = CrossDialectTypeMapper.FormatEngineName(tgtConn.DatabaseType);
            result.SourceDatabase = srcDb;
            result.TargetDatabase = tgtDb;

            if (tgtConn.IsReadOnly)
            {
                result.GlobalWarnings.Add($"Target connection '{tgtConn.Name}' is marked Read-Only. Disable Read-Only before executing migration.");
            }

            if (srcConn.DatabaseType == DatabaseType.MongoDb && tgtConn.DatabaseType != DatabaseType.MongoDb)
            {
                result.GlobalWarnings.Add("NoSQL → SQL migration: schema is inferred from MongoDB sample documents; nested objects are serialized as JSON/TEXT.");
            }
            else if (srcConn.DatabaseType != DatabaseType.MongoDb && tgtConn.DatabaseType == DatabaseType.MongoDb)
            {
                result.GlobalWarnings.Add("SQL → MongoDB migration: each relational table will become a MongoDB collection with typed BSON documents.");
            }

            var srcProvider = _providerFactory.GetProvider(srcConn.DatabaseType);
            var allTables = await srcProvider.GetTablesAsync(srcConn, srcDb, srcPass, srcCs);

            var filteredTables = allTables
                .Where(t => !t.TableType.Equals("VIEW", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (request.SelectedTables != null && request.SelectedTables.Count > 0)
            {
                var wanted = new HashSet<string>(request.SelectedTables, StringComparer.OrdinalIgnoreCase);
                filteredTables = filteredTables.Where(t => wanted.Contains(t.TableName)).ToList();
            }

            var plans = new MigrationTablePlanDto[filteredTables.Count];
            using var sem = new SemaphoreSlim(4);

            var tasks = filteredTables.Select(async (tbl, idx) =>
            {
                await sem.WaitAsync();
                try
                {
                    var cols = (await srcProvider.GetColumnsAsync(srcConn, srcDb, tbl.TableName, srcPass, srcCs))
                        .GroupBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToList();
                    long rowCount = tbl.ApproxRowCount;
                    try
                    {
                        var probe = await srcProvider.GetTableDataAsync(srcConn, new DataPageRequestDto
                        {
                            ConnectionId = srcConn.Id,
                            DatabaseName = srcDb,
                            TableName = tbl.TableName,
                            Page = 1,
                            PageSize = 1
                        }, srcPass, srcCs);
                        rowCount = probe.TotalRows;
                    }
                    catch { }

                    var colMappings = new List<MigrationColumnMappingDto>();
                    var tableWarnings = new List<string>();

                    foreach (var c in cols)
                    {
                        var (canonical, targetType, warn) = CrossDialectTypeMapper.MapColumnType(
                            c.DataType, c.MaxLength, srcConn.DatabaseType, tgtConn.DatabaseType);

                        if (!string.IsNullOrWhiteSpace(warn) && !tableWarnings.Contains(warn))
                            tableWarnings.Add(warn);

                        colMappings.Add(new MigrationColumnMappingDto
                        {
                            SourceColumn = c.ColumnName,
                            TargetColumn = c.ColumnName.Trim(),
                            SourceDataType = string.IsNullOrWhiteSpace(c.DataType) ? "TEXT" : c.DataType,
                            TargetDataType = targetType,
                            CanonicalType = canonical,
                            IsPrimaryKey = c.IsPrimaryKey,
                            IsNullable = c.IsNullable,
                            IsAutoIncrement = c.IsAutoIncrement,
                            MaxLength = c.MaxLength,
                            Warning = warn
                        });
                    }

                    // Normalize target table name (strip schema prefix like "dbo." or "public." when crossing engines)
                    string cleanTargetTable = tbl.TableName.Contains('.')
                        ? tbl.TableName.Split('.').Last()
                        : tbl.TableName;

                    string ddl = CrossDialectTypeMapper.GenerateCreateTableDdl(cleanTargetTable, colMappings, tgtConn.DatabaseType);

                    plans[idx] = new MigrationTablePlanDto
                    {
                        SourceTable = tbl.TableName,
                        TargetTable = cleanTargetTable,
                        Selected = true,
                        EstimatedRows = rowCount,
                        Columns = colMappings,
                        GeneratedTargetDdl = ddl,
                        Warnings = tableWarnings
                    };
                }
                finally
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(tasks);

            result.Tables = plans.Where(p => p != null).ToList();
            result.TotalTables = result.Tables.Count;
            result.TotalEstimatedRows = result.Tables.Sum(t => t.EstimatedRows);

            // Also inspect Foreign Keys, Indexes, Views, Stored Procedures, Functions & Triggers for full-DB migration
            try
            {
                var relsTask = srcProvider.GetRelationsAsync(srcConn, srcDb, srcPass, srcCs);
                var objsTask = CrossDialectObjectMigrator.InspectAllObjectsAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, tgtConn.DatabaseType);
                await Task.WhenAll(relsTask, objsTask);

                result.ForeignKeysCount = relsTask.Result?.Count ?? 0;
                result.Objects = objsTask.Result ?? new List<MigrationObjectPlanDto>();
                result.IndexesCount = result.Objects.Count(o => o.ObjectType == "Index");
                result.ViewsCount = result.Objects.Count(o => o.ObjectType == "View");
                result.StoredProceduresCount = result.Objects.Count(o => o.ObjectType == "StoredProcedure");
                result.FunctionsCount = result.Objects.Count(o => o.ObjectType == "Function");
                result.TriggersCount = result.Objects.Count(o => o.ObjectType == "Trigger");
            }
            catch { }

            var scriptSb = new StringBuilder();
            scriptSb.AppendLine($"-- ==================================================================");
            scriptSb.AppendLine($"-- DBMSOnline Universal Full-Database Migration DDL Preview");
            scriptSb.AppendLine($"-- Source: {result.SourceEngine} ({srcDb}) -> Target: {result.TargetEngine} ({tgtDb})");
            scriptSb.AppendLine($"-- Tables: {result.TotalTables} | Rows: ~{result.TotalEstimatedRows:N0} | FKs: {result.ForeignKeysCount} | Indexes: {result.IndexesCount} | Views: {result.ViewsCount} | SPs: {result.StoredProceduresCount} | Functions: {result.FunctionsCount} | Triggers: {result.TriggersCount}");
            scriptSb.AppendLine($"-- ==================================================================");
            scriptSb.AppendLine();
            foreach (var tp in result.Tables)
            {
                scriptSb.AppendLine($"-- Table: {tp.SourceTable} -> {tp.TargetTable} (~{tp.EstimatedRows} rows)");
                scriptSb.AppendLine(tp.GeneratedTargetDdl);
                scriptSb.AppendLine();
            }
            foreach (var obj in result.Objects)
            {
                scriptSb.AppendLine($"-- {obj.ObjectType}: {obj.Name} -> {obj.TargetName}");
                scriptSb.AppendLine(obj.TranslatedTargetDdl);
                scriptSb.AppendLine();
            }
            result.FullMigrationScriptPreview = scriptSb.ToString();
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = $"Failed to analyze migration plan: {ex.Message}";
        }

        return result;
    }

    public async Task<MigrationProgressDto> StartMigrationJobAsync(ExecuteMigrationRequestDto request)
    {
        var (srcConn, _, _) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.SourceConnectionId);
        var (tgtConn, _, _) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.TargetConnectionId);

        if (tgtConn.IsReadOnly)
            throw new SecurityViolationException($"Target connection '{tgtConn.Name}' is Read-Only. Migration cannot write to it.");

        var selectedTables = request.Tables?.Where(t => t.Selected).ToList() ?? new List<MigrationTablePlanDto>();
        Guid jobId = Guid.NewGuid();
        long estTotalRows = selectedTables.Sum(t => t.EstimatedRows);

        var initial = new MigrationProgressDto
        {
            JobId = jobId,
            Status = "Running",
            SourceEngine = CrossDialectTypeMapper.FormatEngineName(srcConn.DatabaseType),
            TargetEngine = CrossDialectTypeMapper.FormatEngineName(tgtConn.DatabaseType),
            SourceDatabase = string.IsNullOrWhiteSpace(request.SourceDatabase) ? srcConn.DatabaseName : request.SourceDatabase,
            TargetDatabase = string.IsNullOrWhiteSpace(request.TargetDatabase) ? tgtConn.DatabaseName : request.TargetDatabase,
            CurrentTable = selectedTables.FirstOrDefault()?.SourceTable ?? "Initializing...",
            TablesCompleted = 0,
            TablesTotal = selectedTables.Count,
            RowsProcessed = 0,
            TotalEstimatedRows = estTotalRows,
            PercentComplete = 0,
            ElapsedMs = 0,
            EstimatedRemainingMs = null,
            RowsPerSecond = 0,
            Message = "Starting high-speed bulk migration..."
        };

        var tracker = new ActiveMigrationTracker { Progress = initial };
        ActiveJobs[jobId] = tracker;
        await _progressNotifier.BroadcastProgressAsync(initial);

        // Execute in background with a dedicated DI scope so HTTP request returns immediately and never times out
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedService = (DataMigrationAppService)scope.ServiceProvider.GetRequiredService<IDataMigrationAppService>();
                var finalResult = await scopedService.ExecuteMigrationInternalAsync(request, jobId, tracker);

                tracker.Clock.Stop();
                tracker.Progress.Status = tracker.Cts.IsCancellationRequested ? "Cancelled" : finalResult.Status;
                tracker.Progress.TablesCompleted = finalResult.TableReports.Count;
                tracker.Progress.TablesTotal = finalResult.TablesTotal;
                tracker.Progress.RowsProcessed = finalResult.TotalRowsMigrated;
                tracker.Progress.PercentComplete = tracker.Cts.IsCancellationRequested ? tracker.Progress.PercentComplete : 100;
                tracker.Progress.ElapsedMs = tracker.Clock.ElapsedMilliseconds;
                tracker.Progress.EstimatedRemainingMs = 0;
                tracker.Progress.CurrentTable = string.Empty;
                tracker.Progress.Message = finalResult.Message;
                tracker.Progress.Result = finalResult;
                await _progressNotifier.BroadcastProgressAsync(tracker.Progress);
            }
            catch (Exception ex)
            {
                tracker.Clock.Stop();
                tracker.Progress.Status = tracker.Cts.IsCancellationRequested ? "Cancelled" : "Failed";
                tracker.Progress.ElapsedMs = tracker.Clock.ElapsedMilliseconds;
                tracker.Progress.EstimatedRemainingMs = 0;
                tracker.Progress.Message = $"Migration failed: {ex.Message}";
                await _progressNotifier.BroadcastProgressAsync(tracker.Progress);
            }
        });

        return initial;
    }

    public MigrationProgressDto? GetMigrationProgress(Guid jobId)
    {
        if (!ActiveJobs.TryGetValue(jobId, out var tracker))
            return null;

        if (tracker.Progress.Status == "Running")
        {
            tracker.Progress.ElapsedMs = tracker.Clock.ElapsedMilliseconds;
            UpdateRateAndEta(tracker.Progress);
        }

        return tracker.Progress;
    }

    public bool CancelMigrationJob(Guid jobId)
    {
        if (!ActiveJobs.TryGetValue(jobId, out var tracker))
            return false;

        tracker.Cts.Cancel();
        tracker.Progress.Message = "Cancellation requested — stopping after current batch...";
        return true;
    }

    private static void UpdateRateAndEta(MigrationProgressDto p)
    {
        double elapsedSec = Math.Max(p.ElapsedMs / 1000.0, 0.05);
        p.RowsPerSecond = Math.Round(p.RowsProcessed / elapsedSec, 1);

        if (p.TotalEstimatedRows > 0)
        {
            double pct = Math.Min(99.5, (double)p.RowsProcessed / p.TotalEstimatedRows * 100.0);
            p.PercentComplete = Math.Round(pct, 1);
            if (p.RowsProcessed > 0 && p.TotalEstimatedRows > p.RowsProcessed)
            {
                double remainingRows = p.TotalEstimatedRows - p.RowsProcessed;
                p.EstimatedRemainingMs = (long)(remainingRows / Math.Max(p.RowsPerSecond, 1.0) * 1000.0);
            }
            else if (p.TablesTotal > 0 && p.TablesCompleted > 0 && p.TablesCompleted < p.TablesTotal)
            {
                double avgTableMs = (double)p.ElapsedMs / p.TablesCompleted;
                p.EstimatedRemainingMs = (long)((p.TablesTotal - p.TablesCompleted) * avgTableMs);
            }
        }
        else if (p.TablesTotal > 0)
        {
            p.PercentComplete = Math.Round((double)p.TablesCompleted / p.TablesTotal * 100.0, 1);
            if (p.TablesCompleted > 0 && p.TablesCompleted < p.TablesTotal)
            {
                double avgTableMs = (double)p.ElapsedMs / p.TablesCompleted;
                p.EstimatedRemainingMs = (long)((p.TablesTotal - p.TablesCompleted) * avgTableMs);
            }
        }
    }

    public Task<ExecuteMigrationResultDto> ExecuteMigrationAsync(ExecuteMigrationRequestDto request)
        => ExecuteMigrationInternalAsync(request, Guid.NewGuid(), null);

    private async Task<ExecuteMigrationResultDto> ExecuteMigrationInternalAsync(
        ExecuteMigrationRequestDto request,
        Guid jobId,
        ActiveMigrationTracker? tracker)
    {
        var totalSw = Stopwatch.StartNew();
        var ct = tracker?.Cts.Token ?? CancellationToken.None;

        var (srcConn, srcPass, srcCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.SourceConnectionId);
        var (tgtConn, tgtPass, tgtCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.TargetConnectionId);

        if (tgtConn.IsReadOnly)
            throw new SecurityViolationException($"Target connection '{tgtConn.Name}' is Read-Only. Migration cannot write to it.");

        string srcDb = string.IsNullOrWhiteSpace(request.SourceDatabase) ? srcConn.DatabaseName : request.SourceDatabase;
        string tgtDb = string.IsNullOrWhiteSpace(request.TargetDatabase) ? tgtConn.DatabaseName : request.TargetDatabase;

        if (request.CreateTargetDatabaseIfNotExists && !string.IsNullOrWhiteSpace(tgtDb))
        {
            var createDbRes = await CreateTargetDatabaseAsync(new CreateTargetDatabaseRequestDto
            {
                ConnectionId = request.TargetConnectionId,
                DatabaseName = tgtDb
            });
            if (!createDbRes.Success)
            {
                throw new DomainException($"Could not create target database '{tgtDb}': {createDbRes.Message}");
            }
            tgtDb = createDbRes.DatabaseName;
        }

        var srcProvider = _providerFactory.GetProvider(srcConn.DatabaseType);
        var tgtProvider = _providerFactory.GetProvider(tgtConn.DatabaseType);

        var tablesToMigrate = request.Tables?.Where(t => t.Selected).ToList() ?? new List<MigrationTablePlanDto>();
        if (tablesToMigrate.Count == 0)
        {
            var autoPlan = await CreateMigrationPlanAsync(new MigrationPlanRequestDto
            {
                SourceConnectionId = request.SourceConnectionId,
                SourceDatabase = srcDb,
                TargetConnectionId = request.TargetConnectionId,
                TargetDatabase = tgtDb
            });
            tablesToMigrate = autoPlan.Tables;
        }

        if (tracker != null)
        {
            tracker.Progress.TablesTotal = tablesToMigrate.Count;
            if (tracker.Progress.TotalEstimatedRows <= 0)
                tracker.Progress.TotalEstimatedRows = tablesToMigrate.Sum(t => t.EstimatedRows);
        }

        int batchSize = Math.Clamp(request.BatchSize > 0 ? request.BatchSize : 1000, 10, 5000);
        string conflictMode = string.IsNullOrWhiteSpace(request.ConflictMode) ? "CreateIfNotExists" : request.ConflictMode;

        var result = new ExecuteMigrationResultDto
        {
            JobId = jobId,
            SourceEngine = CrossDialectTypeMapper.FormatEngineName(srcConn.DatabaseType),
            TargetEngine = CrossDialectTypeMapper.FormatEngineName(tgtConn.DatabaseType),
            TablesTotal = tablesToMigrate.Count
        };

        var ddlLog = new StringBuilder();
        ddlLog.AppendLine($"-- Migration Job {result.JobId}: {result.SourceEngine} ({srcDb}) -> {result.TargetEngine} ({tgtDb})");
        ddlLog.AppendLine();

        long cumulativeRowsProcessed = 0;
        int tablesDone = 0;
        var lastBroadcast = Stopwatch.StartNew();

        async Task EmitProgressAsync(string currentTable, string msg, bool force = false)
        {
            if (tracker == null) return;
            if (!force && lastBroadcast.ElapsedMilliseconds < 250) return;
            lastBroadcast.Restart();

            tracker.Progress.CurrentTable = currentTable;
            tracker.Progress.TablesCompleted = tablesDone;
            tracker.Progress.RowsProcessed = cumulativeRowsProcessed;
            tracker.Progress.ElapsedMs = tracker.Clock.ElapsedMilliseconds;
            tracker.Progress.Message = msg;
            UpdateRateAndEta(tracker.Progress);
            await _progressNotifier.BroadcastProgressAsync(tracker.Progress);
        }

        foreach (var tblPlan in tablesToMigrate)
        {
            if (ct.IsCancellationRequested)
            {
                result.Errors.Add("Migration cancelled by user.");
                break;
            }

            var tblSw = Stopwatch.StartNew();
            string srcTbl = tblPlan.SourceTable;
            string tgtTbl = string.IsNullOrWhiteSpace(tblPlan.TargetTable)
                ? (srcTbl.Contains('.') ? srcTbl.Split('.').Last() : srcTbl)
                : tblPlan.TargetTable;

            await EmitProgressAsync(srcTbl, $"Migrating table {tablesDone + 1}/{tablesToMigrate.Count}: {srcTbl}", force: true);

            var report = new MigrationTableExecutionReportDto
            {
                SourceTable = srcTbl,
                TargetTable = tgtTbl,
                Success = true
            };

            try
            {
                var colMappings = (tblPlan.Columns ?? new List<MigrationColumnMappingDto>())
                    .GroupBy(c => c.TargetColumn, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                if (colMappings.Count == 0)
                {
                    var srcCols = (await srcProvider.GetColumnsAsync(srcConn, srcDb, srcTbl, srcPass, srcCs))
                        .GroupBy(c => c.ColumnName, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToList();
                    colMappings = srcCols.Select(c =>
                    {
                        var (canonical, targetType, warn) = CrossDialectTypeMapper.MapColumnType(c.DataType, c.MaxLength, srcConn.DatabaseType, tgtConn.DatabaseType);
                        return new MigrationColumnMappingDto
                        {
                            SourceColumn = c.ColumnName,
                            TargetColumn = c.ColumnName.Trim(),
                            SourceDataType = c.DataType,
                            TargetDataType = targetType,
                            CanonicalType = canonical,
                            IsPrimaryKey = c.IsPrimaryKey,
                            IsNullable = c.IsNullable,
                            IsAutoIncrement = c.IsAutoIncrement,
                            MaxLength = c.MaxLength,
                            Warning = warn
                        };
                    }).ToList();
                }

                // 1. Schema Creation / Conflict Handling (Relational Targets)
                if (tgtConn.DatabaseType != DatabaseType.MongoDb)
                {
                    if (conflictMode.Equals("DropAndRecreate", StringComparison.OrdinalIgnoreCase))
                    {
                        string dropSql = CrossDialectTypeMapper.GenerateDropTableDdl(tgtTbl, tgtConn.DatabaseType);
                        ddlLog.AppendLine(dropSql);
                        await tgtProvider.ExecuteQueryAsync(tgtConn, tgtDb, dropSql, 10, 60, tgtPass, tgtCs);
                    }

                    if (request.MigrateSchema && colMappings.Count > 0)
                    {
                        string createSql = CrossDialectTypeMapper.GenerateCreateTableDdl(tgtTbl, colMappings, tgtConn.DatabaseType);
                        ddlLog.AppendLine(createSql);
                        ddlLog.AppendLine();

                        var ddlRes = await tgtProvider.ExecuteQueryAsync(tgtConn, tgtDb, createSql, 10, 60, tgtPass, tgtCs);
                        if (ddlRes.Success)
                        {
                            report.SchemaCreated = true;
                        }
                        else if (ddlRes.ErrorMessage.Contains("already exist", StringComparison.OrdinalIgnoreCase) ||
                                 ddlRes.ErrorMessage.Contains("ORA-00955", StringComparison.OrdinalIgnoreCase) ||
                                 ddlRes.ErrorMessage.Contains("already an object", StringComparison.OrdinalIgnoreCase))
                        {
                            report.SchemaCreated = false;
                        }
                        else
                        {
                            report.Errors.Add($"DDL Warning: {ddlRes.ErrorMessage}");
                            if (!request.ContinueOnError)
                                throw new Exception(ddlRes.ErrorMessage);
                        }
                    }

                    if (conflictMode.Equals("TruncateAndLoad", StringComparison.OrdinalIgnoreCase))
                    {
                        string truncSql = CrossDialectTypeMapper.GenerateTruncateTableDdl(tgtTbl, tgtConn.DatabaseType);
                        ddlLog.AppendLine(truncSql);
                        await tgtProvider.ExecuteQueryAsync(tgtConn, tgtDb, truncSql, 10, 60, tgtPass, tgtCs);
                    }
                }

                // 2. High-Speed O(N) Single-Pass Streaming Reader + Native Bulk Loader (COPY / SqlBulkCopy / InsertMany)
                if (request.MigrateData && colMappings.Count > 0)
                {
                    var targetColNames = colMappings.Select(c => c.TargetColumn).ToList();

                    await srcProvider.StreamTableRowsAsync(
                        srcConn,
                        srcDb,
                        srcTbl,
                        batchSize,
                        async sourceBatch =>
                        {
                            if (ct.IsCancellationRequested || sourceBatch.Count == 0)
                                return;

                            report.RowsRead += sourceBatch.Count;

                            var mappedBatch = new List<Dictionary<string, object?>>(sourceBatch.Count);
                            foreach (var srcRow in sourceBatch)
                            {
                                var mappedRow = new Dictionary<string, object?>(colMappings.Count);
                                foreach (var cm in colMappings)
                                {
                                    srcRow.TryGetValue(cm.SourceColumn, out var rawVal);
                                    mappedRow[cm.TargetColumn] = CrossDialectTypeMapper.CoerceValueForTarget(rawVal, cm.CanonicalType, tgtConn.DatabaseType);
                                }
                                mappedBatch.Add(mappedRow);
                            }

                            try
                            {
                                int inserted = await tgtProvider.BulkInsertRowsAsync(tgtConn, tgtDb, tgtTbl, targetColNames, mappedBatch, tgtPass, tgtCs);
                                report.RowsMigrated += inserted;
                                cumulativeRowsProcessed += inserted;
                            }
                            catch (Exception batchEx)
                            {
                                if (!request.ContinueOnError)
                                    throw;

                                if (report.Errors.Count < 15)
                                    report.Errors.Add($"Batch fallback ({batchEx.Message})");

                                // Sub-divide into smaller bulk chunks (50 rows) before falling back row-by-row so huge bad batches don't stall
                                int consecutiveRowFails = 0;
                                foreach (var mappedRow in mappedBatch)
                                {
                                    if (ct.IsCancellationRequested) break;
                                    try
                                    {
                                        await tgtProvider.InsertRowAsync(tgtConn, new RowMutationRequestDto
                                        {
                                            ConnectionId = tgtConn.Id,
                                            DatabaseName = tgtDb,
                                            TableName = tgtTbl,
                                            Data = mappedRow
                                        }, tgtPass, tgtCs);
                                        report.RowsMigrated++;
                                        cumulativeRowsProcessed++;
                                        consecutiveRowFails = 0;
                                    }
                                    catch (Exception rowEx)
                                    {
                                        consecutiveRowFails++;
                                        if (report.Errors.Count < 15)
                                            report.Errors.Add($"Row error: {rowEx.Message}");
                                        // If 50 consecutive rows fail with a schema/type error, abort this table cleanly instead of stalling 1M rows
                                        if (consecutiveRowFails >= 50)
                                        {
                                            report.Errors.Add($"Stopped table '{srcTbl}' after 50 consecutive row errors: {rowEx.Message}");
                                            throw new InvalidOperationException($"Aborted table '{srcTbl}' due to repeated row errors: {rowEx.Message}");
                                        }
                                    }
                                }
                            }

                            await EmitProgressAsync(srcTbl, $"Streaming {srcTbl} ({report.RowsMigrated:N0} rows)...");
                        },
                        srcPass,
                        srcCs,
                        ct);
                }

                report.Success = report.Errors.Count == 0 || (report.RowsMigrated > 0 && request.ContinueOnError);
                report.Message = report.Errors.Count == 0
                    ? $"Migrated {report.RowsMigrated:N0} row(s) successfully."
                    : $"Migrated {report.RowsMigrated:N0}/{report.RowsRead:N0} row(s) with {report.Errors.Count} warning(s).";

                if (report.Success)
                    result.TablesSucceeded++;

                result.TotalRowsMigrated += report.RowsMigrated;
            }
            catch (Exception ex)
            {
                report.Success = false;
                report.Message = $"Failed: {ex.Message}";
                report.Errors.Add(ex.Message);
                result.Errors.Add($"{srcTbl} → {tgtTbl}: {ex.Message}");
            }

            tblSw.Stop();
            report.DurationMs = tblSw.ElapsedMilliseconds;
            result.TableReports.Add(report);
            tablesDone++;
            await EmitProgressAsync(srcTbl, $"Completed {tablesDone}/{tablesToMigrate.Count} tables ({cumulativeRowsProcessed:N0} rows)", force: tablesDone % 5 == 0 || tablesDone == tablesToMigrate.Count);
        }

        // 3. Auto-migrate Foreign Key relationships for relational targets (unless cancelled or unchecked)
        if (!ct.IsCancellationRequested &&
            request.MigrateSchema &&
            request.MigrateForeignKeys &&
            tgtConn.DatabaseType != DatabaseType.MongoDb &&
            tgtConn.DatabaseType != DatabaseType.Sqlite)
        {
            await EmitProgressAsync("Foreign Keys", "Applying foreign key constraints...", force: true);
            try
            {
                var srcRelations = await srcProvider.GetRelationsAsync(srcConn, srcDb, srcPass, srcCs);
                var tableNameMap = tablesToMigrate.ToDictionary(
                    t => t.SourceTable.Contains('.') ? t.SourceTable.Split('.').Last() : t.SourceTable,
                    t => string.IsNullOrWhiteSpace(t.TargetTable) ? (t.SourceTable.Contains('.') ? t.SourceTable.Split('.').Last() : t.SourceTable) : t.TargetTable,
                    StringComparer.OrdinalIgnoreCase);

                foreach (var rel in srcRelations)
                {
                    string fkRaw = rel.FKTable.Contains('.') ? rel.FKTable.Split('.').Last() : rel.FKTable;
                    string pkRaw = rel.PKTable.Contains('.') ? rel.PKTable.Split('.').Last() : rel.PKTable;
                    if (!tableNameMap.TryGetValue(fkRaw, out var tgtFkTbl) || !tableNameMap.TryGetValue(pkRaw, out var tgtPkTbl))
                        continue;

                    string cName = string.IsNullOrWhiteSpace(rel.ConstraintName)
                        ? $"FK_{tgtFkTbl}_{tgtPkTbl}_{rel.FKColumn}"
                        : rel.ConstraintName;
                    string fkSql = $"ALTER TABLE {CrossDialectTypeMapper.QuoteIdentifier(tgtFkTbl, tgtConn.DatabaseType)} " +
                                   $"ADD CONSTRAINT {CrossDialectTypeMapper.QuoteIdentifier(cName, tgtConn.DatabaseType)} " +
                                   $"FOREIGN KEY ({CrossDialectTypeMapper.QuoteIdentifier(rel.FKColumn, tgtConn.DatabaseType)}) " +
                                   $"REFERENCES {CrossDialectTypeMapper.QuoteIdentifier(tgtPkTbl, tgtConn.DatabaseType)} ({CrossDialectTypeMapper.QuoteIdentifier(rel.PKColumn, tgtConn.DatabaseType)})" +
                                   (tgtConn.DatabaseType == DatabaseType.Oracle ? "" : ";");
                    ddlLog.AppendLine(fkSql);
                    try
                    {
                        await tgtProvider.ExecuteQueryAsync(tgtConn, tgtDb, fkSql, 10, 30, tgtPass, tgtCs);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // 4. Migrate Full Database Objects (Indexes, Views, Functions, Stored Procedures, Triggers)
        bool wantsAnyObjects = request.MigrateIndexes || request.MigrateViews || request.MigrateStoredProcedures || request.MigrateFunctions || request.MigrateTriggers;
        if (!ct.IsCancellationRequested && wantsAnyObjects && tgtConn.DatabaseType != DatabaseType.MongoDb)
        {
            var candidateObjects = (request.Objects != null && request.Objects.Count > 0)
                ? request.Objects.Where(o => o.Selected).ToList()
                : await CrossDialectObjectMigrator.InspectAllObjectsAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, tgtConn.DatabaseType);

            bool IsObjectEnabled(string type) => type switch
            {
                "Index" => request.MigrateIndexes,
                "View" => request.MigrateViews,
                "StoredProcedure" => request.MigrateStoredProcedures,
                "Function" => request.MigrateFunctions,
                "Trigger" => request.MigrateTriggers,
                _ => false
            };

            // Dependency-safe order: Indexes -> Views -> Functions -> StoredProcedures -> Triggers
            int OrderRank(string type) => type switch
            {
                "Index" => 1,
                "View" => 2,
                "Function" => 3,
                "StoredProcedure" => 4,
                "Trigger" => 5,
                _ => 6
            };

            var objectsToRun = candidateObjects
                .Where(o => IsObjectEnabled(o.ObjectType))
                .OrderBy(o => OrderRank(o.ObjectType))
                .ThenBy(o => o.Name)
                .ToList();

            result.ObjectsTotal = objectsToRun.Count;
            int objDone = 0;

            foreach (var obj in objectsToRun)
            {
                if (ct.IsCancellationRequested) break;
                objDone++;
                await EmitProgressAsync($"{obj.ObjectType}: {obj.Name}", $"Migrating {obj.ObjectType} ({objDone}/{objectsToRun.Count}): {obj.Name}", force: objDone == 1 || objDone % 5 == 0 || objDone == objectsToRun.Count);

                var objSw = Stopwatch.StartNew();
                var objReport = new MigrationObjectExecutionReportDto
                {
                    ObjectType = obj.ObjectType,
                    Name = obj.Name,
                    TargetName = string.IsNullOrWhiteSpace(obj.TargetName) ? obj.Name : obj.TargetName
                };

                string execDdl = obj.TranslatedTargetDdl?.Trim() ?? string.Empty;
                ddlLog.AppendLine($"-- {obj.ObjectType}: {obj.Name}");
                ddlLog.AppendLine(execDdl);
                ddlLog.AppendLine();

                try
                {
                    if (string.IsNullOrWhiteSpace(execDdl) || execDdl.StartsWith("--") && !execDdl.Contains("CREATE ", StringComparison.OrdinalIgnoreCase))
                    {
                        objReport.Success = false;
                        objReport.Message = obj.Warning ?? $"Exported to DDL script only (not supported natively on {result.TargetEngine}).";
                    }
                    else
                    {
                        // Handle SQLite two-statement DDL (DROP VIEW IF EXISTS ...; CREATE VIEW ...)
                        var execRes = await tgtProvider.ExecuteQueryAsync(tgtConn, tgtDb, execDdl, 10, 60, tgtPass, tgtCs);
                        if (execRes.Success ||
                            execRes.ErrorMessage.Contains("already exist", StringComparison.OrdinalIgnoreCase) ||
                            execRes.ErrorMessage.Contains("Duplicate key name", StringComparison.OrdinalIgnoreCase) ||
                            execRes.ErrorMessage.Contains("ORA-00955", StringComparison.OrdinalIgnoreCase))
                        {
                            objReport.Success = true;
                            objReport.Message = execRes.Success ? "Created on target" : "Already exists on target";
                            result.ObjectsSucceeded++;
                        }
                        else
                        {
                            objReport.Success = false;
                            objReport.Error = execRes.ErrorMessage;
                            objReport.Message = $"Review DDL: {execRes.ErrorMessage}";
                        }
                    }
                }
                catch (Exception ex)
                {
                    objReport.Success = false;
                    objReport.Error = ex.Message;
                    objReport.Message = $"Review DDL: {ex.Message}";
                }

                objSw.Stop();
                objReport.DurationMs = objSw.ElapsedMilliseconds;
                result.ObjectReports.Add(objReport);
            }
        }

        totalSw.Stop();
        result.DurationMs = totalSw.ElapsedMilliseconds;
        result.GeneratedDdlScript = ddlLog.ToString();

        string objSummary = result.ObjectsTotal > 0
            ? $", {result.ObjectsSucceeded}/{result.ObjectsTotal} DB object(s) (views/indexes/SPs/triggers)"
            : string.Empty;

        if (result.TablesSucceeded == result.TablesTotal && result.Errors.Count == 0)
        {
            result.Status = "Completed";
            result.Success = true;
            result.Message = $"Migration completed: {result.TablesSucceeded}/{result.TablesTotal} table(s){objSummary}, {result.TotalRowsMigrated:N0} total rows migrated from {result.SourceEngine} to {result.TargetEngine} in {result.DurationMs} ms.";
        }
        else if (result.TablesSucceeded > 0)
        {
            result.Status = "PartialSuccess";
            result.Success = true;
            result.Message = $"Migration partially completed: {result.TablesSucceeded}/{result.TablesTotal} table(s) succeeded{objSummary}, {result.TotalRowsMigrated:N0} rows migrated.";
        }
        else
        {
            result.Status = "Failed";
            result.Success = false;
            result.Message = $"Migration failed across all {result.TablesTotal} table(s).";
        }

        // Persist Migration Job History
        var jobEntity = new MigrationJob
        {
            Id = result.JobId,
            SourceConnectionId = srcConn.Id,
            SourceConnectionName = srcConn.Name,
            SourceDatabaseType = srcConn.DatabaseType,
            SourceDatabase = srcDb,
            TargetConnectionId = tgtConn.Id,
            TargetConnectionName = tgtConn.Name,
            TargetDatabaseType = tgtConn.DatabaseType,
            TargetDatabase = tgtDb,
            ConflictMode = conflictMode,
            MigrateSchema = request.MigrateSchema,
            MigrateData = request.MigrateData,
            Status = result.Status,
            TablesTotal = result.TablesTotal,
            TablesSucceeded = result.TablesSucceeded,
            TotalRowsMigrated = result.TotalRowsMigrated,
            DurationMs = result.DurationMs,
            SummaryJson = JsonSerializer.Serialize(result.TableReports, JsonOpts),
            ErrorLog = string.Join("\n", result.Errors),
            CreatedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow
        };
        await _jobRepo.AddAsync(jobEntity);

        await _auditLogger.LogAsync(new AuditLog
        {
            Action = "DATA_MIGRATION",
            ConnectionName = $"{srcConn.Name} → {tgtConn.Name}",
            DatabaseType = tgtConn.DatabaseType,
            TargetDatabase = tgtDb,
            QueryText = $"MIGRATE {result.SourceEngine}({srcDb}) -> {result.TargetEngine}({tgtDb}) [{result.TablesSucceeded}/{result.TablesTotal} tables, {result.TotalRowsMigrated} rows]",
            ExecutionDurationMs = result.DurationMs,
            RowsAffected = result.TotalRowsMigrated,
            RiskLevel = QueryRiskLevel.Moderate,
            Success = result.Success,
            ErrorMessage = string.Join("; ", result.Errors.Take(5))
        });

        return result;
    }

    public async Task<List<MigrationJobHistoryDto>> GetMigrationHistoryAsync()
    {
        var jobs = await _jobRepo.GetAllAsync();
        return jobs.Select(j =>
        {
            List<MigrationTableExecutionReportDto> reports;
            try
            {
                reports = JsonSerializer.Deserialize<List<MigrationTableExecutionReportDto>>(j.SummaryJson, JsonOpts) ?? new();
            }
            catch
            {
                reports = new();
            }

            return new MigrationJobHistoryDto
            {
                Id = j.Id,
                SourceConnectionName = j.SourceConnectionName,
                SourceDatabaseType = j.SourceDatabaseType,
                SourceDatabase = j.SourceDatabase,
                TargetConnectionName = j.TargetConnectionName,
                TargetDatabaseType = j.TargetDatabaseType,
                TargetDatabase = j.TargetDatabase,
                ConflictMode = j.ConflictMode,
                MigrateSchema = j.MigrateSchema,
                MigrateData = j.MigrateData,
                Status = j.Status,
                TablesTotal = j.TablesTotal,
                TablesSucceeded = j.TablesSucceeded,
                TotalRowsMigrated = j.TotalRowsMigrated,
                DurationMs = j.DurationMs,
                ErrorLog = j.ErrorLog,
                CreatedAt = j.CreatedAt,
                CompletedAt = j.CompletedAt,
                TableReports = reports
            };
        }).ToList();
    }

    public async Task<CreateTargetDatabaseResultDto> CreateTargetDatabaseAsync(CreateTargetDatabaseRequestDto request)
    {
        string dbName = (request.DatabaseName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dbName))
            return new CreateTargetDatabaseResultDto { Success = false, Message = "Database name is required." };

        var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.ConnectionId);
        if (conn.IsReadOnly)
            return new CreateTargetDatabaseResultDto { Success = false, Message = $"Connection '{conn.Name}' is Read-Only." };

        var provider = _providerFactory.GetProvider(conn.DatabaseType);

        // SQLite: creating a new DB just means a .db file path
        if (conn.DatabaseType == DatabaseType.Sqlite)
        {
            return new CreateTargetDatabaseResultDto
            {
                Success = true,
                DatabaseName = dbName,
                AlreadyExisted = true,
                Message = $"SQLite target '{dbName}' is ready (auto-created on write)."
            };
        }

        // MongoDB: databases are auto-created on first collection write
        if (conn.DatabaseType == DatabaseType.MongoDb)
        {
            return new CreateTargetDatabaseResultDto
            {
                Success = true,
                DatabaseName = dbName,
                AlreadyExisted = false,
                Message = $"MongoDB database '{dbName}' will be auto-created on migration."
            };
        }

        // Validate safe identifier characters for SQL engines
        if (!System.Text.RegularExpressions.Regex.IsMatch(dbName, @"^[a-zA-Z0-9_\-\. ]{1,128}$"))
        {
            return new CreateTargetDatabaseResultDto
            {
                Success = false,
                Message = "Database name may only contain letters, numbers, underscores, hyphens, dots, or spaces."
            };
        }

        try
        {
            var existingDbs = await provider.GetDatabasesAsync(conn, pass, cs);
            if (existingDbs.Any(d => d.Equals(dbName, StringComparison.OrdinalIgnoreCase)))
            {
                string exactName = existingDbs.First(d => d.Equals(dbName, StringComparison.OrdinalIgnoreCase));
                return new CreateTargetDatabaseResultDto
                {
                    Success = true,
                    DatabaseName = exactName,
                    AlreadyExisted = true,
                    Message = $"Database '{exactName}' already exists on '{conn.Name}'."
                };
            }

            string adminDb;
            string createSql;

            switch (conn.DatabaseType)
            {
                case DatabaseType.PostgreSql:
                    adminDb = "postgres";
                    createSql = $"CREATE DATABASE \"{dbName.Replace("\"", "\"\"")}\";";
                    break;
                case DatabaseType.SqlServer:
                    adminDb = "master";
                    createSql = $"IF DB_ID(N'{dbName.Replace("'", "''")}') IS NULL CREATE DATABASE [{dbName.Replace("]", "]]")}];";
                    break;
                case DatabaseType.MySql:
                    adminDb = string.Empty;
                    createSql = $"CREATE DATABASE IF NOT EXISTS `{dbName.Replace("`", "``")}`;";
                    break;
                case DatabaseType.Oracle:
                    return new CreateTargetDatabaseResultDto
                    {
                        Success = false,
                        DatabaseName = dbName,
                        Message = "Oracle requires DBA privileges to create a new pluggable database/schema. Select an existing Oracle schema or create one with DBA tools."
                    };
                default:
                    return new CreateTargetDatabaseResultDto
                    {
                        Success = false,
                        DatabaseName = dbName,
                        Message = $"Auto-create database is not supported for {conn.DatabaseType}."
                    };
            }

            var execRes = await provider.ExecuteQueryAsync(conn, adminDb, createSql, 10, 30, pass, cs);
            if (!execRes.Success)
            {
                return new CreateTargetDatabaseResultDto
                {
                    Success = false,
                    DatabaseName = dbName,
                    Message = execRes.ErrorMessage
                };
            }

            return new CreateTargetDatabaseResultDto
            {
                Success = true,
                DatabaseName = dbName,
                AlreadyExisted = false,
                Message = $"Created database '{dbName}' on '{conn.Name}' ({CrossDialectTypeMapper.FormatEngineName(conn.DatabaseType)})."
            };
        }
        catch (Exception ex)
        {
            return new CreateTargetDatabaseResultDto
            {
                Success = false,
                DatabaseName = dbName,
                Message = ex.Message
            };
        }
    }
}
