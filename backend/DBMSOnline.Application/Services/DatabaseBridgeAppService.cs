using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;
using DBMSOnline.Domain.Exceptions;
using DBMSOnline.Domain.Interfaces;

namespace DBMSOnline.Application.Services;

public class DatabaseBridgeAppService : IDatabaseBridgeAppService
{
    private readonly IDatabaseBridgeRepository _bridgeRepo;
    private readonly IConnectionAppService _connectionAppService;
    private readonly IDbProviderFactory _providerFactory;
    private readonly IFederatedQueryExecutor _federatedExecutor;
    private readonly IAuditLogger _auditLogger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public DatabaseBridgeAppService(
        IDatabaseBridgeRepository bridgeRepo,
        IConnectionAppService connectionAppService,
        IDbProviderFactory providerFactory,
        IFederatedQueryExecutor federatedExecutor,
        IAuditLogger auditLogger)
    {
        _bridgeRepo = bridgeRepo;
        _connectionAppService = connectionAppService;
        _providerFactory = providerFactory;
        _federatedExecutor = federatedExecutor;
        _auditLogger = auditLogger;
    }

    public async Task<List<DatabaseBridgeDto>> GetAllBridgesAsync()
    {
        var bridges = await _bridgeRepo.GetAllAsync();
        var connections = await _connectionAppService.GetAllConnectionsAsync();
        var connMap = connections.ToDictionary(c => c.Id);

        return bridges.Select(b => MapToDto(b, connMap)).ToList();
    }

    public async Task<DatabaseBridgeDto> SaveBridgeAsync(CreateBridgeRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainException("Bridge name is required.");
        if (request.SourceConnectionId == Guid.Empty || request.TargetConnectionId == Guid.Empty)
            throw new DomainException("Both Source and Target connections must be selected.");

        DatabaseBridge entity;
        bool isUpdate = false;

        if (request.Id.HasValue && request.Id.Value != Guid.Empty)
        {
            var existing = await _bridgeRepo.GetByIdAsync(request.Id.Value);
            if (existing != null)
            {
                entity = existing;
                isUpdate = true;
            }
            else
            {
                entity = new DatabaseBridge { Id = request.Id.Value };
            }
        }
        else
        {
            entity = new DatabaseBridge();
        }

        entity.Name = request.Name.Trim();
        entity.Description = request.Description?.Trim() ?? string.Empty;
        entity.SourceConnectionId = request.SourceConnectionId;
        entity.SourceDatabase = request.SourceDatabase?.Trim() ?? string.Empty;
        entity.TargetConnectionId = request.TargetConnectionId;
        entity.TargetDatabase = request.TargetDatabase?.Trim() ?? string.Empty;
        entity.SyncDirection = string.IsNullOrWhiteSpace(request.SyncDirection) ? "OneWay" : request.SyncDirection;
        entity.TableMappingsJson = JsonSerializer.Serialize(request.TableMappings ?? new List<BridgeTableMappingDto>(), JsonOpts);
        entity.Status = "Active";

        if (isUpdate)
            await _bridgeRepo.UpdateAsync(entity);
        else
            await _bridgeRepo.AddAsync(entity);

        var connections = await _connectionAppService.GetAllConnectionsAsync();
        return MapToDto(entity, connections.ToDictionary(c => c.Id));
    }

    public async Task<bool> DeleteBridgeAsync(Guid id)
    {
        var bridge = await _bridgeRepo.GetByIdAsync(id);
        if (bridge == null) return false;
        await _bridgeRepo.DeleteAsync(bridge);
        return true;
    }

    public async Task<BridgeHealthResultDto> TestBridgeHealthAsync(Guid id)
    {
        var bridge = await _bridgeRepo.GetByIdAsync(id)
            ?? throw new DomainException("Database bridge not found.");

        var result = new BridgeHealthResultDto();

        var sourceTask = CheckEndpointAsync(bridge.SourceConnectionId, bridge.SourceDatabase);
        var targetTask = CheckEndpointAsync(bridge.TargetConnectionId, bridge.TargetDatabase);
        await Task.WhenAll(sourceTask, targetTask);

        var src = sourceTask.Result;
        var tgt = targetTask.Result;

        result.SourceConnected = src.connected;
        result.SourceLatencyMs = src.latencyMs;
        result.SourceTableCount = src.tableCount;
        result.SourceError = src.error;

        result.TargetConnected = tgt.connected;
        result.TargetLatencyMs = tgt.latencyMs;
        result.TargetTableCount = tgt.tableCount;
        result.TargetError = tgt.error;

        result.Success = src.connected && tgt.connected;
        result.Summary = result.Success
            ? $"Bridge healthy — Source ({src.tableCount} tables, {src.latencyMs}ms) ↔ Target ({tgt.tableCount} tables, {tgt.latencyMs}ms)."
            : $"Bridge degraded — {(src.connected ? "Source OK" : $"Source error: {src.error}")}; {(tgt.connected ? "Target OK" : $"Target error: {tgt.error}")}.";

        bridge.Status = result.Success ? "Active" : "Error";
        await _bridgeRepo.UpdateAsync(bridge);

        return result;
    }

    public async Task<BridgeFederatedQueryResultDto> ExecuteFederatedQueryAsync(BridgeFederatedQueryRequestDto request)
    {
        var totalSw = Stopwatch.StartNew();
        var response = new BridgeFederatedQueryResultDto();

        Guid srcConnId, tgtConnId;
        string srcDb, tgtDb;

        if (request.BridgeId.HasValue && request.BridgeId.Value != Guid.Empty)
        {
            var bridge = await _bridgeRepo.GetByIdAsync(request.BridgeId.Value)
                ?? throw new DomainException("Selected database bridge not found.");
            srcConnId = bridge.SourceConnectionId;
            srcDb = !string.IsNullOrWhiteSpace(request.SourceDatabase) ? request.SourceDatabase : bridge.SourceDatabase;
            tgtConnId = bridge.TargetConnectionId;
            tgtDb = !string.IsNullOrWhiteSpace(request.TargetDatabase) ? request.TargetDatabase : bridge.TargetDatabase;
        }
        else
        {
            if (!request.SourceConnectionId.HasValue || !request.TargetConnectionId.HasValue)
                throw new DomainException("Either BridgeId or SourceConnectionId + TargetConnectionId must be specified.");
            srcConnId = request.SourceConnectionId.Value;
            srcDb = request.SourceDatabase ?? string.Empty;
            tgtConnId = request.TargetConnectionId.Value;
            tgtDb = request.TargetDatabase ?? string.Empty;
        }

        var (srcConn, srcPass, srcCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(srcConnId);
        var (tgtConn, tgtPass, tgtCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(tgtConnId);

        srcDb = string.IsNullOrWhiteSpace(srcDb) ? srcConn.DatabaseName : srcDb;
        tgtDb = string.IsNullOrWhiteSpace(tgtDb) ? tgtConn.DatabaseName : tgtDb;

        response.SourceEngine = CrossDialectTypeMapper.FormatEngineName(srcConn.DatabaseType);
        response.TargetEngine = CrossDialectTypeMapper.FormatEngineName(tgtConn.DatabaseType);

        string federatedSql = request.FederatedSql?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(federatedSql) && request.VisualJoin != null)
        {
            federatedSql = BuildSqlFromVisualJoin(request.VisualJoin);
        }

        if (string.IsNullOrWhiteSpace(federatedSql))
        {
            response.Success = false;
            response.ErrorMessage = "Provide either a federated SQL query (using @source.Table and @target.Table) or configure a Visual Cross-DB Join.";
            return response;
        }

        response.ExecutedFederatedSql = federatedSql;

        // Discover all @source.<Table> and @target.<Table> references
        var sourceTableRefs = ExtractPrefixTables(federatedSql, "source");
        var targetTableRefs = ExtractPrefixTables(federatedSql, "target");

        if (sourceTableRefs.Count == 0 && targetTableRefs.Count == 0)
        {
            response.Success = false;
            response.ErrorMessage = "No @source.<Table> or @target.<Table> references found in query. Example: SELECT s.*, t.* FROM @source.Customers s INNER JOIN @target.Orders t ON s.Company = t.CustomerName;";
            return response;
        }

        int maxPerSide = Math.Clamp(request.MaxRowsPerSide > 0 ? request.MaxRowsPerSide : 5000, 10, 25000);
        int maxResult = Math.Clamp(request.ResultMaxRows > 0 ? request.ResultMaxRows : 1000, 10, 10000);

        var srcProvider = _providerFactory.GetProvider(srcConn.DatabaseType);
        var tgtProvider = _providerFactory.GetProvider(tgtConn.DatabaseType);

        var datasets = new List<FederatedDataset>();
        string rewrittenSql = federatedSql;

        try
        {
            // Fetch source and target datasets in parallel
            var srcSw = Stopwatch.StartNew();
            var srcTasks = sourceTableRefs.Select(async tbl =>
            {
                var page = await srcProvider.GetTableDataAsync(srcConn, new DataPageRequestDto
                {
                    ConnectionId = srcConn.Id,
                    DatabaseName = srcDb,
                    TableName = tbl,
                    Page = 1,
                    PageSize = maxPerSide
                }, srcPass, srcCs);

                return new FederatedDataset
                {
                    AliasTableName = MakeSafeStagedName("src", tbl),
                    Columns = page.Columns,
                    Rows = page.Rows
                };
            }).ToList();

            var tgtSw = Stopwatch.StartNew();
            var tgtTasks = targetTableRefs.Select(async tbl =>
            {
                var page = await tgtProvider.GetTableDataAsync(tgtConn, new DataPageRequestDto
                {
                    ConnectionId = tgtConn.Id,
                    DatabaseName = tgtDb,
                    TableName = tbl,
                    Page = 1,
                    PageSize = maxPerSide
                }, tgtPass, tgtCs);

                return new FederatedDataset
                {
                    AliasTableName = MakeSafeStagedName("tgt", tbl),
                    Columns = page.Columns,
                    Rows = page.Rows
                };
            }).ToList();

            var srcDatasets = await Task.WhenAll(srcTasks);
            srcSw.Stop();
            response.SourceFetchMs = srcSw.ElapsedMilliseconds;

            var tgtDatasets = await Task.WhenAll(tgtTasks);
            tgtSw.Stop();
            response.TargetFetchMs = tgtSw.ElapsedMilliseconds;

            datasets.AddRange(srcDatasets);
            datasets.AddRange(tgtDatasets);

            response.LoadedSourceTables = sourceTableRefs;
            response.LoadedTargetTables = targetTableRefs;

            // Rewrite @source.Table and @target.Table references to staged in-memory table identifiers
            foreach (var tbl in sourceTableRefs)
            {
                string staged = $"\"{MakeSafeStagedName("src", tbl)}\"";
                rewrittenSql = ReplacePrefixedTable(rewrittenSql, "source", tbl, staged);
            }
            foreach (var tbl in targetTableRefs)
            {
                string staged = $"\"{MakeSafeStagedName("tgt", tbl)}\"";
                rewrittenSql = ReplacePrefixedTable(rewrittenSql, "target", tbl, staged);
            }

            // Execute federated SQL in ephemeral in-memory SQLite engine
            var fedResult = await _federatedExecutor.ExecuteFederatedSqlAsync(datasets, rewrittenSql, maxResult);
            response.FederationMs = fedResult.ExecutionDurationMs;
            response.Success = fedResult.Success;
            response.Columns = fedResult.Columns;
            response.Rows = fedResult.Rows;
            response.RowsReturned = fedResult.Rows.Count;
            response.ErrorMessage = fedResult.ErrorMessage;
        }
        catch (Exception ex)
        {
            response.Success = false;
            response.ErrorMessage = $"Bridge federation failed: {ex.Message}";
        }

        totalSw.Stop();
        response.TotalDurationMs = totalSw.ElapsedMilliseconds;

        await _auditLogger.LogAsync(new AuditLog
        {
            Action = "BRIDGE_FEDERATED_QUERY",
            ConnectionName = $"{srcConn.Name} ↔ {tgtConn.Name}",
            DatabaseType = srcConn.DatabaseType,
            TargetDatabase = $"{srcDb} ↔ {tgtDb}",
            QueryText = federatedSql,
            ExecutionDurationMs = response.TotalDurationMs,
            RowsAffected = response.RowsReturned,
            RiskLevel = QueryRiskLevel.Safe,
            Success = response.Success,
            ErrorMessage = response.ErrorMessage
        });

        return response;
    }

    public async Task<BridgeSyncResultDto> SyncBridgeAsync(Guid id, BridgeSyncRequestDto request)
    {
        var sw = Stopwatch.StartNew();
        var bridge = await _bridgeRepo.GetByIdAsync(id)
            ?? throw new DomainException("Database bridge not found.");

        bool reverse = request.Direction.Equals("Reverse", StringComparison.OrdinalIgnoreCase);
        Guid fromConnId = reverse ? bridge.TargetConnectionId : bridge.SourceConnectionId;
        string fromDb = reverse ? bridge.TargetDatabase : bridge.SourceDatabase;
        Guid toConnId = reverse ? bridge.SourceConnectionId : bridge.TargetConnectionId;
        string toDb = reverse ? bridge.SourceDatabase : bridge.TargetDatabase;

        var (fromConn, fromPass, fromCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(fromConnId);
        var (toConn, toPass, toCs) = await _connectionAppService.ResolveConnectionCredentialsAsync(toConnId);

        if (toConn.IsReadOnly)
            throw new SecurityViolationException($"Target connection '{toConn.Name}' is Read-Only. Bridge sync blocked.");

        fromDb = string.IsNullOrWhiteSpace(fromDb) ? fromConn.DatabaseName : fromDb;
        toDb = string.IsNullOrWhiteSpace(toDb) ? toConn.DatabaseName : toDb;

        var fromProvider = _providerFactory.GetProvider(fromConn.DatabaseType);
        var toProvider = _providerFactory.GetProvider(toConn.DatabaseType);

        var mappings = request.OverrideMappings != null && request.OverrideMappings.Count > 0
            ? request.OverrideMappings
            : DeserializeMappings(bridge.TableMappingsJson);

        if (mappings.Count == 0)
        {
            // Auto-map all source tables with identical names if no explicit mapping was provided
            var srcTables = await fromProvider.GetTablesAsync(fromConn, fromDb, fromPass, fromCs);
            mappings = srcTables
                .Where(t => !t.TableType.Equals("VIEW", StringComparison.OrdinalIgnoreCase))
                .Select(t => new BridgeTableMappingDto
                {
                    SourceTable = t.TableName,
                    TargetTable = t.TableName
                }).ToList();
        }

        int batchSize = Math.Clamp(request.BatchSize > 0 ? request.BatchSize : 500, 10, 5000);
        string syncMode = string.IsNullOrWhiteSpace(request.SyncMode) ? "Append" : request.SyncMode;
        var syncResult = new BridgeSyncResultDto { Success = true };

        foreach (var map in mappings)
        {
            string srcTbl = reverse ? map.TargetTable : map.SourceTable;
            string tgtTbl = reverse ? map.SourceTable : map.TargetTable;
            if (string.IsNullOrWhiteSpace(srcTbl)) continue;
            if (string.IsNullOrWhiteSpace(tgtTbl)) tgtTbl = srcTbl;

            var tblReport = new BridgeSyncTableReportDto
            {
                SourceTable = srcTbl,
                TargetTable = tgtTbl,
                Success = true
            };

            try
            {
                var srcCols = await fromProvider.GetColumnsAsync(fromConn, fromDb, srcTbl, fromPass, fromCs);
                var colMappings = srcCols.Select(c =>
                {
                    string mappedTargetCol = (!reverse && map.ColumnMappings != null && map.ColumnMappings.TryGetValue(c.ColumnName, out var tc) && !string.IsNullOrWhiteSpace(tc))
                        ? tc.Trim()
                        : c.ColumnName.Trim();

                    var (canonical, targetType, warn) = CrossDialectTypeMapper.MapColumnType(c.DataType, c.MaxLength, fromConn.DatabaseType, toConn.DatabaseType);
                    return new MigrationColumnMappingDto
                    {
                        SourceColumn = c.ColumnName,
                        TargetColumn = mappedTargetCol,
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

                // Deduplicate target column names case-insensitively
                var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                colMappings = colMappings.Where(cm => !string.IsNullOrWhiteSpace(cm.TargetColumn) && seenTargets.Add(cm.TargetColumn)).ToList();

                // Handle Overwrite target cleanup across ALL 6 engines (SQL + MongoDB)
                if (syncMode.Equals("Overwrite", StringComparison.OrdinalIgnoreCase))
                {
                    if (toConn.DatabaseType == DatabaseType.MongoDb)
                    {
                        await toProvider.ExecuteQueryAsync(toConn, toDb, $"DROP COLLECTION {tgtTbl}", 10, 30, toPass, toCs);
                    }
                    else if (colMappings.Count > 0)
                    {
                        string dropDdl = CrossDialectTypeMapper.GenerateDropTableDdl(tgtTbl, toConn.DatabaseType);
                        await toProvider.ExecuteQueryAsync(toConn, toDb, dropDdl, 10, 30, toPass, toCs);
                    }
                }

                // Ensure target SQL table exists across SQL Server, PostgreSQL, MySQL, Oracle, SQLite
                bool targetTableCreated = false;
                if (toConn.DatabaseType != DatabaseType.MongoDb && colMappings.Count > 0)
                {
                    string createDdl = CrossDialectTypeMapper.GenerateCreateTableDdl(tgtTbl, colMappings, toConn.DatabaseType);
                    await toProvider.ExecuteQueryAsync(toConn, toDb, createDdl, 10, 30, toPass, toCs);
                    targetTableCreated = true;
                }

                // Turbo O(N) streaming from ANY source engine -> bulk/upsert into ANY target engine
                long totalRead = 0;
                long totalWritten = 0;
                string keyCol = !string.IsNullOrWhiteSpace(map.KeyColumn)
                    ? map.KeyColumn.Trim()
                    : (colMappings.FirstOrDefault(c => c.IsPrimaryKey)?.TargetColumn ?? string.Empty);

                int streamBatchSize = Math.Clamp(batchSize, 500, 5000);
                bool isUpsert = syncMode.Equals("Upsert", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(keyCol);

                await fromProvider.StreamTableRowsAsync(fromConn, fromDb, srcTbl, streamBatchSize, async batch =>
                {
                    if (batch.Count == 0) return;
                    totalRead += batch.Count;

                    // If source is schema-less (e.g., MongoDB) and GetColumnsAsync returned nothing, infer schema dynamically from first batch
                    if (colMappings.Count == 0)
                    {
                        var inferredKeys = batch.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        foreach (var k in inferredKeys)
                        {
                            var (_, targetType, _) = CrossDialectTypeMapper.MapColumnType("text", 0, fromConn.DatabaseType, toConn.DatabaseType);
                            colMappings.Add(new MigrationColumnMappingDto
                            {
                                SourceColumn = k,
                                TargetColumn = k.Trim(),
                                SourceDataType = "text",
                                TargetDataType = targetType,
                                CanonicalType = "Text",
                                IsPrimaryKey = k.Equals("_id", StringComparison.OrdinalIgnoreCase) || k.Equals("id", StringComparison.OrdinalIgnoreCase),
                                IsNullable = true
                            });
                        }

                        if (!targetTableCreated && toConn.DatabaseType != DatabaseType.MongoDb && colMappings.Count > 0)
                        {
                            string createDdl = CrossDialectTypeMapper.GenerateCreateTableDdl(tgtTbl, colMappings, toConn.DatabaseType);
                            await toProvider.ExecuteQueryAsync(toConn, toDb, createDdl, 10, 30, toPass, toCs);
                            targetTableCreated = true;
                        }
                    }

                    var targetCols = colMappings.Select(cm => cm.TargetColumn).ToList();
                    var convertedRows = new List<Dictionary<string, object?>>(batch.Count);
                    foreach (var row in batch)
                    {
                        var targetRow = new Dictionary<string, object?>(colMappings.Count);
                        foreach (var cm in colMappings)
                        {
                            row.TryGetValue(cm.SourceColumn, out var rawVal);
                            targetRow[cm.TargetColumn] = CrossDialectTypeMapper.CoerceValueForTarget(rawVal, cm.CanonicalType, toConn.DatabaseType);
                        }
                        convertedRows.Add(targetRow);
                    }

                    if (!isUpsert)
                    {
                        // Fast native bulk path (Postgres COPY, SQL Server SqlBulkCopy, MySqlBatch, MongoDB InsertMany, SQLite/Oracle Tx)
                        try
                        {
                            int inserted = await toProvider.BulkInsertRowsAsync(toConn, toDb, tgtTbl, targetCols, convertedRows, toPass, toCs);
                            totalWritten += inserted;
                        }
                        catch
                        {
                            // Safe row-level fallback if a single constraint/type conflict occurs in the batch
                            foreach (var targetRow in convertedRows)
                            {
                                await toProvider.InsertRowAsync(toConn, new RowMutationRequestDto
                                {
                                    ConnectionId = toConn.Id,
                                    DatabaseName = toDb,
                                    TableName = tgtTbl,
                                    Data = targetRow
                                }, toPass, toCs);
                                totalWritten++;
                            }
                        }
                    }
                    else
                    {
                        foreach (var targetRow in convertedRows)
                        {
                            var mutation = new RowMutationRequestDto
                            {
                                ConnectionId = toConn.Id,
                                DatabaseName = toDb,
                                TableName = tgtTbl,
                                Data = targetRow
                            };

                            if (targetRow.TryGetValue(keyCol, out var pkVal) && pkVal != null)
                            {
                                mutation.PrimaryKey = new Dictionary<string, object?> { [keyCol] = pkVal };
                                int updated = 0;
                                try
                                {
                                    updated = await toProvider.UpdateRowAsync(toConn, mutation, toPass, toCs);
                                }
                                catch { }

                                if (updated == 0)
                                    await toProvider.InsertRowAsync(toConn, mutation, toPass, toCs);
                                totalWritten++;
                            }
                            else
                            {
                                await toProvider.InsertRowAsync(toConn, mutation, toPass, toCs);
                                totalWritten++;
                            }
                        }
                    }
                }, fromPass, fromCs);

                tblReport.RowsRead = totalRead;
                tblReport.RowsWritten = totalWritten;
                tblReport.Message = $"Synced {totalWritten:N0}/{totalRead:N0} rows ({syncMode} · {CrossDialectTypeMapper.FormatEngineName(fromConn.DatabaseType)} → {CrossDialectTypeMapper.FormatEngineName(toConn.DatabaseType)}).";
                syncResult.TotalRowsSynced += totalWritten;
            }
            catch (Exception ex)
            {
                tblReport.Success = false;
                tblReport.Message = ex.Message;
                syncResult.Errors.Add($"{srcTbl} → {tgtTbl}: {ex.Message}");
                syncResult.Success = false;
            }

            syncResult.TableReports.Add(tblReport);
        }

        sw.Stop();
        syncResult.DurationMs = sw.ElapsedMilliseconds;
        syncResult.Message = syncResult.Success
            ? $"Bridge sync completed: {syncResult.TotalRowsSynced} rows synced across {syncResult.TableReports.Count} table(s) in {syncResult.DurationMs} ms."
            : $"Bridge sync finished with {syncResult.Errors.Count} error(s). {syncResult.TotalRowsSynced} rows synced.";

        bridge.LastSyncedAt = DateTime.UtcNow;
        bridge.LastSyncRows = syncResult.TotalRowsSynced;
        bridge.LastSyncMessage = syncResult.Message;
        bridge.Status = syncResult.Success ? "Active" : "Error";
        await _bridgeRepo.UpdateAsync(bridge);

        await _auditLogger.LogAsync(new AuditLog
        {
            Action = "BRIDGE_SYNC",
            ConnectionName = $"{fromConn.Name} → {toConn.Name}",
            DatabaseType = toConn.DatabaseType,
            TargetDatabase = toDb,
            QueryText = $"SYNC BRIDGE '{bridge.Name}' ({syncMode}, {syncResult.TableReports.Count} tables)",
            ExecutionDurationMs = syncResult.DurationMs,
            RowsAffected = syncResult.TotalRowsSynced,
            RiskLevel = QueryRiskLevel.Moderate,
            Success = syncResult.Success,
            ErrorMessage = string.Join("; ", syncResult.Errors)
        });

        return syncResult;
    }

    public async Task<BridgeNativeScriptResultDto> GenerateNativeBridgeScriptAsync(BridgeNativeScriptRequestDto request)
    {
        Guid srcId, tgtId;
        string srcDb, tgtDb;

        if (request.BridgeId.HasValue && request.BridgeId.Value != Guid.Empty)
        {
            var bridge = await _bridgeRepo.GetByIdAsync(request.BridgeId.Value)
                ?? throw new DomainException("Database bridge not found.");
            srcId = bridge.SourceConnectionId;
            srcDb = bridge.SourceDatabase;
            tgtId = bridge.TargetConnectionId;
            tgtDb = bridge.TargetDatabase;
        }
        else
        {
            if (!request.SourceConnectionId.HasValue || !request.TargetConnectionId.HasValue)
                throw new DomainException("Source and Target connections are required.");
            srcId = request.SourceConnectionId.Value;
            srcDb = request.SourceDatabase ?? string.Empty;
            tgtId = request.TargetConnectionId.Value;
            tgtDb = request.TargetDatabase ?? string.Empty;
        }

        var (srcConn, _, _) = await _connectionAppService.ResolveConnectionCredentialsAsync(srcId);
        var (tgtConn, _, _) = await _connectionAppService.ResolveConnectionCredentialsAsync(tgtId);

        return CrossDialectTypeMapper.BuildNativeBridgeBlueprint(
            srcConn,
            string.IsNullOrWhiteSpace(srcDb) ? srcConn.DatabaseName : srcDb,
            tgtConn,
            string.IsNullOrWhiteSpace(tgtDb) ? tgtConn.DatabaseName : tgtDb);
    }

    // =========================================================================
    // PRIVATE HELPERS
    // =========================================================================

    private async Task<(bool connected, long latencyMs, int tableCount, string error)> CheckEndpointAsync(Guid connId, string dbName)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(connId);
            var provider = _providerFactory.GetProvider(conn.DatabaseType);
            string targetDb = string.IsNullOrWhiteSpace(dbName) ? conn.DatabaseName : dbName;
            bool ok = await provider.TestConnectionAsync(conn, pass, cs);
            int tableCount = 0;
            if (ok)
            {
                var tables = await provider.GetTablesAsync(conn, targetDb, pass, cs);
                tableCount = tables.Count;
            }
            sw.Stop();
            return (ok, sw.ElapsedMilliseconds, tableCount, string.Empty);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (false, sw.ElapsedMilliseconds, 0, ex.Message);
        }
    }

    private static string BuildSqlFromVisualJoin(BridgeVisualJoinDto vj)
    {
        string joinKeyword = (vj.JoinType ?? "INNER").ToUpperInvariant() switch
        {
            "LEFT" => "LEFT JOIN",
            "RIGHT" => "RIGHT JOIN",
            "FULL" => "FULL OUTER JOIN",
            _ => "INNER JOIN"
        };

        string selectList = vj.SelectedColumns != null && vj.SelectedColumns.Count > 0
            ? string.Join(", ", vj.SelectedColumns)
            : "s.*, t.*";

        var sb = new StringBuilder();
        sb.AppendLine($"SELECT {selectList}");
        sb.AppendLine($"FROM @source.{vj.SourceTable} s");
        sb.AppendLine($"{joinKeyword} @target.{vj.TargetTable} t");
        sb.AppendLine($"  ON s.\"{vj.SourceJoinColumn}\" = t.\"{vj.TargetJoinColumn}\"");

        if (!string.IsNullOrWhiteSpace(vj.WhereClause))
        {
            sb.AppendLine($"WHERE {vj.WhereClause.Trim()}");
        }
        sb.Append("LIMIT 500;");
        return sb.ToString();
    }

    private static List<string> ExtractPrefixTables(string sql, string prefix)
    {
        var list = new List<string>();
        var matches = Regex.Matches(sql, $@"@{prefix}\.(?:""([^""]+)""|\[([^\]]+)\]|`([^`]+)`|([a-zA-Z0-9_.\-]+))", RegexOptions.IgnoreCase);
        foreach (Match m in matches)
        {
            for (int g = 1; g <= 4; g++)
            {
                if (!string.IsNullOrWhiteSpace(m.Groups[g].Value))
                {
                    string name = m.Groups[g].Value.Trim();
                    if (!list.Contains(name, StringComparer.OrdinalIgnoreCase))
                        list.Add(name);
                    break;
                }
            }
        }
        return list;
    }

    private static string ReplacePrefixedTable(string sql, string prefix, string tableName, string replacement)
    {
        string escaped = Regex.Escape(tableName);
        return Regex.Replace(
            sql,
            $@"@{prefix}\.(?:""{escaped}""|\[{escaped}\]|`{escaped}`|{escaped})(?![a-zA-Z0-9_])",
            replacement,
            RegexOptions.IgnoreCase);
    }

    private static string MakeSafeStagedName(string side, string tableName)
    {
        string cleaned = Regex.Replace(tableName, @"[^a-zA-Z0-9_]", "_");
        return $"{side}_{cleaned}";
    }

    private static List<BridgeTableMappingDto> DeserializeMappings(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<BridgeTableMappingDto>();
        try
        {
            return JsonSerializer.Deserialize<List<BridgeTableMappingDto>>(json, JsonOpts) ?? new List<BridgeTableMappingDto>();
        }
        catch
        {
            return new List<BridgeTableMappingDto>();
        }
    }

    private static DatabaseBridgeDto MapToDto(DatabaseBridge entity, Dictionary<Guid, ConnectionResponseDto> connMap)
    {
        connMap.TryGetValue(entity.SourceConnectionId, out var srcConn);
        connMap.TryGetValue(entity.TargetConnectionId, out var tgtConn);

        return new DatabaseBridgeDto
        {
            Id = entity.Id,
            Name = entity.Name,
            Description = entity.Description,
            SourceConnectionId = entity.SourceConnectionId,
            SourceConnectionName = srcConn?.Name ?? "Unknown Source",
            SourceDatabaseType = srcConn?.DatabaseType ?? DatabaseType.SqlServer,
            SourceDatabase = entity.SourceDatabase,
            TargetConnectionId = entity.TargetConnectionId,
            TargetConnectionName = tgtConn?.Name ?? "Unknown Target",
            TargetDatabaseType = tgtConn?.DatabaseType ?? DatabaseType.PostgreSql,
            TargetDatabase = entity.TargetDatabase,
            SyncDirection = entity.SyncDirection,
            TableMappings = DeserializeMappings(entity.TableMappingsJson),
            Status = entity.Status,
            LastSyncedAt = entity.LastSyncedAt,
            LastSyncRows = entity.LastSyncRows,
            LastSyncMessage = entity.LastSyncMessage,
            CreatedAt = entity.CreatedAt
        };
    }
}
