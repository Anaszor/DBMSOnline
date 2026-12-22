using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Application.Services;

public class GeminiCopilotService : IGeminiCopilotService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ISchemaAppService _schemaAppService;
    private readonly IConnectionAppService _connectionAppService;
    private readonly IDbProviderFactory _providerFactory;

    private static readonly ConcurrentDictionary<string, CachedSchemaCatalog> SchemaCache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(45);

    private sealed class CachedSchemaCatalog
    {
        public DateTime LoadedAtUtc { get; init; }
        public SchemaCatalog Catalog { get; init; } = new();
    }

    private sealed class SchemaCatalog
    {
        public string ActiveDatabase { get; set; } = string.Empty;
        public string DatabaseTypeName { get; set; } = string.Empty;
        public DatabaseType? DatabaseTypeEnum { get; set; }
        public List<string> Databases { get; set; } = new();
        public List<string> AllTableNames { get; set; } = new();
        public List<TableWithColumnsDto> Tables { get; set; } = new();
        public List<TableRelationDto> Relations { get; set; } = new();
        public List<StoredProcedureDto> StoredProcedures { get; set; } = new();
        public Dictionary<string, Dictionary<string, HashSet<string>>> SampleValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> SqlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "IS", "NULL", "TRUE", "FALSE",
        "AS", "ON", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS",
        "ORDER", "BY", "GROUP", "HAVING", "ASC", "DESC", "TOP", "LIMIT", "OFFSET",
        "DISTINCT", "LIKE", "ILIKE", "BETWEEN", "EXISTS", "CASE", "WHEN", "THEN", "ELSE", "END",
        "COUNT", "SUM", "AVG", "MIN", "MAX", "CAST", "CONVERT", "COALESCE", "ISNULL", "IFNULL",
        "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE", "CREATE", "ALTER", "DROP", "TABLE",
        "UNION", "ALL", "FETCH", "FIRST", "NEXT", "ROWS", "ONLY", "GETDATE", "NOW", "CURRENT_TIMESTAMP"
    };

    private static readonly Dictionary<string, string> SqlKeywordTypos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SELEC"] = "SELECT",
        ["SELCT"] = "SELECT",
        ["SLECT"] = "SELECT",
        ["SELETC"] = "SELECT",
        ["FORM"] = "FROM",
        ["FRMO"] = "FROM",
        ["FOM"] = "FROM",
        ["WHER"] = "WHERE",
        ["WHRE"] = "WHERE",
        ["WEHRE"] = "WHERE",
        ["GORUP"] = "GROUP",
        ["GRUP"] = "GROUP",
        ["ODRER"] = "ORDER",
        ["ORDR"] = "ORDER",
        ["LIMTI"] = "LIMIT",
        ["LMIMT"] = "LIMIT",
        ["JION"] = "JOIN",
        ["JOING"] = "JOIN",
        ["INNR"] = "INNER",
        ["DISTICT"] = "DISTINCT",
        ["DISTNCT"] = "DISTINCT",
        ["DELET"] = "DELETE",
        ["DELTE"] = "DELETE",
        ["UPDAE"] = "UPDATE",
        ["UPDTATE"] = "UPDATE",
        ["INSRT"] = "INSERT",
        ["VALUS"] = "VALUES",
        ["HAVNG"] = "HAVING"
    };

    private static readonly HashSet<string> ProseStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "i", "me", "my", "we", "you", "want", "need", "would", "like", "to", "the", "a", "an",
        "in", "on", "of", "for", "with", "only", "just", "please", "show", "give", "get", "fetch",
        "find", "consume", "return", "display", "list", "all", "rows", "records", "data", "table",
        "tables", "from", "where", "and", "or", "by", "that", "have", "has", "is", "are", "be",
        "should", "must", "can", "will", "this", "these", "those", "their", "them", "each", "per",
        "every", "who", "whose", "which", "what", "how", "many", "much", "total", "sum", "count",
        "average", "avg", "mean", "max", "maximum", "min", "minimum", "highest", "lowest", "top",
        "first", "last", "most", "least", "expensive", "cheapest", "largest", "smallest", "newest",
        "oldest", "latest", "order", "ordered", "sort", "sorted", "group", "grouped", "asc", "desc",
        "ascending", "descending", "greater", "more", "than", "above", "over", "less", "under",
        "below", "between", "equals", "equal", "not", "contains", "containing", "starts", "starting",
        "ends", "ending", "join", "joined", "combine", "combined", "along", "together", "me", "us",
        "distinct", "unique", "different", "number", "amount", "value", "values", "query", "sql",
        "write", "generate", "create", "fix", "repair", "select", "limit", "database", "db"
    };

    public GeminiCopilotService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ISchemaAppService schemaAppService,
        IConnectionAppService connectionAppService,
        IDbProviderFactory providerFactory)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _schemaAppService = schemaAppService;
        _connectionAppService = connectionAppService;
        _providerFactory = providerFactory;
    }

    public async Task<CopilotFixResponseDto> AutoFixQueryAsync(CopilotFixRequestDto request)
    {
        var catalog = await LoadSchemaCatalogAsync(
            request.ConnectionId,
            request.DatabaseName,
            request.DatabaseType,
            request.TableName,
            request.AvailableColumns,
            request.AvailableDatabases,
            request.SchemaTables);

        string? apiKey = ResolveApiKey(request.ApiKey);

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                var geminiResult = await CallGeminiForAutoFixAsync(request, catalog, apiKey);
                if (geminiResult != null && !string.IsNullOrWhiteSpace(geminiResult.FixedQuery))
                {
                    return geminiResult;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GeminiCopilotService] Gemini AutoFix call failed: {ex.Message}. Falling back to Schema-Aware Semantic Engine.");
            }
        }

        return await ExecuteSchemaAwareAutoFixAsync(request, catalog);
    }

    public async Task<CopilotGenerateResponseDto> GenerateQueryAsync(CopilotGenerateRequestDto request)
    {
        var catalog = await LoadSchemaCatalogAsync(
            request.ConnectionId,
            request.DatabaseName,
            request.DatabaseType,
            request.TableName,
            request.AvailableColumns,
            request.AvailableDatabases,
            request.SchemaTables);

        string? apiKey = ResolveApiKey(request.ApiKey);

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                var prompt = BuildGeneratePrompt(request, catalog);
                var (sql, explanation) = await CallGeminiAsync(prompt, apiKey);

                if (!string.IsNullOrWhiteSpace(sql))
                {
                    bool isMongo = IsMongoDialect(catalog.DatabaseTypeName);
                    return new CopilotGenerateResponseDto
                    {
                        Success = true,
                        GeneratedQuery = isMongo ? sql.Trim() : CleanSql(sql),
                        Explanation = explanation,
                        UsedEngine = ResolveModelName(),
                        ActiveDatabase = catalog.ActiveDatabase,
                        TablesScanned = catalog.Tables.Count,
                        InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
                    };
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GeminiCopilotService] Gemini Generate call failed: {ex.Message}. Falling back to Schema-Aware Semantic Engine.");
            }
        }

        // Seamless fallback to full-schema deterministic NL-to-SQL engine so it ALWAYS works even without a Gemini key
        var fixReq = new CopilotFixRequestDto
        {
            ConnectionId = request.ConnectionId,
            DatabaseType = catalog.DatabaseTypeName,
            DatabaseName = catalog.ActiveDatabase,
            TableName = request.TableName,
            FailedQuery = request.NaturalLanguagePrompt,
            ErrorMessage = string.Empty,
            AvailableColumns = request.AvailableColumns,
            AvailableDatabases = request.AvailableDatabases,
            SchemaTables = request.SchemaTables
        };

        var semanticResult = await ExecuteSchemaAwareAutoFixAsync(fixReq, catalog);
        return new CopilotGenerateResponseDto
        {
            Success = semanticResult.Success,
            GeneratedQuery = semanticResult.FixedQuery,
            Explanation = semanticResult.Explanation,
            UsedEngine = semanticResult.UsedEngine,
            ActiveDatabase = semanticResult.ActiveDatabase,
            TablesScanned = semanticResult.TablesScanned,
            InspectedTables = semanticResult.InspectedTables,
            Error = semanticResult.Error
        };
    }

    // =========================================================================
    // FULL LIVE DATABASE & SCHEMA CATALOG INTROSPECTION
    // =========================================================================

    private async Task<SchemaCatalog> LoadSchemaCatalogAsync(
        Guid? connectionId,
        string? requestedDbName,
        string? requestedDbType,
        string? requestedTable,
        List<ColumnSchemaDto>? fallbackColumns,
        List<string>? clientDatabases,
        List<TableWithColumnsDto>? clientSchemaTables)
    {
        var catalog = new SchemaCatalog
        {
            ActiveDatabase = requestedDbName ?? string.Empty,
            DatabaseTypeName = string.IsNullOrWhiteSpace(requestedDbType) ? "SQL" : requestedDbType
        };

        if (connectionId.HasValue && connectionId.Value != Guid.Empty)
        {
            string cacheKey = $"{connectionId.Value}:{requestedDbName ?? ""}";
            if (SchemaCache.TryGetValue(cacheKey, out var cached) && (DateTime.UtcNow - cached.LoadedAtUtc) < CacheTtl)
            {
                return cached.Catalog;
            }

            try
            {
                var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(connectionId.Value);
                var provider = _providerFactory.GetProvider(conn.DatabaseType);

                catalog.DatabaseTypeEnum = conn.DatabaseType;
                catalog.DatabaseTypeName = FormatDbTypeLabel(conn.DatabaseType);

                List<string> databases;
                try
                {
                    databases = await provider.GetDatabasesAsync(conn, pass, cs);
                }
                catch
                {
                    databases = !string.IsNullOrWhiteSpace(conn.DatabaseName)
                        ? new List<string> { conn.DatabaseName }
                        : new List<string>();
                }

                catalog.Databases = databases;
                string activeDb = !string.IsNullOrWhiteSpace(requestedDbName)
                    ? requestedDbName
                    : (!string.IsNullOrWhiteSpace(conn.DatabaseName) ? conn.DatabaseName : databases.FirstOrDefault() ?? string.Empty);
                catalog.ActiveDatabase = activeDb;

                var tables = await provider.GetTablesAsync(conn, activeDb, pass, cs);
                catalog.AllTableNames = tables.Select(t => t.TableName).ToList();
                var tablesToInspect = tables.Take(60).ToList();

                var hydratedTables = new TableWithColumnsDto[tablesToInspect.Count];
                using var sem = new SemaphoreSlim(6);
                var columnTasks = tablesToInspect.Select(async (tbl, idx) =>
                {
                    await sem.WaitAsync();
                    try
                    {
                        var cols = await provider.GetColumnsAsync(conn, activeDb, tbl.TableName, pass, cs);
                        hydratedTables[idx] = new TableWithColumnsDto
                        {
                            TableName = tbl.TableName,
                            SchemaName = tbl.SchemaName,
                            TableType = tbl.TableType,
                            Columns = cols ?? new List<ColumnSchemaDto>()
                        };
                    }
                    catch
                    {
                        hydratedTables[idx] = new TableWithColumnsDto
                        {
                            TableName = tbl.TableName,
                            SchemaName = tbl.SchemaName,
                            TableType = tbl.TableType,
                            Columns = new List<ColumnSchemaDto>()
                        };
                    }
                    finally
                    {
                        sem.Release();
                    }
                });

                await Task.WhenAll(columnTasks);
                catalog.Tables = hydratedTables.Where(t => t != null).ToList();

                try
                {
                    catalog.Relations = await provider.GetRelationsAsync(conn, activeDb, pass, cs) ?? new List<TableRelationDto>();
                }
                catch
                {
                    catalog.Relations = new List<TableRelationDto>();
                }

                try
                {
                    catalog.StoredProcedures = await provider.GetStoredProceduresAsync(conn, activeDb, pass, cs) ?? new List<StoredProcedureDto>();
                }
                catch
                {
                    catalog.StoredProcedures = new List<StoredProcedureDto>();
                }

                SchemaCache[cacheKey] = new CachedSchemaCatalog
                {
                    LoadedAtUtc = DateTime.UtcNow,
                    Catalog = catalog
                };

                return catalog;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GeminiCopilotService] Live schema introspection failed: {ex.Message}");
            }
        }

        // Fallback to client-supplied metadata if connection could not be queried
        if (clientDatabases != null && clientDatabases.Count > 0)
            catalog.Databases = clientDatabases;

        if (clientSchemaTables != null && clientSchemaTables.Count > 0)
            catalog.Tables = clientSchemaTables;
        else if (!string.IsNullOrWhiteSpace(requestedTable))
        {
            catalog.Tables.Add(new TableWithColumnsDto
            {
                TableName = requestedTable,
                SchemaName = "dbo",
                TableType = "TABLE",
                Columns = fallbackColumns ?? new List<ColumnSchemaDto>()
            });
        }

        return catalog;
    }

    private async Task EnsureSampleValuesLoadedAsync(Guid? connectionId, SchemaCatalog catalog, IEnumerable<TableWithColumnsDto> tables)
    {
        if (!connectionId.HasValue || connectionId.Value == Guid.Empty) return;
        var toFetch = tables.Where(t => !catalog.SampleValues.ContainsKey(t.TableName)).Take(3).ToList();
        if (toFetch.Count == 0) return;

        try
        {
            var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(connectionId.Value);
            var provider = _providerFactory.GetProvider(conn.DatabaseType);

            foreach (var tbl in toFetch)
            {
                var colValueMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var page = await provider.GetTableDataAsync(conn, new DataPageRequestDto
                    {
                        ConnectionId = connectionId.Value,
                        DatabaseName = catalog.ActiveDatabase,
                        TableName = tbl.TableName,
                        Page = 1,
                        PageSize = 25
                    }, pass, cs);

                    foreach (var row in page.Rows)
                    {
                        foreach (var kvp in row)
                        {
                            if (kvp.Value == null) continue;
                            string val = kvp.Value.ToString()?.Trim() ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(val) || val.Length > 60) continue;

                            if (!colValueMap.TryGetValue(kvp.Key, out var set))
                            {
                                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                colValueMap[kvp.Key] = set;
                            }
                            if (set.Count < 30)
                                set.Add(val);
                        }
                    }
                }
                catch
                {
                    // Safe ignore: sample lookup is optional enrichment
                }

                catalog.SampleValues[tbl.TableName] = colValueMap;
            }
        }
        catch
        {
            // Safe ignore
        }
    }

    private static string FormatDbTypeLabel(DatabaseType dbType) => dbType switch
    {
        DatabaseType.SqlServer => "MS SQL Server",
        DatabaseType.PostgreSql => "PostgreSQL",
        DatabaseType.MySql => "MySQL",
        DatabaseType.Sqlite => "SQLite",
        DatabaseType.MongoDb => "MongoDB",
        DatabaseType.Oracle => "Oracle",
        _ => dbType.ToString()
    };

    // =========================================================================
    // GEMINI API INTEGRATION (FULL DATABASE SCHEMA CONTEXT)
    // =========================================================================

    private string ResolveModelName()
    {
        var configured = _configuration["Gemini:Model"];
        if (string.IsNullOrWhiteSpace(configured) || configured.Equals("gemini-1.5-flash", StringComparison.OrdinalIgnoreCase))
            return "gemini-2.5-flash";
        return configured.Trim();
    }

    private string? ResolveApiKey(string? requestApiKey)
    {
        if (!string.IsNullOrWhiteSpace(requestApiKey))
            return requestApiKey.Trim();

        var configKey = _configuration["Gemini:ApiKey"];
        if (!string.IsNullOrWhiteSpace(configKey))
            return configKey.Trim();

        var envKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY")
                  ?? Environment.GetEnvironmentVariable("GOOGLE_API_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
            return envKey.Trim();

        return null;
    }

    private async Task<CopilotFixResponseDto?> CallGeminiForAutoFixAsync(CopilotFixRequestDto request, SchemaCatalog catalog, string apiKey)
    {
        var prompt = BuildAutoFixPrompt(request, catalog);
        var (sql, explanation) = await CallGeminiAsync(prompt, apiKey);

        if (string.IsNullOrWhiteSpace(sql))
            return null;

        bool isMongo = IsMongoDialect(catalog.DatabaseTypeName);
        return new CopilotFixResponseDto
        {
            Success = true,
            FixedQuery = isMongo ? sql.Trim() : CleanSql(sql),
            Explanation = string.IsNullOrWhiteSpace(explanation)
                ? $"Generated/repaired query for {catalog.DatabaseTypeName} using full database schema ({catalog.Tables.Count} tables)."
                : explanation,
            UsedEngine = ResolveModelName(),
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = catalog.Tables.Count,
            InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
        };
    }

    private async Task<(string sql, string explanation)> CallGeminiAsync(string userPrompt, string apiKey)
    {
        var httpClient = _httpClientFactory.CreateClient();
        httpClient.Timeout = TimeSpan.FromSeconds(25);

        string model = ResolveModelName();
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";

        var payload = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = userPrompt }
                    }
                }
            },
            generationConfig = new
            {
                temperature = 0.1,
                maxOutputTokens = 1500
            }
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await httpClient.PostAsync(url, content);
        var responseString = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new Exception($"Gemini HTTP {(int)response.StatusCode}: {responseString}");
        }

        using var doc = JsonDocument.Parse(responseString);
        var candidates = doc.RootElement.GetProperty("candidates");
        if (candidates.GetArrayLength() == 0)
            return (string.Empty, "No response generated by model.");

        var text = candidates[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString() ?? string.Empty;

        return ParseGeminiResponse(text);
    }

    private (string sql, string explanation) ParseGeminiResponse(string rawText)
    {
        string sql;
        string explanation;

        var match = Regex.Match(rawText, @"```(?:sql|json)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            sql = match.Groups[1].Value.Trim();
            explanation = rawText.Replace(match.Value, "").Trim();
        }
        else
        {
            var lines = rawText.Split('\n');
            var sqlLines = lines.Where(l => !l.StartsWith("//") && !l.StartsWith("#") && !l.StartsWith("Explanation:"));
            sql = string.Join("\n", sqlLines).Trim();
            explanation = "Query repaired for the target database dialect and full schema.";
        }

        return (sql, explanation);
    }

    private static void AppendFullSchemaContext(StringBuilder sb, SchemaCatalog catalog)
    {
        sb.AppendLine($"Target Database Dialect: {catalog.DatabaseTypeName}");
        sb.AppendLine($"Active Database: {catalog.ActiveDatabase}");
        if (catalog.Databases.Count > 0)
        {
            sb.AppendLine($"Available Databases on Connection: {string.Join(", ", catalog.Databases.Take(25))}");
        }
        sb.AppendLine();
        sb.AppendLine($"Complete Active Database Schema ({catalog.Tables.Count} tables/views):");
        if (catalog.Tables.Count > 0)
        {
            foreach (var tbl in catalog.Tables)
            {
                string colSummary = tbl.Columns.Count > 0
                    ? string.Join(", ", tbl.Columns.Select(c =>
                        $"{c.ColumnName} {c.DataType}" +
                        (c.IsPrimaryKey ? " [PK]" : "") +
                        (c.IsForeignKey ? " [FK]" : "")))
                    : "(no columns detected)";
                sb.AppendLine($"- {tbl.TableName} ({tbl.TableType}): {colSummary}");
            }
        }
        else
        {
            sb.AppendLine("(No tables retrieved from active database)");
        }

        if (catalog.Relations.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Foreign Key Relationships:");
            foreach (var rel in catalog.Relations)
            {
                sb.AppendLine($"- {rel.FKTable}.{rel.FKColumn} -> {rel.PKTable}.{rel.PKColumn}");
            }
        }
    }

    private string BuildAutoFixPrompt(CopilotFixRequestDto request, SchemaCatalog catalog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are an expert Database Administrator and SQL engineer.");
        sb.AppendLine("Task: Convert or repair the user's editor input (which may be broken SQL, misspelled table/column names, wrong dialect, OR plain natural-language English/Arabic text describing what data they want) into a single valid executable query against the REAL schema below.");
        sb.AppendLine();
        AppendFullSchemaContext(sb, catalog);
        sb.AppendLine();
        sb.AppendLine("User Editor Input:");
        sb.AppendLine(request.FailedQuery);
        if (!string.IsNullOrWhiteSpace(request.ErrorMessage))
        {
            sb.AppendLine();
            sb.AppendLine("Database Engine Error Message:");
            sb.AppendLine(request.ErrorMessage);
        }
        sb.AppendLine();
        sb.AppendLine("Strict Rules:");
        sb.AppendLine("1. ONLY use real table names and column names from the Complete Active Database Schema above. NEVER invent fake tables or columns.");
        sb.AppendLine("2. Respect the exact dialect: MS SQL Server uses [brackets] and TOP N (never LIMIT); PostgreSQL/SQLite use \"quotes\" and LIMIT N; MySQL uses `backticks` and LIMIT N; Oracle uses \"quotes\" and FETCH FIRST N ROWS ONLY; MongoDB uses `CollectionName: { \"field\": \"value\" }`.");
        sb.AppendLine("3. Map misspelled table and column names to their closest real match in the schema.");
        sb.AppendLine("4. If the user asks about multiple tables, join them using the Foreign Key Relationships or matching key columns.");
        sb.AppendLine("5. Properly quote string literals (e.g. 'Engineering') and keep numeric values unquoted (e.g. 100000).");
        sb.AppendLine("6. Return the executable query inside a single ```sql ... ``` code block followed by a concise 1-sentence explanation.");
        return sb.ToString();
    }

    private string BuildGeneratePrompt(CopilotGenerateRequestDto request, SchemaCatalog catalog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are an expert SQL engineer assistant.");
        sb.AppendLine("Generate a single valid executable query for the user's request using ONLY the real tables and columns below.");
        sb.AppendLine();
        AppendFullSchemaContext(sb, catalog);
        sb.AppendLine();
        sb.AppendLine("User Request:");
        sb.AppendLine(request.NaturalLanguagePrompt);
        sb.AppendLine();
        sb.AppendLine("Return the executable query inside a single ```sql ... ``` code block followed by a concise 1-sentence explanation.");
        return sb.ToString();
    }

    // =========================================================================
    // DIALECT HELPERS
    // =========================================================================

    private static bool IsSqlServerDialect(string? dbType)
    {
        if (string.IsNullOrWhiteSpace(dbType)) return false;
        string norm = Regex.Replace(dbType, @"[\s\-_]+", "").ToLowerInvariant();
        return norm.Contains("sqlserver") || norm.Contains("mssql") || norm.Contains("tsql");
    }

    private static bool IsMySqlDialect(string? dbType)
    {
        if (string.IsNullOrWhiteSpace(dbType)) return false;
        string norm = dbType.ToLowerInvariant();
        return norm.Contains("mysql") || norm.Contains("mariadb");
    }

    private static bool IsOracleDialect(string? dbType)
    {
        if (string.IsNullOrWhiteSpace(dbType)) return false;
        return dbType.Contains("oracle", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMongoDialect(string? dbType)
    {
        if (string.IsNullOrWhiteSpace(dbType)) return false;
        return dbType.Contains("mongo", StringComparison.OrdinalIgnoreCase);
    }

    private static string QuoteIdent(string name, bool isSqlServer, bool isMySql)
    {
        string clean = name.Trim().Trim('[', ']', '"', '`');
        if (string.IsNullOrWhiteSpace(clean)) return clean;
        if (clean.Contains('.'))
        {
            var parts = clean.Split('.', 2);
            return $"{QuoteIdent(parts[0], isSqlServer, isMySql)}.{QuoteIdent(parts[1], isSqlServer, isMySql)}";
        }
        if (isSqlServer) return $"[{clean}]";
        if (isMySql) return $"`{clean}`";
        return $"\"{clean}\"";
    }

    // =========================================================================
    // FULL-SCHEMA SEMANTIC SQL RECONSTRUCTOR & REPAIR ENGINE
    // =========================================================================

    private async Task<CopilotFixResponseDto> ExecuteSchemaAwareAutoFixAsync(CopilotFixRequestDto request, SchemaCatalog catalog)
    {
        string rawInput = request.FailedQuery?.Trim() ?? string.Empty;
        bool isSqlServer = IsSqlServerDialect(catalog.DatabaseTypeName);
        bool isMySql = IsMySqlDialect(catalog.DatabaseTypeName);
        bool isOracle = IsOracleDialect(catalog.DatabaseTypeName);
        bool isMongo = IsMongoDialect(catalog.DatabaseTypeName);

        var allTableNames = catalog.Tables.Select(t => t.TableName).ToList();

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            string fallbackTbl = !string.IsNullOrWhiteSpace(request.TableName) && catalog.Tables.Any(t => t.TableName.Equals(request.TableName, StringComparison.OrdinalIgnoreCase))
                ? request.TableName
                : (catalog.Tables.FirstOrDefault()?.TableName ?? request.TableName ?? "Tables");

            string emptyQuery = isMongo
                ? $"{fallbackTbl}: {{}}"
                : BuildBasicSelectAll(fallbackTbl, isSqlServer, isMySql, isOracle);

            return new CopilotFixResponseDto
            {
                Success = true,
                FixedQuery = emptyQuery,
                Explanation = $"Generated a starter {catalog.DatabaseTypeName} query for table '{fallbackTbl}' (scanned {catalog.Tables.Count} tables in '{catalog.ActiveDatabase}').",
                UsedEngine = "SchemaAwareCopilot",
                ActiveDatabase = catalog.ActiveDatabase,
                TablesScanned = catalog.Tables.Count,
                InspectedTables = allTableNames.Take(20).ToList()
            };
        }

        // Dynamically hydrate columns for ANY table in the active DB mentioned in the user's input/error
        // (removes the 60-table blind spot on large 200-5000+ table enterprise databases!)
        await HydrateMentionedTablesOnDemandAsync(rawInput, request, catalog);

        // First fix obvious misspelled leading SQL verb (e.g., "SELEC * FORM ...")
        string normalizedForCheck = RepairLeadingSqlKeywordTypos(rawInput);

        bool startsWithSqlVerb = Regex.IsMatch(
            normalizedForCheck,
            @"^\s*(?:--[^\n]*\n\s*)*(?:SELECT|INSERT|UPDATE|DELETE|WITH|CREATE|ALTER|DROP|EXEC|EXECUTE|CALL|BEGIN|PRAGMA|EXPLAIN)\b",
            RegexOptions.IgnoreCase);

        bool hasNaturalLanguage = Regex.IsMatch(
            rawInput,
            @"\b(?:i\s+want|want\s+to|only\s+the|show\s+me|show\s+all|show\s+\w+|give\s+me|get\s+all|get\s+\w+|find\s+all|find\s+\w+|list\s+all|list\s+\w+|how\s+many|what\s+is|who\s+has|greater\s+than|more\s+than|less\s+than|most\s+expensive|cheapest|highest|lowest|per\s+\w+|for\s+each|please|filter\s+by|count\s+of|sum\s+of|total\s+of|average\s+of)\b",
            RegexOptions.IgnoreCase);

        // If MongoDB, handle Mongo query reconstruction directly
        if (isMongo)
        {
            return await BuildMongoSuggestionAsync(rawInput, request, catalog);
        }

        // Route 0: Stored Procedure / Function Calls (EXEC/CALL) & Routine Body Repair (TSQL <-> PostgreSQL/MySQL/Oracle)
        var spRepairResult = await TryRepairStoredProcedureOrRoutineAsync(rawInput, request, catalog, isSqlServer, isMySql, isOracle);
        if (spRepairResult != null)
        {
            return spRepairResult;
        }

        // Route 1: Natural language text or partial query without valid SQL structure
        if (!startsWithSqlVerb || hasNaturalLanguage)
        {
            var nlResult = await ReconstructFromNaturalLanguageAsync(rawInput, request, catalog, isSqlServer, isMySql, isOracle);
            if (nlResult != null)
            {
                return nlResult;
            }
        }

        // Route 2: Structured SQL repair with FULL database table + column + dialect awareness
        var sqlRepairResult = RepairStructuredSql(rawInput, request, catalog, isSqlServer, isMySql, isOracle);
        if (sqlRepairResult != null)
        {
            return sqlRepairResult;
        }

        // Route 3: Last-resort natural language reconstruction
        var fallbackNl = await ReconstructFromNaturalLanguageAsync(rawInput, request, catalog, isSqlServer, isMySql, isOracle);
        if (fallbackNl != null)
            return fallbackNl;

        var defaultTable = ResolveBestTables(rawInput, request.TableName, catalog).FirstOrDefault();
        string safeTable = defaultTable?.TableName
            ?? catalog.Tables.FirstOrDefault()?.TableName
            ?? catalog.AllTableNames.FirstOrDefault()
            ?? request.TableName
            ?? "Tables";
        int totalKnownTables = catalog.AllTableNames.Count > 0 ? catalog.AllTableNames.Count : catalog.Tables.Count;
        return new CopilotFixResponseDto
        {
            Success = true,
            FixedQuery = BuildBasicSelectAll(safeTable, isSqlServer, isMySql, isOracle),
            Explanation = $"Generated a valid {catalog.DatabaseTypeName} query for '{safeTable}' after inspecting '{catalog.ActiveDatabase}' ({totalKnownTables} tables available).",
            UsedEngine = "SchemaAwareCopilot",
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = totalKnownTables,
            InspectedTables = allTableNames.Take(20).ToList()
        };
    }

    // =========================================================================
    // ROUTE 1: FULL-SCHEMA NATURAL LANGUAGE TO SQL ENGINE
    // =========================================================================

    private async Task<CopilotFixResponseDto?> ReconstructFromNaturalLanguageAsync(
        string rawInput,
        CopilotFixRequestDto request,
        SchemaCatalog catalog,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        var matchedTables = ResolveBestTables(rawInput, request.TableName, catalog);
        if (matchedTables.Count == 0)
            return null;

        var primaryTable = matchedTables[0];
        var secondaryTables = matchedTables.Skip(1).Take(2).ToList();

        // Load lightweight cached sample values for matched table(s) to match real categorical values in user text
        await EnsureSampleValuesLoadedAsync(request.ConnectionId, catalog, matchedTables);

        var notes = new List<string>();
        bool useAliases = secondaryTables.Count > 0;
        var tableAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (useAliases)
        {
            tableAliases[primaryTable.TableName] = "t1";
            for (int i = 0; i < secondaryTables.Count; i++)
                tableAliases[secondaryTables[i].TableName] = $"t{i + 2}";
        }

        // Combined column list across all matched tables
        var scopedColumns = matchedTables
            .SelectMany(t => t.Columns.Select(c => (Table: t, Column: c)))
            .ToList();

        string FormatColRef(TableWithColumnsDto tbl, ColumnSchemaDto col)
        {
            string quoted = QuoteIdent(col.ColumnName, isSqlServer, isMySql);
            return useAliases && tableAliases.TryGetValue(tbl.TableName, out var alias)
                ? $"{alias}.{quoted}"
                : quoted;
        }

        // 1. Detect LIMIT / TOP N (e.g., "top 5", "first 10", "limit 20", "5 highest", "5 most expensive")
        int? limitVal = null;
        var limitMatch = Regex.Match(rawInput, @"\b(?:top|first|limit)\s*\(?(\d+)\)?\b", RegexOptions.IgnoreCase);
        if (!limitMatch.Success)
            limitMatch = Regex.Match(rawInput, @"\b(\d+)\s+(?:highest|lowest|most\s+expensive|cheapest|largest|smallest|newest|oldest|latest|best|worst|top)\b", RegexOptions.IgnoreCase);
        if (limitMatch.Success && int.TryParse(limitMatch.Groups[1].Value, out int parsedLim) && parsedLim > 0)
        {
            limitVal = parsedLim;
        }

        // 2. Detect DISTINCT
        bool isDistinct = Regex.IsMatch(rawInput, @"\b(?:distinct|unique|different)\b", RegexOptions.IgnoreCase);

        // 3. Detect Aggregations (COUNT, SUM, AVG, MAX, MIN)
        string? aggFunc = null;
        string aggAlias = "MetricValue";
        if (Regex.IsMatch(rawInput, @"\b(?:count|how\s+many|number\s+of)\b", RegexOptions.IgnoreCase))
        {
            aggFunc = "COUNT";
            aggAlias = "TotalCount";
        }
        else if (Regex.IsMatch(rawInput, @"\b(?:sum|total\s+(?:of\s+)?(?:revenue|amount|sales|salary|price|spend|stock|quantity|\w+)|revenue)\b", RegexOptions.IgnoreCase))
        {
            aggFunc = "SUM";
            aggAlias = "TotalAmount";
        }
        else if (Regex.IsMatch(rawInput, @"\b(?:avg|average|mean)\b", RegexOptions.IgnoreCase))
        {
            aggFunc = "AVG";
            aggAlias = "AverageValue";
        }
        else if (Regex.IsMatch(rawInput, @"\b(?:max|maximum)\b", RegexOptions.IgnoreCase))
        {
            aggFunc = "MAX";
            aggAlias = "MaxValue";
        }
        else if (Regex.IsMatch(rawInput, @"\b(?:min|minimum)\b", RegexOptions.IgnoreCase))
        {
            aggFunc = "MIN";
            aggAlias = "MinValue";
        }

        // 4. Detect GROUP BY column ("per department", "by category", "for each status", "grouped by country")
        (TableWithColumnsDto Table, ColumnSchemaDto Column)? groupByCol = null;
        var groupMatch = Regex.Match(rawInput, @"\b(?:group(?:ed)?\s+by|per|for\s+each|by)\s+\[?""?`?([a-zA-Z_][a-zA-Z0-9_]*)`?""?\]?", RegexOptions.IgnoreCase);
        if (groupMatch.Success)
        {
            string groupToken = groupMatch.Groups[1].Value;
            // Distinguish "order by salary" / "top 5 by price" from "group by department"
            bool isExplicitOrderContext = Regex.IsMatch(rawInput, $@"\b(?:order(?:ed)?|sort(?:ed)?)\s+by\s+{Regex.Escape(groupToken)}\b", RegexOptions.IgnoreCase);
            var resolvedGroup = ResolveScopedColumn(groupToken, scopedColumns);
            if (resolvedGroup != null && !isExplicitOrderContext)
            {
                bool isNumeric = IsNumericType(resolvedGroup.Value.Column.DataType);
                bool hasAggOrGroupWord = aggFunc != null || Regex.IsMatch(rawInput, @"\b(?:group(?:ed)?\s+by|per|for\s+each)\b", RegexOptions.IgnoreCase);
                if (hasAggOrGroupWord && (!isNumeric || Regex.IsMatch(rawInput, @"\bgroup(?:ed)?\s+by\b", RegexOptions.IgnoreCase)))
                {
                    groupByCol = resolvedGroup;
                }
            }
        }

        // 5. Extract WHERE conditions (explicit operators + natural language comparisons + real sample-value matches)
        var whereClauses = new List<string>();
        var usedFilterColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 5a. Explicit SQL/shorthand operators: col = val, col != val, col >= 100, etc.
        var explicitConds = Regex.Matches(
            rawInput,
            @"(?:\[?""?`?([a-zA-Z_][a-zA-Z0-9_]*)`?""?\]?)\s*(==|=|!=|<>|>=|<=|>|<)\s*('(?:''|[^'])*'|""[^""]*""|[a-zA-Z0-9_.\-@]+)",
            RegexOptions.IgnoreCase);

        foreach (Match m in explicitConds)
        {
            string rawCol = m.Groups[1].Value.Trim();
            string op = m.Groups[2].Value.Trim() == "==" ? "=" : m.Groups[2].Value.Trim();
            string rawVal = m.Groups[3].Value.Trim();

            if (SqlKeywords.Contains(rawCol) || ProseStopWords.Contains(rawCol)) continue;
            var resolved = ResolveScopedColumn(rawCol, scopedColumns);
            if (resolved == null) continue;

            string formattedVal = FormatSqlLiteral(rawVal, resolved.Value.Column);
            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} {op} {formattedVal}";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
                if (!resolved.Value.Column.ColumnName.Equals(rawCol, StringComparison.OrdinalIgnoreCase))
                    notes.Add($"mapped '{rawCol}' -> '{resolved.Value.Column.ColumnName}'");
            }
        }

        // 5b. BETWEEN X AND Y
        var betweenMatches = Regex.Matches(
            rawInput,
            @"\b([a-zA-Z_][a-zA-Z0-9_]*)\s+(?:is\s+)?between\s+('(?:''|[^'])*'|-?\d+(?:\.\d+)?)\s+and\s+('(?:''|[^'])*'|-?\d+(?:\.\d+)?)",
            RegexOptions.IgnoreCase);
        foreach (Match m in betweenMatches)
        {
            var resolved = ResolveScopedColumn(m.Groups[1].Value, scopedColumns);
            if (resolved == null) continue;
            string v1 = FormatSqlLiteral(m.Groups[2].Value, resolved.Value.Column);
            string v2 = FormatSqlLiteral(m.Groups[3].Value, resolved.Value.Column);
            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} BETWEEN {v1} AND {v2}";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
            }
        }

        // 5c. Natural-language numeric comparisons: "salary greater than 100000", "price under 300", "stock at least 100"
        var nlNumMatches = Regex.Matches(
            rawInput,
            @"\b([a-zA-Z_][a-zA-Z0-9_]*)\s+(?:is\s+)?(greater\s+than\s+or\s+equal\s+to|at\s+least|less\s+than\s+or\s+equal\s+to|at\s+most|greater\s+than|more\s+than|above|over|exceeds|less\s+than|below|under|equals?|not\s+equal\s+to)\s+\$?(-?\d+(?:\.\d+)?)\b",
            RegexOptions.IgnoreCase);
        foreach (Match m in nlNumMatches)
        {
            var resolved = ResolveScopedColumn(m.Groups[1].Value, scopedColumns);
            if (resolved == null) continue;
            string phrase = Regex.Replace(m.Groups[2].Value.ToLowerInvariant(), @"\s+", " ");
            string op = phrase switch
            {
                "greater than or equal to" or "at least" => ">=",
                "less than or equal to" or "at most" => "<=",
                "greater than" or "more than" or "above" or "over" or "exceeds" => ">",
                "less than" or "below" or "under" => "<",
                "not equal to" => "!=",
                _ => "="
            };
            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} {op} {m.Groups[3].Value}";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
            }
        }

        // 5d. LIKE / contains / starts with / ends with
        var likeMatches = Regex.Matches(
            rawInput,
            @"\b([a-zA-Z_][a-zA-Z0-9_]*)\s+(contains|containing|like|starts\s+with|starting\s+with|ends\s+with|ending\s+with)\s+['""]?([a-zA-Z0-9_\s\.\-@]+?)['""]?(?=\s+(?:and|or|order|group|limit|top)\b|$)",
            RegexOptions.IgnoreCase);
        foreach (Match m in likeMatches)
        {
            var resolved = ResolveScopedColumn(m.Groups[1].Value, scopedColumns);
            if (resolved == null) continue;
            string kind = m.Groups[2].Value.ToLowerInvariant();
            string val = m.Groups[3].Value.Trim().Replace("'", "''");
            string pattern = kind.StartsWith("start") ? $"{val}%" : (kind.StartsWith("end") ? $"%{val}" : $"%{val}%");
            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} LIKE '{pattern}'";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
            }
        }

        // 5e. IS NULL / IS NOT NULL
        var nullMatches = Regex.Matches(rawInput, @"\b([a-zA-Z_][a-zA-Z0-9_]*)\s+is\s+(not\s+)?(?:null|empty)\b", RegexOptions.IgnoreCase);
        foreach (Match m in nullMatches)
        {
            var resolved = ResolveScopedColumn(m.Groups[1].Value, scopedColumns);
            if (resolved == null) continue;
            string op = m.Groups[2].Success ? "IS NOT NULL" : "IS NULL";
            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} {op}";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
            }
        }

        // 5f. Natural-language equality: "<col> is <val>" or "<col> equals <val>"
        var nlEqMatches = Regex.Matches(
            rawInput,
            @"\b([a-zA-Z_][a-zA-Z0-9_]*)\s+(?:is|equals?)\s+['""]?([a-zA-Z0-9_\-@]+)['""]?",
            RegexOptions.IgnoreCase);
        foreach (Match m in nlEqMatches)
        {
            string rawCol = m.Groups[1].Value;
            string rawVal = m.Groups[2].Value;
            if (ProseStopWords.Contains(rawVal) || SqlKeywords.Contains(rawVal)) continue;
            var resolved = ResolveScopedColumn(rawCol, scopedColumns);
            if (resolved == null || usedFilterColumns.Contains(resolved.Value.Column.ColumnName)) continue;

            string clause = $"{FormatColRef(resolved.Value.Table, resolved.Value.Column)} = {FormatSqlLiteral(rawVal, resolved.Value.Column)}";
            if (!whereClauses.Contains(clause))
            {
                whereClauses.Add(clause);
                usedFilterColumns.Add(resolved.Value.Column.ColumnName);
            }
        }

        // 5g. LIVE SAMPLE-VALUE MATCHING against actual rows in the matched table(s)!
        // e.g. "employees in engineering", "completed orders", "customers from UAE", "products in Cloud Compute"
        foreach (var tbl in matchedTables)
        {
            if (!catalog.SampleValues.TryGetValue(tbl.TableName, out var colSampleMap))
                continue;

            foreach (var kvp in colSampleMap)
            {
                var colDef = tbl.Columns.FirstOrDefault(c => c.ColumnName.Equals(kvp.Key, StringComparison.OrdinalIgnoreCase));
                if (colDef == null || IsNumericType(colDef.DataType) || colDef.IsPrimaryKey) continue;
                if (usedFilterColumns.Contains(colDef.ColumnName)) continue;

                // Match longest sample value first (e.g. "Cloud Compute" before "Cloud")
                foreach (var sampleVal in kvp.Value.OrderByDescending(v => v.Length))
                {
                    if (sampleVal.Length < 2) continue;
                    // Avoid matching common English words or table/column names themselves
                    if (ProseStopWords.Contains(sampleVal) || matchedTables.Any(t => t.TableName.Equals(sampleVal, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (Regex.IsMatch(rawInput, $@"(?<![a-zA-Z0-9_]){Regex.Escape(sampleVal)}(?![a-zA-Z0-9_])", RegexOptions.IgnoreCase))
                    {
                        string clause = $"{FormatColRef(tbl, colDef)} = '{sampleVal.Replace("'", "''")}'";
                        if (!whereClauses.Contains(clause))
                        {
                            whereClauses.Add(clause);
                            usedFilterColumns.Add(colDef.ColumnName);
                            notes.Add($"matched value '{sampleVal}' in {tbl.TableName}.{colDef.ColumnName}");
                        }
                        break;
                    }
                }
            }
        }

        // 5h. Fallback "in/from <Value>" when sample didn't catch it (e.g. empty DB or uncached value)
        if (whereClauses.Count == 0)
        {
            var prepMatch = Regex.Match(rawInput, @"\b(?:in|from)\s+['""]?([A-Z][a-zA-Z0-9_\-]{2,})['""]?");
            if (prepMatch.Success)
            {
                string candidateVal = prepMatch.Groups[1].Value;
                bool isTableName = catalog.Tables.Any(t => t.TableName.Equals(candidateVal, StringComparison.OrdinalIgnoreCase) || Stem(t.TableName).Equals(Stem(candidateVal), StringComparison.OrdinalIgnoreCase));
                if (!isTableName && !ProseStopWords.Contains(candidateVal))
                {
                    var semanticCol = scopedColumns.FirstOrDefault(sc =>
                        Regex.IsMatch(sc.Column.ColumnName, @"(country|city|location|department|category|status|region|state|type)", RegexOptions.IgnoreCase));
                    if (semanticCol.Column != null)
                    {
                        whereClauses.Add($"{FormatColRef(semanticCol.Table, semanticCol.Column)} = '{candidateVal.Replace("'", "''")}'");
                        notes.Add($"inferred filter {semanticCol.Column.ColumnName} = '{candidateVal}'");
                    }
                }
            }
        }

        // 6. Determine SELECT projection columns
        var selectExpressions = new List<string>();

        if (aggFunc != null)
        {
            if (groupByCol != null)
            {
                selectExpressions.Add(FormatColRef(groupByCol.Value.Table, groupByCol.Value.Column));
            }

            if (aggFunc == "COUNT")
            {
                selectExpressions.Add($"COUNT(*) AS {QuoteIdent(aggAlias, isSqlServer, isMySql)}");
            }
            else
            {
                // Find the target numeric column mentioned in prompt, or best numeric column on primary table
                var aggTargetCol = FindNumericColumnInPrompt(rawInput, scopedColumns)
                    ?? scopedColumns.FirstOrDefault(sc => IsNumericType(sc.Column.DataType) && !sc.Column.IsPrimaryKey);

                if (aggTargetCol.Column != null)
                {
                    string aliasName = $"{aggFunc}_{aggTargetCol.Column.ColumnName}";
                    selectExpressions.Add($"{aggFunc}({FormatColRef(aggTargetCol.Table, aggTargetCol.Column)}) AS {QuoteIdent(aliasName, isSqlServer, isMySql)}");
                }
                else
                {
                    selectExpressions.Add($"COUNT(*) AS {QuoteIdent("TotalCount", isSqlServer, isMySql)}");
                }
            }
        }
        else
        {
            // Check if user explicitly asked for specific columns (either before FROM or in NL text like "show name and salary of employees")
            var explicitSelectCols = ExtractRequestedColumns(rawInput, scopedColumns, usedFilterColumns, groupByCol?.Column.ColumnName);
            if (explicitSelectCols.Count > 0)
            {
                foreach (var sc in explicitSelectCols)
                {
                    string expr = FormatColRef(sc.Table, sc.Column);
                    if (!selectExpressions.Contains(expr))
                        selectExpressions.Add(expr);
                }
            }
            else if (useAliases)
            {
                // Include meaningful non-password columns from joined tables
                foreach (var tbl in matchedTables)
                {
                    foreach (var col in tbl.Columns.Where(c => !c.ColumnName.Contains("password", StringComparison.OrdinalIgnoreCase)).Take(4))
                    {
                        selectExpressions.Add(FormatColRef(tbl, col));
                    }
                }
            }
            else
            {
                selectExpressions.Add("*");
            }
        }

        // 7. Detect ORDER BY
        // IMPORTANT: Never emit ORDER BY on a scalar aggregate (e.g. SELECT COUNT(*) with no GROUP BY) — illegal in SQL Server/PostgreSQL/Oracle!
        string orderByClause = string.Empty;
        bool isScalarAggregate = aggFunc != null && groupByCol == null;

        if (!isScalarAggregate)
        {
            var explicitOrder = Regex.Match(rawInput, @"\b(?:order(?:ed)?|sort(?:ed)?)\s+by\s+\[?""?`?([a-zA-Z_][a-zA-Z0-9_]*)`?""?\]?(?:\s+(ASC|DESC|ascending|descending))?", RegexOptions.IgnoreCase);
            bool wantsDesc = Regex.IsMatch(rawInput, @"\b(?:desc|descending|highest|most\s+expensive|largest|biggest|newest|latest)\b", RegexOptions.IgnoreCase)
                || (limitVal.HasValue && limitVal.Value <= 50 && Regex.IsMatch(rawInput, @"\btop\s+\d+\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(rawInput, @"^\s*SELECT\s+TOP\b", RegexOptions.IgnoreCase));
            bool wantsAsc = Regex.IsMatch(rawInput, @"\b(?:asc|ascending|lowest|cheapest|smallest|oldest)\b", RegexOptions.IgnoreCase);

            if (explicitOrder.Success)
            {
                var resolvedOrd = ResolveScopedColumn(explicitOrder.Groups[1].Value, scopedColumns);
                if (resolvedOrd != null)
                {
                    string dir = explicitOrder.Groups[2].Success
                        ? (explicitOrder.Groups[2].Value.StartsWith("desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC")
                        : (wantsDesc && !wantsAsc ? "DESC" : "ASC");
                    orderByClause = $"ORDER BY {FormatColRef(resolvedOrd.Value.Table, resolvedOrd.Value.Column)} {dir}";
                }
            }
            else if (aggFunc != null && groupByCol != null)
            {
                orderByClause = $"ORDER BY 2 DESC";
            }
            else if (wantsDesc || wantsAsc)
            {
                var sortCol = FindOrderColumnInPrompt(rawInput, scopedColumns);
                if (sortCol != null)
                {
                    string dir = wantsAsc && !wantsDesc ? "ASC" : "DESC";
                    orderByClause = $"ORDER BY {FormatColRef(sortCol.Value.Table, sortCol.Value.Column)} {dir}";
                }
            }
        }
        else
        {
            // Scalar aggregate returns 1 row — suppress redundant TOP/LIMIT
            limitVal = null;
        }

        // 8. Build JOIN clauses if multiple tables matched
        var joinClauses = new List<string>();
        foreach (var sec in secondaryTables)
        {
            var joinCondition = InferJoinCondition(primaryTable, sec, catalog.Relations, tableAliases, isSqlServer, isMySql);
            string secRef = QuoteIdent(sec.TableName, isSqlServer, isMySql);
            if (useAliases) secRef += $" {tableAliases[sec.TableName]}";
            if (!string.IsNullOrEmpty(joinCondition))
            {
                joinClauses.Add($"INNER JOIN {secRef} ON {joinCondition}");
                notes.Add($"joined '{primaryTable.TableName}' with '{sec.TableName}'");
            }
        }

        // 9. Assemble final dialect-accurate SQL
        var sb = new StringBuilder();
        sb.Append("SELECT ");
        if (isDistinct) sb.Append("DISTINCT ");
        if (isSqlServer && limitVal.HasValue) sb.Append($"TOP {limitVal.Value} ");
        sb.Append(string.Join(", ", selectExpressions));

        string primaryRef = QuoteIdent(primaryTable.TableName, isSqlServer, isMySql);
        if (useAliases) primaryRef += $" {tableAliases[primaryTable.TableName]}";
        sb.Append($"\nFROM {primaryRef}");

        foreach (var jc in joinClauses)
        {
            sb.Append('\n').Append(jc);
        }

        if (whereClauses.Count > 0)
        {
            sb.Append($"\nWHERE {string.Join(" AND ", whereClauses)}");
        }

        if (groupByCol != null)
        {
            sb.Append($"\nGROUP BY {FormatColRef(groupByCol.Value.Table, groupByCol.Value.Column)}");
        }

        if (!string.IsNullOrEmpty(orderByClause))
        {
            sb.Append('\n').Append(orderByClause);
        }

        if (limitVal.HasValue && !isSqlServer)
        {
            sb.Append(isOracle
                ? $"\nFETCH FIRST {limitVal.Value} ROWS ONLY"
                : $"\nLIMIT {limitVal.Value}");
        }

        sb.Append(';');

        string matchedList = string.Join(", ", matchedTables.Select(t => t.TableName));
        string extraNotes = notes.Count > 0 ? $" ({string.Join("; ", notes)})" : "";

        return new CopilotFixResponseDto
        {
            Success = true,
            FixedQuery = sb.ToString(),
            Explanation = $"Generated {catalog.DatabaseTypeName} query using real schema table(s) [{matchedList}] from '{catalog.ActiveDatabase}' ({catalog.Tables.Count} tables inspected){extraNotes}.",
            UsedEngine = "SchemaAwareCopilot",
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = catalog.Tables.Count,
            InspectedTables = matchedTables.Select(t => t.TableName).ToList()
        };
    }

    // =========================================================================
    // ROUTE 2: STRUCTURED SQL REPAIR (KEYWORDS, TABLES, COLUMNS, DIALECT)
    // =========================================================================

    private CopilotFixResponseDto? RepairStructuredSql(
        string rawInput,
        CopilotFixRequestDto request,
        SchemaCatalog catalog,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        string fixedSql = rawInput;
        var fixesApplied = new List<string>();

        // 1. Repair SQL keyword typos outside string literals
        fixedSql = RepairSqlKeywordTypos(fixedSql, fixesApplied);

        // 2. Repair table names after FROM / JOIN / UPDATE / INTO against ALL real tables in the DB
        var referencedTables = new List<TableWithColumnsDto>();
        if (catalog.Tables.Count > 0)
        {
            fixedSql = Regex.Replace(
                fixedSql,
                @"(\b(?:FROM|JOIN|UPDATE|INTO)\s+(?:(?:\[?[\w]+\]?|""[\w]+""|`[\w]+`)\s*\.\s*)?)(\[?[a-zA-Z_][a-zA-Z0-9_]*\]?|""[a-zA-Z_][a-zA-Z0-9_]*""|`[a-zA-Z_][a-zA-Z0-9_]*`)",
                m =>
                {
                    string prefix = m.Groups[1].Value;
                    string rawToken = m.Groups[2].Value;
                    string cleanToken = rawToken.Trim('[', ']', '"', '`');

                    var matchedTbl = ResolveTableByName(cleanToken, catalog.Tables);
                    if (matchedTbl != null)
                    {
                        if (!referencedTables.Any(t => t.TableName.Equals(matchedTbl.TableName, StringComparison.OrdinalIgnoreCase)))
                            referencedTables.Add(matchedTbl);

                        bool isPostgresDialect = !isSqlServer && !isMySql && !isOracle && catalog.DatabaseTypeName.Contains("postgre", StringComparison.OrdinalIgnoreCase);
                        bool needsCaseQuotes = isPostgresDialect
                            && matchedTbl.TableName.Any(char.IsUpper)
                            && (!rawToken.StartsWith("\"") || !matchedTbl.TableName.Equals(cleanToken, StringComparison.Ordinal));

                        if (!matchedTbl.TableName.Equals(cleanToken, StringComparison.OrdinalIgnoreCase) || needsCaseQuotes)
                        {
                            fixesApplied.Add(needsCaseQuotes && matchedTbl.TableName.Equals(cleanToken, StringComparison.OrdinalIgnoreCase)
                                ? $"quoted case-sensitive table \"{matchedTbl.TableName}\" for PostgreSQL"
                                : $"corrected table '{cleanToken}' to '{matchedTbl.TableName}'");
                            return prefix + QuoteIdent(matchedTbl.TableName, isSqlServer, isMySql);
                        }
                    }
                    return m.Value;
                },
                RegexOptions.IgnoreCase);
        }

        // Collect all columns from referenced tables (or fallback to all tables / selected table)
        var scopedCols = referencedTables.Count > 0
            ? referencedTables.SelectMany(t => t.Columns).ToList()
            : catalog.Tables.FirstOrDefault(t => t.TableName.Equals(request.TableName, StringComparison.OrdinalIgnoreCase))?.Columns
              ?? request.AvailableColumns
              ?? catalog.Tables.SelectMany(t => t.Columns).ToList();

        // 3. Dialect TOP / LIMIT / FETCH FIRST & identifier quoting
        if (!isSqlServer)
        {
            var topMatch = Regex.Match(fixedSql, @"SELECT\s+TOP\s*\(?(\d+)\)?\s+", RegexOptions.IgnoreCase);
            if (topMatch.Success)
            {
                string limitCount = topMatch.Groups[1].Value;
                fixedSql = fixedSql.Remove(topMatch.Index, topMatch.Length).Insert(topMatch.Index, "SELECT ");
                fixedSql = Regex.Replace(fixedSql, @";?\s*LIMIT\s+\d+\s*;?", "", RegexOptions.IgnoreCase).TrimEnd(';', ' ');
                fixedSql += isOracle ? $" FETCH FIRST {limitCount} ROWS ONLY;" : $" LIMIT {limitCount};";
                fixesApplied.Add($"converted T-SQL TOP {limitCount} to {catalog.DatabaseTypeName} {(isOracle ? "FETCH FIRST" : "LIMIT")} {limitCount}");
            }

            if (fixedSql.Contains('[') && fixedSql.Contains(']'))
            {
                string openQ = isMySql ? "`" : "\"";
                fixedSql = Regex.Replace(fixedSql, @"\[([a-zA-Z0-9_]+)\]", $"{openQ}$1{openQ}");
                fixesApplied.Add($"converted bracket quotes to {catalog.DatabaseTypeName} identifier quotes");
            }

            // Cross-dialect SQL function translation for PostgreSQL / MySQL / Oracle / SQLite
            if (Regex.IsMatch(fixedSql, @"\bIIF\s*\(", RegexOptions.IgnoreCase))
            {
                fixedSql = CrossDialectObjectMigrator.ReplaceFunctionCallsBalanced(fixedSql, "IIF", args =>
                    args.Count == 3
                        ? (isMySql ? $"IF({args[0].Trim()}, {args[1].Trim()}, {args[2].Trim()})" : $"CASE WHEN {args[0].Trim()} THEN {args[1].Trim()} ELSE {args[2].Trim()} END")
                        : null);
                fixesApplied.Add($"converted T-SQL IIF() to {catalog.DatabaseTypeName} conditional syntax");
            }
            if (Regex.IsMatch(fixedSql, @"\bCHARINDEX\s*\(", RegexOptions.IgnoreCase))
            {
                fixedSql = CrossDialectObjectMigrator.ReplaceFunctionCallsBalanced(fixedSql, "CHARINDEX", args =>
                    args.Count >= 2
                        ? (isMySql ? $"LOCATE({args[0].Trim()}, {args[1].Trim()})" : isOracle ? $"INSTR({args[1].Trim()}, {args[0].Trim()})" : $"STRPOS({args[1].Trim()}, {args[0].Trim()})")
                        : null);
                fixesApplied.Add($"converted T-SQL CHARINDEX() to {catalog.DatabaseTypeName} string search");
            }
            if (Regex.IsMatch(fixedSql, @"\bISNULL\s*\(", RegexOptions.IgnoreCase))
            {
                string repl = isOracle ? "NVL(" : (isMySql ? "IFNULL(" : "COALESCE(");
                fixedSql = Regex.Replace(fixedSql, @"\bISNULL\s*\(", repl, RegexOptions.IgnoreCase);
                fixesApplied.Add($"converted ISNULL() to {repl.TrimEnd('(')}()");
            }
            if (Regex.IsMatch(fixedSql, @"\bGET(?:UTC)?DATE\s*\(\s*\)", RegexOptions.IgnoreCase))
            {
                string repl = isOracle ? "SYSDATE" : (isMySql ? "NOW()" : "CURRENT_TIMESTAMP");
                fixedSql = Regex.Replace(fixedSql, @"\bGET(?:UTC)?DATE\s*\(\s*\)", repl, RegexOptions.IgnoreCase);
                fixesApplied.Add($"converted GETDATE() to {repl}");
            }
            if (!isOracle && Regex.IsMatch(fixedSql, @"\bNVL\s*\(", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bNVL\s*\(", "COALESCE(", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted Oracle NVL() to COALESCE()");
            }
            if (isOracle && Regex.IsMatch(fixedSql, @"\bLIMIT\s+(\d+)\b", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bLIMIT\s+(\d+)\b", "FETCH FIRST $1 ROWS ONLY", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted LIMIT to Oracle FETCH FIRST ... ROWS ONLY");
            }
            if (Regex.IsMatch(fixedSql, @"\bAS\s+N?VARCHAR\s*(?:\(\s*(?:MAX|\d+)\s*\))?", RegexOptions.IgnoreCase) && !isMySql && !isOracle)
            {
                fixedSql = Regex.Replace(fixedSql, @"\bAS\s+N?VARCHAR\s*(?:\(\s*(?:MAX|\d+)\s*\))?", "AS TEXT", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted NVARCHAR/VARCHAR cast to TEXT");
            }
        }
        else
        {
            var limitMatch = Regex.Match(fixedSql, @"\bLIMIT\s+(\d+)\b", RegexOptions.IgnoreCase);
            if (limitMatch.Success)
            {
                string limitCount = limitMatch.Groups[1].Value;
                fixedSql = Regex.Replace(fixedSql, @"\bLIMIT\s+\d+\b", "", RegexOptions.IgnoreCase).TrimEnd(';', ' ');
                if (!Regex.IsMatch(fixedSql, @"\bSELECT\s+TOP\b", RegexOptions.IgnoreCase))
                {
                    fixedSql = Regex.Replace(fixedSql, @"\bSELECT\s+", $"SELECT TOP {limitCount} ", RegexOptions.IgnoreCase);
                }
                fixesApplied.Add($"converted LIMIT {limitCount} to T-SQL TOP {limitCount}");
            }

            if (fixedSql.Contains('`'))
            {
                fixedSql = Regex.Replace(fixedSql, @"`([a-zA-Z0-9_]+)`", "[$1]");
                fixesApplied.Add("converted MySQL backticks to T-SQL brackets");
            }
            if (Regex.IsMatch(fixedSql, @"\bILIKE\b", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bILIKE\b", "LIKE", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted PostgreSQL ILIKE to T-SQL LIKE");
            }
            if (Regex.IsMatch(fixedSql, @"\bNOW\s*\(\s*\)", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bNOW\s*\(\s*\)", "GETDATE()", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted NOW() to T-SQL GETDATE()");
            }
            if (Regex.IsMatch(fixedSql, @"\bNVL\s*\(", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bNVL\s*\(", "ISNULL(", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted Oracle NVL() to T-SQL ISNULL()");
            }
            if (Regex.IsMatch(fixedSql, @"\bLENGTH\s*\(", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bLENGTH\s*\(", "LEN(", RegexOptions.IgnoreCase);
                fixesApplied.Add("converted LENGTH() to T-SQL LEN()");
            }
        }

        // 4. Fix == operator to =
        if (fixedSql.Contains("=="))
        {
            fixedSql = Regex.Replace(fixedSql, @"(?<![=!<>])==(?!=)", "=");
            fixesApplied.Add("replaced '==' with SQL '='");
        }

        // 5. Fix trailing comma before FROM (e.g., "SELECT Id, Name, FROM Employees")
        if (Regex.IsMatch(fixedSql, @",\s+FROM\b", RegexOptions.IgnoreCase))
        {
            fixedSql = Regex.Replace(fixedSql, @",\s+(FROM\b)", " $1", RegexOptions.IgnoreCase);
            fixesApplied.Add("removed trailing comma before FROM");
        }

        // 6. Fix unquoted string literal comparisons in WHERE
        fixedSql = FixUnquotedStringComparisons(fixedSql, scopedCols, fixesApplied);

        // 7. Schema-aware fuzzy column name repair against real columns of referenced table(s)
        if (scopedCols.Count > 0)
        {
            var refTableNameSet = new HashSet<string>(
                referencedTables.Select(t => t.TableName).Concat(catalog.Tables.Select(t => t.TableName)),
                StringComparer.OrdinalIgnoreCase);
            fixedSql = RepairSchemaColumnTypos(fixedSql, refTableNameSet, scopedCols, fixesApplied);
        }

        // 8. Aggregate / ORDER BY / GROUP BY SQL validation & error-driven repair
        bool hasAggregate = Regex.IsMatch(fixedSql, @"\b(?:COUNT|SUM|AVG|MIN|MAX)\s*\(", RegexOptions.IgnoreCase);
        bool hasGroupBy = Regex.IsMatch(fixedSql, @"\bGROUP\s+BY\b", RegexOptions.IgnoreCase);
        bool hasOrderBy = Regex.IsMatch(fixedSql, @"\bORDER\s+BY\b", RegexOptions.IgnoreCase);
        string errMsg = request.ErrorMessage ?? string.Empty;

        if (hasAggregate && !hasGroupBy && (hasOrderBy || errMsg.Contains("ORDER BY clause", StringComparison.OrdinalIgnoreCase)))
        {
            fixedSql = Regex.Replace(fixedSql, @"\s*\bORDER\s+BY\s+[\s\S]*?(?=(?:\bLIMIT\b|\bFETCH\b|;|$))", "", RegexOptions.IgnoreCase).TrimEnd();
            fixesApplied.Add("removed invalid ORDER BY clause from scalar aggregate query without GROUP BY");

            if (Regex.IsMatch(fixedSql, @"\bSELECT\s+TOP\s*\(?\d+\)?\s+", RegexOptions.IgnoreCase))
            {
                fixedSql = Regex.Replace(fixedSql, @"\bSELECT\s+TOP\s*\(?\d+\)?\s+", "SELECT ", RegexOptions.IgnoreCase);
                fixesApplied.Add("removed redundant TOP N from single-row aggregate");
            }
        }

        // 8b. Error-driven missing GROUP BY column repair
        var groupErrMatch = Regex.Match(errMsg, @"(?:Column\s+[""']?(?:[\w]+\.)?([\w]+)[""']?\s+is\s+invalid\s+in\s+the\s+select\s+list|column\s+[""']?(?:[\w]+\.)?([\w]+)[""']?\s+must\s+appear\s+in\s+the\s+GROUP\s+BY)", RegexOptions.IgnoreCase);
        if (groupErrMatch.Success)
        {
            string missingCol = !string.IsNullOrWhiteSpace(groupErrMatch.Groups[1].Value)
                ? groupErrMatch.Groups[1].Value
                : groupErrMatch.Groups[2].Value;
            if (!string.IsNullOrWhiteSpace(missingCol))
            {
                string qCol = QuoteIdent(missingCol, isSqlServer, isMySql);
                if (hasGroupBy)
                {
                    fixedSql = Regex.Replace(fixedSql, @"(\bGROUP\s+BY\s+[^\r\n;]+)", $"$1, {qCol}", RegexOptions.IgnoreCase);
                }
                else
                {
                    fixedSql = Regex.Replace(fixedSql, @"(?=\bORDER\s+BY\b|\bLIMIT\b|\bFETCH\b|;|$)", $"\nGROUP BY {qCol} ", RegexOptions.IgnoreCase);
                }
                fixesApplied.Add($"added missing column {qCol} to GROUP BY clause");
            }
        }

        fixedSql = CleanSql(fixedSql);

        if (fixesApplied.Count > 0)
        {
            return new CopilotFixResponseDto
            {
                Success = true,
                FixedQuery = fixedSql,
                Explanation = $"Repaired {catalog.DatabaseTypeName} query against '{catalog.ActiveDatabase}' ({catalog.Tables.Count} tables scanned): {string.Join("; ", fixesApplied)}.",
                UsedEngine = "SchemaAwareCopilot",
                ActiveDatabase = catalog.ActiveDatabase,
                TablesScanned = catalog.Tables.Count,
                InspectedTables = referencedTables.Count > 0
                    ? referencedTables.Select(t => t.TableName).ToList()
                    : catalog.Tables.Select(t => t.TableName).Take(10).ToList()
            };
        }

        return null;
    }

    // =========================================================================
    // MONGODB QUERY RECONSTRUCTION
    // =========================================================================

    private async Task<CopilotFixResponseDto> BuildMongoSuggestionAsync(string rawInput, CopilotFixRequestDto request, SchemaCatalog catalog)
    {
        var matchedTables = ResolveBestTables(rawInput, request.TableName, catalog);
        var collection = matchedTables.FirstOrDefault() ?? catalog.Tables.FirstOrDefault();
        string colName = collection?.TableName ?? request.TableName ?? "items";

        await EnsureSampleValuesLoadedAsync(request.ConnectionId, catalog, matchedTables);

        var filterParts = new List<string>();
        if (collection != null)
        {
            var scoped = collection.Columns.Select(c => (Table: collection, Column: c)).ToList();
            var conds = Regex.Matches(rawInput, @"([a-zA-Z_][a-zA-Z0-9_]*)\s*(=|!=|>|<|>=|<=)\s*('(?:''|[^'])*'|""[^""]*""|[a-zA-Z0-9_.\-@]+)");
            foreach (Match m in conds)
            {
                var resolved = ResolveScopedColumn(m.Groups[1].Value, scoped);
                if (resolved == null) continue;
                string field = resolved.Value.Column.ColumnName;
                string op = m.Groups[2].Value;
                string rawVal = m.Groups[3].Value.Trim('\'', '"');
                bool isNum = double.TryParse(rawVal, NumberStyles.Any, CultureInfo.InvariantCulture, out _);
                string jsonVal = isNum ? rawVal : $"\"{rawVal.Replace("\"", "\\\"")}\"";

                string expr = op switch
                {
                    "=" => $"\"{field}\": {jsonVal}",
                    "!=" => $"\"{field}\": {{ \"$ne\": {jsonVal} }}",
                    ">" => $"\"{field}\": {{ \"$gt\": {jsonVal} }}",
                    ">=" => $"\"{field}\": {{ \"$gte\": {jsonVal} }}",
                    "<" => $"\"{field}\": {{ \"$lt\": {jsonVal} }}",
                    "<=" => $"\"{field}\": {{ \"$lte\": {jsonVal} }}",
                    _ => $"\"{field}\": {jsonVal}"
                };
                filterParts.Add(expr);
            }
        }

        string mongoQuery = $"{colName}: {{ {string.Join(", ", filterParts)} }}";
        return new CopilotFixResponseDto
        {
            Success = true,
            FixedQuery = mongoQuery,
            Explanation = $"Constructed MongoDB filter query for collection '{colName}' (scanned {catalog.Tables.Count} collections in '{catalog.ActiveDatabase}').",
            UsedEngine = "SchemaAwareCopilot",
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = catalog.Tables.Count,
            InspectedTables = new List<string> { colName }
        };
    }

    // =========================================================================
    // SCHEMA MATCHING & JOIN INFERENCE HELPERS
    // =========================================================================

    private static List<TableWithColumnsDto> ResolveBestTables(string input, string? hintTable, SchemaCatalog catalog)
    {
        if (catalog.Tables.Count == 0)
            return new List<TableWithColumnsDto>();

        var scored = new Dictionary<string, (TableWithColumnsDto Table, int Score)>(StringComparer.OrdinalIgnoreCase);

        void AddScore(TableWithColumnsDto tbl, int points)
        {
            if (scored.TryGetValue(tbl.TableName, out var existing))
                scored[tbl.TableName] = (tbl, existing.Score + points);
            else
                scored[tbl.TableName] = (tbl, points);
        }

        // Tokenize input words
        var tokens = Regex.Matches(input, @"[a-zA-Z_][a-zA-Z0-9_]*")
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Explicit FROM / JOIN table boost
        var fromMatches = Regex.Matches(input, @"\b(?:FROM|JOIN)\s+(?:(?:\[?[\w]+\]?|""[\w]+""|`[\w]+`)\s*\.\s*)?\[?""?`?([a-zA-Z_][a-zA-Z0-9_]*)`?""?\]?", RegexOptions.IgnoreCase);
        var explicitTableTokens = fromMatches.Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var tbl in catalog.Tables)
        {
            string rawTblName = tbl.TableName.Contains('.') ? tbl.TableName.Split('.').Last() : tbl.TableName;
            string tblStem = Stem(rawTblName);

            foreach (var tok in tokens)
            {
                if (SqlKeywords.Contains(tok) || (ProseStopWords.Contains(tok) && !tok.Equals(rawTblName, StringComparison.OrdinalIgnoreCase)))
                    continue;

                bool isExplicit = explicitTableTokens.Contains(tok);
                int mult = isExplicit ? 3 : 1;

                if (rawTblName.Equals(tok, StringComparison.OrdinalIgnoreCase))
                {
                    AddScore(tbl, 100 * mult);
                }
                else if (tblStem.Equals(Stem(tok), StringComparison.OrdinalIgnoreCase) && tok.Length >= 3)
                {
                    AddScore(tbl, 90 * mult);
                }
                else if (tok.Length >= 4 && Levenshtein(tok.ToLowerInvariant(), rawTblName.ToLowerInvariant()) <= (rawTblName.Length >= 7 ? 2 : 1))
                {
                    AddScore(tbl, 65 * mult);
                }
            }

            // Column-driven scoring: if user mentions columns belonging to this table!
            int colHits = 0;
            foreach (var col in tbl.Columns)
            {
                string colNorm = col.ColumnName.Replace("_", "").ToLowerInvariant();
                if (colNorm == "id" || colNorm == "name") continue; // Too generic on its own

                foreach (var tok in tokens)
                {
                    if (ProseStopWords.Contains(tok) || SqlKeywords.Contains(tok) || tok.Length < 3) continue;
                    string tokNorm = tok.Replace("_", "").ToLowerInvariant();
                    if (colNorm == tokNorm || Stem(colNorm) == Stem(tokNorm))
                    {
                        colHits++;
                        AddScore(tbl, 35);
                        break;
                    }
                    else if (tokNorm.Length >= 5 && Levenshtein(tokNorm, colNorm) <= 1)
                    {
                        colHits++;
                        AddScore(tbl, 20);
                        break;
                    }
                }
            }

            // Semantic domain hints (e.g. "revenue" -> Orders.TotalAmount, "staff" -> Employees)
            if (Regex.IsMatch(input, @"\b(?:revenue|sales|spend|purchase|purchases)\b", RegexOptions.IgnoreCase) &&
                tbl.Columns.Any(c => c.ColumnName.Contains("Total", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Contains("Amount", StringComparison.OrdinalIgnoreCase)))
            {
                AddScore(tbl, 45);
            }
            if (Regex.IsMatch(input, @"\b(?:staff|worker|workers|personnel|payroll)\b", RegexOptions.IgnoreCase) &&
                tbl.Columns.Any(c => c.ColumnName.Contains("Salary", StringComparison.OrdinalIgnoreCase)))
            {
                AddScore(tbl, 45);
            }
            if (Regex.IsMatch(input, @"\b(?:inventory|stock|catalog|item|items|expensive|cheapest)\b", RegexOptions.IgnoreCase) &&
                tbl.Columns.Any(c => c.ColumnName.Contains("Price", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Contains("Stock", StringComparison.OrdinalIgnoreCase)))
            {
                AddScore(tbl, 45);
            }
        }

        var ordered = scored.Values
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ToList();

        if (ordered.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(hintTable))
            {
                var hintMatch = catalog.Tables.FirstOrDefault(t => t.TableName.Equals(hintTable, StringComparison.OrdinalIgnoreCase));
                if (hintMatch != null) return new List<TableWithColumnsDto> { hintMatch };
            }
            return new List<TableWithColumnsDto> { catalog.Tables[0] };
        }

        var result = new List<TableWithColumnsDto> { ordered[0].Table };

        // Include a second table ONLY if it was explicitly named (score >= 85) or user explicitly asked for a join
        bool wantsJoin = Regex.IsMatch(input, @"\b(?:join|combine|with\s+their|along\s+with|and\s+their)\b", RegexOptions.IgnoreCase);
        foreach (var candidate in ordered.Skip(1))
        {
            if (candidate.Score >= 85 || (wantsJoin && candidate.Score >= 40))
            {
                result.Add(candidate.Table);
                if (result.Count >= 3) break;
            }
        }

        return result;
    }

    private static string InferJoinCondition(
        TableWithColumnsDto t1,
        TableWithColumnsDto t2,
        List<TableRelationDto> relations,
        Dictionary<string, string> aliases,
        bool isSqlServer,
        bool isMySql)
    {
        string a1 = aliases[t1.TableName];
        string a2 = aliases[t2.TableName];

        // 1. Real Foreign Key relation from database metadata
        var rel = relations.FirstOrDefault(r =>
            (r.PKTable.Equals(t1.TableName, StringComparison.OrdinalIgnoreCase) && r.FKTable.Equals(t2.TableName, StringComparison.OrdinalIgnoreCase)) ||
            (r.PKTable.Equals(t2.TableName, StringComparison.OrdinalIgnoreCase) && r.FKTable.Equals(t1.TableName, StringComparison.OrdinalIgnoreCase)));

        if (rel != null)
        {
            bool t1IsPk = rel.PKTable.Equals(t1.TableName, StringComparison.OrdinalIgnoreCase);
            string c1 = QuoteIdent(t1IsPk ? rel.PKColumn : rel.FKColumn, isSqlServer, isMySql);
            string c2 = QuoteIdent(t1IsPk ? rel.FKColumn : rel.PKColumn, isSqlServer, isMySql);
            return $"{a1}.{c1} = {a2}.{c2}";
        }

        // 2. Naming conventions: <T2Singular>Id -> Id or <T1Singular>Id -> Id
        string s1 = Stem(t1.TableName);
        string s2 = Stem(t2.TableName);

        var t1FkToT2 = t1.Columns.FirstOrDefault(c => c.ColumnName.Equals($"{s2}Id", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Equals($"{s2}_Id", StringComparison.OrdinalIgnoreCase));
        var t2Pk = t2.Columns.FirstOrDefault(c => c.IsPrimaryKey) ?? t2.Columns.FirstOrDefault(c => c.ColumnName.Equals("Id", StringComparison.OrdinalIgnoreCase));
        if (t1FkToT2 != null && t2Pk != null)
            return $"{a1}.{QuoteIdent(t1FkToT2.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2Pk.ColumnName, isSqlServer, isMySql)}";

        var t2FkToT1 = t2.Columns.FirstOrDefault(c => c.ColumnName.Equals($"{s1}Id", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Equals($"{s1}_Id", StringComparison.OrdinalIgnoreCase));
        var t1Pk = t1.Columns.FirstOrDefault(c => c.IsPrimaryKey) ?? t1.Columns.FirstOrDefault(c => c.ColumnName.Equals("Id", StringComparison.OrdinalIgnoreCase));
        if (t2FkToT1 != null && t1Pk != null)
            return $"{a1}.{QuoteIdent(t1Pk.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2FkToT1.ColumnName, isSqlServer, isMySql)}";

        // 3. Name-based match: e.g. Employees.Department = Departments.Name, Products.Category = Categories.Name
        var t1RefByName = t1.Columns.FirstOrDefault(c => Stem(c.ColumnName).Equals(s2, StringComparison.OrdinalIgnoreCase));
        var t2NameCol = t2.Columns.FirstOrDefault(c => c.ColumnName.Equals("Name", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Equals("Company", StringComparison.OrdinalIgnoreCase));
        if (t1RefByName != null && t2NameCol != null)
            return $"{a1}.{QuoteIdent(t1RefByName.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2NameCol.ColumnName, isSqlServer, isMySql)}";

        var t2RefByName = t2.Columns.FirstOrDefault(c => Stem(c.ColumnName).Equals(s1, StringComparison.OrdinalIgnoreCase));
        var t1NameCol = t1.Columns.FirstOrDefault(c => c.ColumnName.Equals("Name", StringComparison.OrdinalIgnoreCase) || c.ColumnName.Equals("Company", StringComparison.OrdinalIgnoreCase));
        if (t2RefByName != null && t1NameCol != null)
            return $"{a1}.{QuoteIdent(t1NameCol.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2RefByName.ColumnName, isSqlServer, isMySql)}";

        // 4. CustomerName <-> Company / Name
        var t1Cust = t1.Columns.FirstOrDefault(c => c.ColumnName.Contains(s2, StringComparison.OrdinalIgnoreCase));
        if (t1Cust != null && t2NameCol != null)
            return $"{a1}.{QuoteIdent(t1Cust.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2NameCol.ColumnName, isSqlServer, isMySql)}";

        var t2Cust = t2.Columns.FirstOrDefault(c => c.ColumnName.Contains(s1, StringComparison.OrdinalIgnoreCase));
        if (t2Cust != null && t1NameCol != null)
            return $"{a1}.{QuoteIdent(t1NameCol.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2Cust.ColumnName, isSqlServer, isMySql)}";

        // 5. Shared non-Id column name
        var shared = t1.Columns.FirstOrDefault(c1 => !c1.ColumnName.Equals("Id", StringComparison.OrdinalIgnoreCase) &&
            t2.Columns.Any(c2 => c2.ColumnName.Equals(c1.ColumnName, StringComparison.OrdinalIgnoreCase)));
        if (shared != null)
            return $"{a1}.{QuoteIdent(shared.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(shared.ColumnName, isSqlServer, isMySql)}";

        // Fallback to Id = Id
        if (t1Pk != null && t2Pk != null)
            return $"{a1}.{QuoteIdent(t1Pk.ColumnName, isSqlServer, isMySql)} = {a2}.{QuoteIdent(t2Pk.ColumnName, isSqlServer, isMySql)}";

        return string.Empty;
    }

    private static List<(TableWithColumnsDto Table, ColumnSchemaDto Column)> ExtractRequestedColumns(
        string rawInput,
        List<(TableWithColumnsDto Table, ColumnSchemaDto Column)> scopedColumns,
        HashSet<string> usedFilterColumns,
        string? groupByColName)
    {
        var result = new List<(TableWithColumnsDto Table, ColumnSchemaDto Column)>();

        // If user wrote explicit columns before FROM (e.g. "FullName, Salary from Employees" or "Name + Price from Products")
        var fromIdx = Regex.Match(rawInput, @"\bFROM\b", RegexOptions.IgnoreCase);
        if (fromIdx.Success && fromIdx.Index > 0)
        {
            string beforeFrom = Regex.Replace(rawInput.Substring(0, fromIdx.Index), @"^\s*SELECT\s+(?:DISTINCT\s+)?(?:TOP\s*\(?\d+\)?\s+)?", "", RegexOptions.IgnoreCase).Trim();
            if (beforeFrom == "*") return result;

            var parts = Regex.Split(beforeFrom, @"\s*(?:,|\+|&|\band\b)\s*", RegexOptions.IgnoreCase);
            foreach (var part in parts)
            {
                string tok = part.Trim().Trim('[', ']', '"', '`');
                if (string.IsNullOrWhiteSpace(tok) || ProseStopWords.Contains(tok) || SqlKeywords.Contains(tok)) continue;
                var resolved = ResolveScopedColumn(tok, scopedColumns);
                if (resolved != null && !result.Any(r => r.Column.ColumnName.Equals(resolved.Value.Column.ColumnName, StringComparison.OrdinalIgnoreCase)))
                    result.Add(resolved.Value);
            }
            if (result.Count > 0) return result;
        }

        // Natural language explicit projection: "show only <col1> and <col2>", "list distinct <col>"
        var projMatch = Regex.Match(rawInput, @"\b(?:show|get|list|display|select|return|give\s+me)\s+(?:me\s+)?(?:only\s+)?(?:the\s+)?(?:distinct\s+|unique\s+)?([a-zA-Z_][a-zA-Z0-9_]*(?:\s*(?:,|and|&|\+)\s*[a-zA-Z_][a-zA-Z0-9_]*)*)", RegexOptions.IgnoreCase);
        if (projMatch.Success)
        {
            var candidates = Regex.Split(projMatch.Groups[1].Value, @"\s*(?:,|and|&|\+)\s*", RegexOptions.IgnoreCase);
            foreach (var cand in candidates)
            {
                string tok = cand.Trim();
                if (ProseStopWords.Contains(tok) || SqlKeywords.Contains(tok)) continue;
                // Don't mistake table name for a column
                if (scopedColumns.Any(sc => sc.Table.TableName.Equals(tok, StringComparison.OrdinalIgnoreCase) || Stem(sc.Table.TableName).Equals(Stem(tok), StringComparison.OrdinalIgnoreCase)))
                    continue;
                var resolved = ResolveScopedColumn(tok, scopedColumns);
                if (resolved != null && !usedFilterColumns.Contains(resolved.Value.Column.ColumnName))
                {
                    if (!result.Any(r => r.Column.ColumnName.Equals(resolved.Value.Column.ColumnName, StringComparison.OrdinalIgnoreCase)))
                        result.Add(resolved.Value);
                }
            }
        }

        return result;
    }

    private static (TableWithColumnsDto Table, ColumnSchemaDto Column)? FindNumericColumnInPrompt(
        string input,
        List<(TableWithColumnsDto Table, ColumnSchemaDto Column)> scopedColumns)
    {
        var numericCols = scopedColumns.Where(sc => IsNumericType(sc.Column.DataType) && !sc.Column.IsPrimaryKey).ToList();
        var tokens = Regex.Matches(input, @"[a-zA-Z_][a-zA-Z0-9_]*").Select(m => m.Value).ToList();

        foreach (var tok in tokens)
        {
            if (ProseStopWords.Contains(tok)) continue;
            var exact = numericCols.FirstOrDefault(sc =>
                sc.Column.ColumnName.Equals(tok, StringComparison.OrdinalIgnoreCase) ||
                sc.Column.ColumnName.Contains(tok, StringComparison.OrdinalIgnoreCase));
            if (exact.Column != null) return exact;
        }

        if (Regex.IsMatch(input, @"\b(?:revenue|sales|spend|total|amount|order)\b", RegexOptions.IgnoreCase))
        {
            var amt = numericCols.FirstOrDefault(sc => sc.Column.ColumnName.Contains("Amount", StringComparison.OrdinalIgnoreCase) || sc.Column.ColumnName.Contains("Price", StringComparison.OrdinalIgnoreCase));
            if (amt.Column != null) return amt;
        }

        return numericCols.FirstOrDefault();
    }

    private static (TableWithColumnsDto Table, ColumnSchemaDto Column)? FindOrderColumnInPrompt(
        string input,
        List<(TableWithColumnsDto Table, ColumnSchemaDto Column)> scopedColumns)
    {
        if (Regex.IsMatch(input, @"\b(?:expensive|cheapest|price|cost)\b", RegexOptions.IgnoreCase))
        {
            var p = scopedColumns.FirstOrDefault(sc => sc.Column.ColumnName.Contains("Price", StringComparison.OrdinalIgnoreCase) || sc.Column.ColumnName.Contains("Amount", StringComparison.OrdinalIgnoreCase));
            if (p.Column != null) return p;
        }
        if (Regex.IsMatch(input, @"\b(?:newest|oldest|latest|recent|date)\b", RegexOptions.IgnoreCase))
        {
            var d = scopedColumns.FirstOrDefault(sc => sc.Column.ColumnName.Contains("Date", StringComparison.OrdinalIgnoreCase) || sc.Column.ColumnName.Contains("Created", StringComparison.OrdinalIgnoreCase));
            if (d.Column != null) return d;
        }
        var numCol = FindNumericColumnInPrompt(input, scopedColumns);
        if (numCol != null && numCol.Value.Column != null) return numCol;
        return scopedColumns.FirstOrDefault();
    }

    private static TableWithColumnsDto? ResolveTableByName(string token, List<TableWithColumnsDto> tables)
    {
        if (string.IsNullOrWhiteSpace(token) || tables.Count == 0) return null;

        var exact = tables.FirstOrDefault(t =>
        {
            string raw = t.TableName.Contains('.') ? t.TableName.Split('.').Last() : t.TableName;
            return t.TableName.Equals(token, StringComparison.OrdinalIgnoreCase) || raw.Equals(token, StringComparison.OrdinalIgnoreCase);
        });
        if (exact != null) return exact;

        string tokStem = Stem(token);
        var stemMatch = tables.FirstOrDefault(t =>
        {
            string raw = t.TableName.Contains('.') ? t.TableName.Split('.').Last() : t.TableName;
            return Stem(raw).Equals(tokStem, StringComparison.OrdinalIgnoreCase);
        });
        if (stemMatch != null) return stemMatch;

        if (token.Length < 4) return null;
        TableWithColumnsDto? best = null;
        int bestDist = int.MaxValue;
        int maxDist = token.Length >= 7 ? 2 : 1;

        foreach (var t in tables)
        {
            string raw = t.TableName.Contains('.') ? t.TableName.Split('.').Last() : t.TableName;
            int d = Levenshtein(token.ToLowerInvariant(), raw.ToLowerInvariant());
            if (d <= maxDist && d < bestDist)
            {
                bestDist = d;
                best = t;
            }
        }
        return best;
    }

    private static (TableWithColumnsDto Table, ColumnSchemaDto Column)? ResolveScopedColumn(
        string token,
        List<(TableWithColumnsDto Table, ColumnSchemaDto Column)> scopedColumns)
    {
        if (string.IsNullOrWhiteSpace(token) || scopedColumns.Count == 0) return null;

        string clean = token.Trim().Trim('[', ']', '"', '`');
        var exact = scopedColumns.FirstOrDefault(sc => sc.Column.ColumnName.Equals(clean, StringComparison.OrdinalIgnoreCase));
        if (exact.Column != null) return exact;

        string norm = clean.Replace("_", "").ToLowerInvariant();
        var normalized = scopedColumns.FirstOrDefault(sc => sc.Column.ColumnName.Replace("_", "").Equals(norm, StringComparison.OrdinalIgnoreCase));
        if (normalized.Column != null) return normalized;

        // Suffix / stem match (e.g. "name" -> "FullName" or "CustomerName", "stock" -> "StockQuantity")
        if (norm.Length >= 4)
        {
            var containsMatch = scopedColumns.FirstOrDefault(sc =>
                sc.Column.ColumnName.Replace("_", "").ToLowerInvariant().EndsWith(norm) ||
                sc.Column.ColumnName.Replace("_", "").ToLowerInvariant().StartsWith(norm));
            if (containsMatch.Column != null) return containsMatch;
        }

        if (norm.Length < 3) return null;
        (TableWithColumnsDto Table, ColumnSchemaDto Column)? best = null;
        int bestDist = int.MaxValue;
        int maxAllowed = norm.Length >= 8 ? 3 : (norm.Length >= 5 ? 2 : 1);

        foreach (var sc in scopedColumns)
        {
            string cNorm = sc.Column.ColumnName.Replace("_", "").ToLowerInvariant();
            int dist = Levenshtein(norm, cNorm);
            if (dist <= maxAllowed && dist < bestDist)
            {
                bestDist = dist;
                best = sc;
            }
        }

        return best;
    }

    private static string RepairLeadingSqlKeywordTypos(string sql)
    {
        var m = Regex.Match(sql, @"^(\s*)([a-zA-Z]+)\b");
        if (m.Success && SqlKeywordTypos.TryGetValue(m.Groups[2].Value, out var corrected))
        {
            return m.Groups[1].Value + corrected + sql.Substring(m.Length);
        }
        return sql;
    }

    private static string RepairSqlKeywordTypos(string sql, List<string> fixesApplied)
    {
        var parts = Regex.Split(sql, @"('(?:''|[^'])*')");
        for (int i = 0; i < parts.Length; i += 2)
        {
            parts[i] = Regex.Replace(parts[i], @"\b([a-zA-Z]+)\b", m =>
            {
                string word = m.Groups[1].Value;
                if (SqlKeywordTypos.TryGetValue(word, out var fixedKw))
                {
                    string note = $"corrected SQL keyword '{word}' to '{fixedKw}'";
                    if (!fixesApplied.Contains(note)) fixesApplied.Add(note);
                    return fixedKw;
                }
                return word;
            });
        }
        return string.Concat(parts);
    }

    private string FixUnquotedStringComparisons(string sql, List<ColumnSchemaDto> cols, List<string> fixesApplied)
    {
        return Regex.Replace(
            sql,
            @"(\b[a-zA-Z_][a-zA-Z0-9_]*\b|\[[^\]]+\]|""[^""]+"")\s*(=|!=|<>)\s*([a-zA-Z_][a-zA-Z0-9_\-]*)\b",
            m =>
            {
                string lhs = m.Groups[1].Value;
                string op = m.Groups[2].Value;
                string rhs = m.Groups[3].Value;

                string cleanLhs = lhs.Trim('[', ']', '"', '`');
                if (SqlKeywords.Contains(cleanLhs) || SqlKeywords.Contains(rhs))
                    return m.Value;

                if (cols.Any(c => c.ColumnName.Equals(rhs, StringComparison.OrdinalIgnoreCase)))
                    return m.Value;

                fixesApplied.Add($"quoted string literal '{rhs}'");
                return $"{lhs} {op} '{rhs}'";
            });
    }

    private string RepairSchemaColumnTypos(string sql, HashSet<string> tableNames, List<ColumnSchemaDto> cols, List<string> fixesApplied)
    {
        var parts = Regex.Split(sql, @"('(?:''|[^'])*')");
        for (int i = 0; i < parts.Length; i += 2)
        {
            parts[i] = Regex.Replace(parts[i], @"\b([a-zA-Z_][a-zA-Z0-9_]*)\b", m =>
            {
                string word = m.Groups[1].Value;
                if (SqlKeywords.Contains(word)) return word;
                if (tableNames.Contains(word)) return word;
                if (cols.Any(c => c.ColumnName.Equals(word, StringComparison.OrdinalIgnoreCase)))
                    return word;

                var fuzzy = ResolveColumnFuzzyOnly(word, cols);
                if (fuzzy != null)
                {
                    string note = $"mapped column '{word}' to '{fuzzy.ColumnName}'";
                    if (!fixesApplied.Contains(note))
                        fixesApplied.Add(note);
                    return fuzzy.ColumnName;
                }

                return word;
            });
        }
        return string.Concat(parts);
    }

    private static bool IsNumericType(string dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType)) return false;
        string dt = dataType.ToLowerInvariant();
        return dt.Contains("int") || dt.Contains("real") || dt.Contains("float") || dt.Contains("double") ||
               dt.Contains("dec") || dt.Contains("num") || dt.Contains("money");
    }

    private static string Stem(string word)
    {
        string w = word.Trim().ToLowerInvariant();
        if (w.EndsWith("ies") && w.Length > 4) return w[..^3] + "y";
        if (w.EndsWith("es") && w.Length > 4 && (w.EndsWith("sses") || w.EndsWith("ches") || w.EndsWith("shes") || w.EndsWith("xes"))) return w[..^2];
        if (w.EndsWith("s") && w.Length > 3 && !w.EndsWith("ss") && !w.EndsWith("us")) return w[..^1];
        return w;
    }

    private static string FormatSqlLiteral(string rawVal, ColumnSchemaDto? col)
    {
        if (rawVal.StartsWith("'") && rawVal.EndsWith("'"))
            return rawVal;

        if (rawVal.StartsWith("\"") && rawVal.EndsWith("\""))
            return $"'{rawVal.Trim('"').Replace("'", "''")}'";

        if (rawVal.Equals("NULL", StringComparison.OrdinalIgnoreCase))
            return "NULL";

        bool isNumericLiteral = Regex.IsMatch(rawVal, @"^-?\d+(?:\.\d+)?$");
        bool isColText = col != null && (
            col.DataType.Contains("char", StringComparison.OrdinalIgnoreCase) ||
            col.DataType.Contains("text", StringComparison.OrdinalIgnoreCase) ||
            col.DataType.Contains("string", StringComparison.OrdinalIgnoreCase));

        if (isNumericLiteral && !isColText)
            return rawVal;

        return $"'{rawVal.Replace("'", "''")}'";
    }

    private static ColumnSchemaDto? ResolveColumnFuzzyOnly(string token, List<ColumnSchemaDto> cols)
    {
        if (cols == null || cols.Count == 0 || token.Length < 3)
            return null;

        string normToken = token.Replace("_", "").ToLowerInvariant();

        if (token.Contains('_'))
        {
            string suffix = token.Split('_').Last();
            var suffixMatch = cols.FirstOrDefault(c => c.ColumnName.Equals(suffix, StringComparison.OrdinalIgnoreCase));
            if (suffixMatch != null) return suffixMatch;
        }

        ColumnSchemaDto? best = null;
        int bestDist = int.MaxValue;
        int maxAllowed = normToken.Length >= 8 ? 3 : (normToken.Length >= 5 ? 2 : 1);

        foreach (var col in cols)
        {
            string normCol = col.ColumnName.Replace("_", "").ToLowerInvariant();
            int dist = Levenshtein(normToken, normCol);
            if (dist <= maxAllowed && dist < bestDist)
            {
                bestDist = dist;
                best = col;
            }
        }

        return best;
    }

    private static int Levenshtein(string a, string b)
    {
        int n = a.Length, m = b.Length;
        var dp = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) dp[i, 0] = i;
        for (int j = 0; j <= m; j++) dp[0, j] = j;

        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                dp[i, j] = Math.Min(
                    Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                    dp[i - 1, j - 1] + cost);
            }
        }
        return dp[n, m];
    }

    private static string BuildBasicSelectAll(string table, bool isSqlServer, bool isMySql, bool isOracle)
    {
        string qt = QuoteIdent(table, isSqlServer, isMySql);
        if (isSqlServer) return $"SELECT TOP 100 * FROM {qt};";
        if (isOracle) return $"SELECT * FROM {qt} FETCH FIRST 100 ROWS ONLY;";
        return $"SELECT * FROM {qt} LIMIT 100;";
    }

    private string CleanSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
            return string.Empty;

        return sql.Trim(';', ' ', '\r', '\n') + ";";
    }

    // =========================================================================
    // AI SCHEMA RELATION DISCOVERY & 1-CLICK FOREIGN KEY APPLICATION
    // =========================================================================

    public async Task<CopilotSuggestRelationsResponseDto> SuggestRelationsAsync(CopilotSuggestRelationsRequestDto request)
    {
        // Always refresh live schema for relation discovery (invalidate stale cache entry first)
        string cacheKey = $"{request.ConnectionId}:{request.DatabaseName ?? ""}";
        SchemaCache.TryRemove(cacheKey, out _);

        var catalog = await LoadSchemaCatalogAsync(
            request.ConnectionId,
            request.DatabaseName,
            request.DatabaseType,
            null,
            null,
            null,
            null);

        bool isSqlServer = IsSqlServerDialect(catalog.DatabaseTypeName);
        bool isMySql = IsMySqlDialect(catalog.DatabaseTypeName);
        bool isOracle = IsOracleDialect(catalog.DatabaseTypeName);

        var existingKeys = new HashSet<string>(
            catalog.Relations.Select(r => $"{CleanIdent(r.FKTable)}.{CleanIdent(r.FKColumn)}->{CleanIdent(r.PKTable)}.{CleanIdent(r.PKColumn)}"),
            StringComparer.OrdinalIgnoreCase);

        var suggestions = new List<SuggestedRelationDto>();
        var suggestedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Build lookup of primary key tables (single-PK tables first — they are canonical parent entities)
        var userTables = catalog.Tables
            .Where(t => !t.TableType.Equals("VIEW", StringComparison.OrdinalIgnoreCase))
            .Where(t => !t.TableName.StartsWith("__EFMigrations", StringComparison.OrdinalIgnoreCase) && !t.TableName.Equals("sysdiagrams", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var parentCandidates = userTables
            .Select(t =>
            {
                var pks = t.Columns.Where(c => c.IsPrimaryKey).ToList();
                ColumnSchemaDto? singlePk = pks.Count == 1 ? pks[0] : null;
                if (singlePk == null)
                {
                    // Fallback: single column literally named Id or <Singular>Id when PK metadata isn't set
                    string rawTbl = CleanIdent(t.TableName);
                    string s = Stem(rawTbl);
                    singlePk = t.Columns.FirstOrDefault(c =>
                        c.ColumnName.Equals($"{s}Id", StringComparison.OrdinalIgnoreCase) ||
                        c.ColumnName.Equals($"{s}_id", StringComparison.OrdinalIgnoreCase) ||
                        c.ColumnName.Equals("Id", StringComparison.OrdinalIgnoreCase));
                }
                return (Table: t, SinglePk: singlePk, PkCount: pks.Count);
            })
            .Where(x => x.SinglePk != null)
            .ToList();

        foreach (var child in userTables)
        {
            string childRaw = CleanIdent(child.TableName);
            var childPkCols = child.Columns.Where(c => c.IsPrimaryKey).Select(c => c.ColumnName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool isJunction = childPkCols.Count >= 2;

            foreach (var col in child.Columns)
            {
                string colNorm = col.ColumnName.Replace("_", "").ToLowerInvariant();
                if (colNorm == "id") continue; // Standalone Id is child's own PK, not a FK

                // Don't link a table's own single PK back to itself unless it's a self-ref column (like ManagerId/ParentId)
                bool isOwnSinglePk = childPkCols.Count == 1 && childPkCols.Contains(col.ColumnName);

                SuggestedRelationDto? bestMatch = null;
                int bestScore = 0;

                foreach (var parent in parentCandidates)
                {
                    string parentRaw = CleanIdent(parent.Table.TableName);
                    var pkCol = parent.SinglePk!;
                    string parentStem = Stem(parentRaw);
                    string pkNorm = pkCol.ColumnName.Replace("_", "").ToLowerInvariant();

                    bool sameTable = parent.Table.TableName.Equals(child.TableName, StringComparison.OrdinalIgnoreCase);
                    if (sameTable && isOwnSinglePk) continue;
                    if (sameTable && col.ColumnName.Equals(pkCol.ColumnName, StringComparison.OrdinalIgnoreCase)) continue;

                    // Verify data type compatibility
                    string childCanon = CrossDialectTypeMapper.ToCanonicalType(col.DataType, catalog.DatabaseTypeEnum ?? DatabaseType.PostgreSql);
                    string parentCanon = CrossDialectTypeMapper.ToCanonicalType(pkCol.DataType, catalog.DatabaseTypeEnum ?? DatabaseType.PostgreSql);
                    bool typesCompatible = AreJoinTypesCompatible(childCanon, parentCanon);
                    if (!typesCompatible) continue;

                    int confidence = 0;
                    string reason = string.Empty;

                    // Signal 1 (98%): Exact match with a specific (non-generic "Id") parent PK name (e.g. EmployeeID -> Employees.EmployeeID)
                    if (!sameTable && pkNorm != "id" && col.ColumnName.Equals(pkCol.ColumnName, StringComparison.OrdinalIgnoreCase))
                    {
                        confidence = 98;
                        reason = isJunction
                            ? $"Junction table key '{col.ColumnName}' matches primary key '{parentRaw}.{pkCol.ColumnName}' ({col.DataType})."
                            : $"Column '{col.ColumnName}' exactly matches primary key '{parentRaw}.{pkCol.ColumnName}' ({col.DataType}).";
                    }
                    // Signal 2 (94%): <SingularParent>Id / <SingularParent>_id -> Parent.Id (or Parent.<Singular>Id)
                    else if (!sameTable && (colNorm == $"{parentStem}id" || colNorm == $"{parentRaw.ToLowerInvariant()}id"))
                    {
                        confidence = 94;
                        reason = $"Foreign key naming pattern '{col.ColumnName}' maps to '{parentRaw}.{pkCol.ColumnName}' ({col.DataType}).";
                    }
                    // Signal 3 (86%): Prefixed role column ending with Parent PK or <SingularParent>Id (e.g. CreatedByEmployeeID, AssignedUserId)
                    else if (pkNorm != "id" && colNorm.EndsWith(pkNorm) && colNorm.Length > pkNorm.Length)
                    {
                        confidence = 86;
                        reason = $"Role-prefixed identifier '{col.ColumnName}' ends with '{parentRaw}.{pkCol.ColumnName}'.";
                    }
                    else if (parentStem.Length >= 4 && colNorm.EndsWith($"{parentStem}id") && colNorm.Length > parentStem.Length + 2)
                    {
                        confidence = 84;
                        reason = $"Prefixed foreign key '{col.ColumnName}' references '{parentRaw}.{pkCol.ColumnName}'.";
                    }
                    // Signal 4 (82%): Self-referencing hierarchy (ParentId / ManagerId)
                    else if (sameTable && (colNorm == "parentid" || colNorm == $"parent{parentStem}id" || (parentStem.Contains("employ") && colNorm == "managerid")))
                    {
                        confidence = 82;
                        reason = $"Self-referencing hierarchy column '{col.ColumnName}' -> '{parentRaw}.{pkCol.ColumnName}'.";
                    }

                    if (confidence > bestScore)
                    {
                        bestScore = confidence;
                        string cardinality = isOwnSinglePk ? "1:1" : "1:N";
                        string constraintName = $"FK_{SanitizeConstraintPart(childRaw)}_{SanitizeConstraintPart(parentRaw)}_{SanitizeConstraintPart(col.ColumnName)}";
                        string ddl = BuildForeignKeyDdl(child.TableName, col.ColumnName, parent.Table.TableName, pkCol.ColumnName, constraintName, isSqlServer, isMySql, isOracle);

                        bestMatch = new SuggestedRelationDto
                        {
                            FkTable = child.TableName,
                            FkColumn = col.ColumnName,
                            PkTable = parent.Table.TableName,
                            PkColumn = pkCol.ColumnName,
                            ConstraintName = constraintName,
                            Cardinality = cardinality,
                            Confidence = confidence,
                            Reason = reason,
                            DdlSql = ddl,
                            Selected = confidence >= 80
                        };
                    }
                }

                // Signal 5 (74%): Semantic text reference (e.g. Employees.Department -> Departments.Name, Products.Category -> Categories.Name)
                if (bestMatch == null && !isOwnSinglePk)
                {
                    foreach (var parent in userTables)
                    {
                        if (parent.TableName.Equals(child.TableName, StringComparison.OrdinalIgnoreCase)) continue;
                        string parentRaw = CleanIdent(parent.TableName);
                        string parentStem = Stem(parentRaw);
                        if (parentStem.Length < 4) continue;

                        if (Stem(col.ColumnName).Equals(parentStem, StringComparison.OrdinalIgnoreCase))
                        {
                            var nameCol = parent.Columns.FirstOrDefault(c => c.ColumnName.Equals("Name", StringComparison.OrdinalIgnoreCase));
                            if (nameCol != null)
                            {
                                string constraintName = $"FK_{SanitizeConstraintPart(childRaw)}_{SanitizeConstraintPart(parentRaw)}_{SanitizeConstraintPart(col.ColumnName)}";
                                bestMatch = new SuggestedRelationDto
                                {
                                    FkTable = child.TableName,
                                    FkColumn = col.ColumnName,
                                    PkTable = parent.TableName,
                                    PkColumn = nameCol.ColumnName,
                                    ConstraintName = constraintName,
                                    Cardinality = "1:N",
                                    Confidence = 74,
                                    Reason = $"Text column '{childRaw}.{col.ColumnName}' semantically matches '{parentRaw}.{nameCol.ColumnName}'.",
                                    DdlSql = BuildForeignKeyDdl(child.TableName, col.ColumnName, parent.TableName, nameCol.ColumnName, constraintName, isSqlServer, isMySql, isOracle),
                                    Selected = false
                                };
                                break;
                            }
                        }
                    }
                }

                if (bestMatch != null)
                {
                    string key = $"{CleanIdent(bestMatch.FkTable)}.{CleanIdent(bestMatch.FkColumn)}->{CleanIdent(bestMatch.PkTable)}.{CleanIdent(bestMatch.PkColumn)}";
                    if (!existingKeys.Contains(key) && !suggestedKeys.Contains(key))
                    {
                        suggestedKeys.Add(key);
                        suggestions.Add(bestMatch);
                    }
                }
            }
        }

        // Optional Gemini enrichment if an API key is configured
        string usedEngine = "SchemaAwareCopilot";
        string? apiKey = ResolveApiKey(request.ApiKey);
        if (!string.IsNullOrWhiteSpace(apiKey) && userTables.Count >= 2)
        {
            try
            {
                var aiExtra = await CallGeminiForRelationsAsync(catalog, existingKeys, suggestedKeys, apiKey, isSqlServer, isMySql, isOracle);
                if (aiExtra.Count > 0)
                {
                    suggestions.AddRange(aiExtra);
                    usedEngine = ResolveModelName();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GeminiCopilotService] Gemini relation enrichment skipped: {ex.Message}");
            }
        }

        suggestions = suggestions.OrderByDescending(s => s.Confidence).ThenBy(s => s.FkTable).ToList();

        return new CopilotSuggestRelationsResponseDto
        {
            Success = true,
            UsedEngine = usedEngine,
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = userTables.Count,
            ExistingRelationsCount = catalog.Relations.Count,
            Suggestions = suggestions,
            Summary = suggestions.Count > 0
                ? $"Discovered {suggestions.Count} suggested relationship(s) across {userTables.Count} tables in '{catalog.ActiveDatabase}'."
                : $"Scanned {userTables.Count} tables in '{catalog.ActiveDatabase}'. No new missing foreign key relationships were detected."
        };
    }

    public async Task<ApplyRelationsResultDto> ApplySuggestedRelationsAsync(ApplyRelationsRequestDto request)
    {
        var result = new ApplyRelationsResultDto { Success = true };
        if (request.Relations == null || request.Relations.Count == 0)
        {
            result.Message = "No relationships selected to apply.";
            return result;
        }

        var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.ConnectionId);
        if (conn.IsReadOnly)
            return new ApplyRelationsResultDto { Success = false, Message = $"Connection '{conn.Name}' is Read-Only." };

        string dbName = string.IsNullOrWhiteSpace(request.DatabaseName) ? conn.DatabaseName : request.DatabaseName;
        var provider = _providerFactory.GetProvider(conn.DatabaseType);

        bool isSqlServer = conn.DatabaseType == DatabaseType.SqlServer;
        bool isMySql = conn.DatabaseType == DatabaseType.MySql;
        bool isOracle = conn.DatabaseType == DatabaseType.Oracle;

        if (conn.DatabaseType == DatabaseType.Sqlite || conn.DatabaseType == DatabaseType.MongoDb)
        {
            result.AppliedCount = request.Relations.Count;
            result.Message = $"{conn.DatabaseType} does not support ALTER TABLE ADD CONSTRAINT FOREIGN KEY on existing tables; applied {request.Relations.Count} relationship(s) visually to the ER Diagram.";
            return result;
        }

        foreach (var rel in request.Relations)
        {
            string cName = string.IsNullOrWhiteSpace(rel.ConstraintName)
                ? $"FK_{SanitizeConstraintPart(CleanIdent(rel.FkTable))}_{SanitizeConstraintPart(CleanIdent(rel.PkTable))}_{SanitizeConstraintPart(rel.FkColumn)}"
                : rel.ConstraintName;

            string ddl = !string.IsNullOrWhiteSpace(rel.DdlSql)
                ? rel.DdlSql
                : BuildForeignKeyDdl(rel.FkTable, rel.FkColumn, rel.PkTable, rel.PkColumn, cName, isSqlServer, isMySql, isOracle);

            var execRes = await provider.ExecuteQueryAsync(conn, dbName, ddl, 10, 30, pass, cs);
            if (execRes.Success || execRes.ErrorMessage.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                result.AppliedCount++;
                result.Details.Add($"✓ {rel.FkTable}.{rel.FkColumn} → {rel.PkTable}.{rel.PkColumn}");
            }
            else
            {
                result.FailedCount++;
                result.Details.Add($"✗ {rel.FkTable}.{rel.FkColumn} → {rel.PkTable}.{rel.PkColumn}: {execRes.ErrorMessage}");
            }
        }

        // Invalidate schema cache so GetRelations immediately sees the new FKs
        SchemaCache.TryRemove($"{request.ConnectionId}:{dbName}", out _);

        result.Success = result.AppliedCount > 0 || result.FailedCount == 0;
        result.Message = result.FailedCount == 0
            ? $"Applied {result.AppliedCount} foreign key constraint(s) to '{dbName}'."
            : $"Applied {result.AppliedCount} constraint(s); {result.FailedCount} could not be added (e.g. non-unique referenced column or orphan data).";

        return result;
    }

    private async Task<List<SuggestedRelationDto>> CallGeminiForRelationsAsync(
        SchemaCatalog catalog,
        HashSet<string> existingKeys,
        HashSet<string> alreadySuggested,
        string apiKey,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are a database architect. Analyze the schema below and suggest ONLY high-confidence missing foreign key relationships.");
        AppendFullSchemaContext(sb, catalog);
        sb.AppendLine();
        sb.AppendLine("Return ONLY a JSON array inside ```json ... ``` with objects: {\"fkTable\":\"\",\"fkColumn\":\"\",\"pkTable\":\"\",\"pkColumn\":\"\",\"cardinality\":\"1:N\",\"confidence\":90,\"reason\":\"...\"}.");

        var httpClient = _httpClientFactory.CreateClient();
        httpClient.Timeout = TimeSpan.FromSeconds(20);
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{ResolveModelName()}:generateContent?key={apiKey}";
        var payload = new
        {
            contents = new[] { new { parts = new[] { new { text = sb.ToString() } } } },
            generationConfig = new { temperature = 0.1, maxOutputTokens = 1200 }
        };

        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var resp = await httpClient.PostAsync(url, content);
        if (!resp.IsSuccessStatusCode) return new List<SuggestedRelationDto>();

        var raw = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var text = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? "";
        var match = Regex.Match(text, @"```(?:json)?\s*([\s\S]*?)```", RegexOptions.IgnoreCase);
        string jsonPart = match.Success ? match.Groups[1].Value.Trim() : text.Trim();

        var parsed = JsonSerializer.Deserialize<List<SuggestedRelationDto>>(jsonPart, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        var valid = new List<SuggestedRelationDto>();

        foreach (var s in parsed)
        {
            var fkTbl = catalog.Tables.FirstOrDefault(t => t.TableName.Equals(s.FkTable, StringComparison.OrdinalIgnoreCase));
            var pkTbl = catalog.Tables.FirstOrDefault(t => t.TableName.Equals(s.PkTable, StringComparison.OrdinalIgnoreCase));
            if (fkTbl == null || pkTbl == null) continue;
            var fkCol = fkTbl.Columns.FirstOrDefault(c => c.ColumnName.Equals(s.FkColumn, StringComparison.OrdinalIgnoreCase));
            var pkCol = pkTbl.Columns.FirstOrDefault(c => c.ColumnName.Equals(s.PkColumn, StringComparison.OrdinalIgnoreCase));
            if (fkCol == null || pkCol == null) continue;

            string key = $"{CleanIdent(fkTbl.TableName)}.{CleanIdent(fkCol.ColumnName)}->{CleanIdent(pkTbl.TableName)}.{CleanIdent(pkCol.ColumnName)}";
            if (existingKeys.Contains(key) || alreadySuggested.Contains(key)) continue;

            alreadySuggested.Add(key);
            string cName = $"FK_{SanitizeConstraintPart(CleanIdent(fkTbl.TableName))}_{SanitizeConstraintPart(CleanIdent(pkTbl.TableName))}_{SanitizeConstraintPart(fkCol.ColumnName)}";
            valid.Add(new SuggestedRelationDto
            {
                FkTable = fkTbl.TableName,
                FkColumn = fkCol.ColumnName,
                PkTable = pkTbl.TableName,
                PkColumn = pkCol.ColumnName,
                ConstraintName = cName,
                Cardinality = string.IsNullOrWhiteSpace(s.Cardinality) ? "1:N" : s.Cardinality,
                Confidence = Math.Clamp(s.Confidence > 0 ? s.Confidence : 85, 50, 99),
                Reason = string.IsNullOrWhiteSpace(s.Reason) ? "Suggested by Gemini schema analysis." : s.Reason,
                DdlSql = BuildForeignKeyDdl(fkTbl.TableName, fkCol.ColumnName, pkTbl.TableName, pkCol.ColumnName, cName, isSqlServer, isMySql, isOracle),
                Selected = (s.Confidence >= 80)
            });
        }
        return valid;
    }

    private static bool AreJoinTypesCompatible(string c1, string c2)
    {
        if (c1.Equals(c2, StringComparison.OrdinalIgnoreCase)) return true;
        var intTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Int32", "Int64", "Decimal" };
        if (intTypes.Contains(c1) && intTypes.Contains(c2)) return true;
        var strTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "String", "Text", "Guid" };
        if (strTypes.Contains(c1) && strTypes.Contains(c2)) return true;
        return false;
    }

    private static string CleanIdent(string name)
    {
        string c = (name ?? string.Empty).Trim().Trim('[', ']', '"', '`');
        return c.Contains('.') ? c.Split('.').Last() : c;
    }

    private static string SanitizeConstraintPart(string s) => Regex.Replace(s ?? "", @"[^a-zA-Z0-9_]", "");

    private static string BuildForeignKeyDdl(
        string fkTable,
        string fkColumn,
        string pkTable,
        string pkColumn,
        string constraintName,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        string qFkT = QuoteIdent(fkTable, isSqlServer, isMySql);
        string qFkC = QuoteIdent(fkColumn, isSqlServer, isMySql);
        string qPkT = QuoteIdent(pkTable, isSqlServer, isMySql);
        string qPkC = QuoteIdent(pkColumn, isSqlServer, isMySql);
        string qCName = QuoteIdent(constraintName, isSqlServer, isMySql);

        string stmt = $"ALTER TABLE {qFkT} ADD CONSTRAINT {qCName} FOREIGN KEY ({qFkC}) REFERENCES {qPkT} ({qPkC})";
        return isOracle ? stmt : stmt + ";";
    }

    // =========================================================================
    // ROUTE 0: STORED PROCEDURE EXECUTION (EXEC/CALL) & T-SQL <-> PG BODY REPAIR
    // =========================================================================

    private async Task<CopilotFixResponseDto?> TryRepairStoredProcedureOrRoutineAsync(
        string rawInput,
        CopilotFixRequestDto request,
        SchemaCatalog catalog,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        bool isPostgres = !isSqlServer && !isMySql && !isOracle &&
            catalog.DatabaseTypeName.Contains("postgre", StringComparison.OrdinalIgnoreCase);

        // Case 1: Routine body / procedural block (BEGIN ... END or CREATE PROCEDURE/FUNCTION) across ANY SQL engine
        bool isRoutineBlock = Regex.IsMatch(rawInput, @"^\s*(?:--[^\n]*\n\s*)*(?:BEGIN\b|CREATE\s+(?:OR\s+(?:REPLACE|ALTER)\s+)?(?:PROC(?:EDURE)?|FUNCTION)\b)", RegexOptions.IgnoreCase);
        if (isRoutineBlock)
        {
            if (isPostgres)
            {
                string fixedDdl = await RepairRoutineBodyForPostgresAsync(rawInput, request.ConnectionId, catalog, null);
                return new CopilotFixResponseDto
                {
                    Success = true,
                    FixedQuery = fixedDdl,
                    Explanation = "Translated routine body to valid PostgreSQL PL/pgSQL: converted IIF() → CASE WHEN, CHARINDEX() → STRPOS(), NVARCHAR → TEXT, string '+' → '||', declared inferred parameters, wrapped bare SELECT in RETURNS SETOF JSONB (RETURN QUERY), and exact-case quoted live PostgreSQL tables/columns.",
                    UsedEngine = "SchemaAwareCopilot",
                    ActiveDatabase = catalog.ActiveDatabase,
                    TablesScanned = catalog.AllTableNames.Count > 0 ? catalog.AllTableNames.Count : catalog.Tables.Count,
                    InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
                };
            }
            if (isSqlServer || isMySql || isOracle)
            {
                string targetLabel = catalog.DatabaseTypeName;
                string repairedRoutine = rawInput.Trim();
                if (isSqlServer)
                {
                    repairedRoutine = Regex.Replace(repairedRoutine, @"^\s*CREATE\s+OR\s+REPLACE\s+(PROC(?:EDURE)?|FUNCTION)\b", "CREATE OR ALTER $1", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"`([^`]+)`", "[$1]");
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bNOW\s*\(\s*\)", "GETDATE()", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bNVL\s*\(", "ISNULL(", RegexOptions.IgnoreCase);
                }
                else if (isMySql)
                {
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\[([^\]]+)\]", "`$1`");
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bISNULL\s*\(", "IFNULL(", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bGETDATE\s*\(\s*\)", "NOW()", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bSET\s+NOCOUNT\s+(?:ON|OFF)\s*;?", "", RegexOptions.IgnoreCase);
                }
                else if (isOracle)
                {
                    repairedRoutine = Regex.Replace(repairedRoutine, @"^\s*CREATE\s+(?:OR\s+ALTER\s+)?(PROCEDURE|FUNCTION)\b", "CREATE OR REPLACE $1", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\[([^\]]+)\]", "\"$1\"");
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bISNULL\s*\(", "NVL(", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bGETDATE\s*\(\s*\)", "SYSDATE", RegexOptions.IgnoreCase);
                    repairedRoutine = Regex.Replace(repairedRoutine, @"\bSET\s+NOCOUNT\s+(?:ON|OFF)\s*;?", "", RegexOptions.IgnoreCase);
                }
                return new CopilotFixResponseDto
                {
                    Success = true,
                    FixedQuery = repairedRoutine,
                    Explanation = $"Normalized stored procedure / routine syntax for {targetLabel} (active database '{catalog.ActiveDatabase}').",
                    UsedEngine = "SchemaAwareCopilot",
                    ActiveDatabase = catalog.ActiveDatabase,
                    TablesScanned = catalog.AllTableNames.Count > 0 ? catalog.AllTableNames.Count : catalog.Tables.Count,
                    InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
                };
            }
        }

        // Case 2: EXEC / EXECUTE / CALL statement or error mentioning EXEC/CALL or a known SP name
        var execMatch = Regex.Match(
            rawInput,
            @"\b(?:EXEC(?:UTE)?|CALL)\s+(?:(?:""([^""]+)""|\[([^\]]+)\]|`([^`]+)`|([a-zA-Z0-9_]+))\s*\.\s*)?(?:""([^""]+)""|\[([^\]]+)\]|`([^`]+)`|([a-zA-Z0-9_]+))",
            RegexOptions.IgnoreCase);

        StoredProcedureDto? matchedSp = null;
        string? rawSchema = null;
        string? rawProcName = null;

        if (execMatch.Success)
        {
            rawSchema = FirstNonEmpty(execMatch.Groups[1].Value, execMatch.Groups[2].Value, execMatch.Groups[3].Value, execMatch.Groups[4].Value);
            rawProcName = FirstNonEmpty(execMatch.Groups[5].Value, execMatch.Groups[6].Value, execMatch.Groups[7].Value, execMatch.Groups[8].Value);
            if (!string.IsNullOrWhiteSpace(rawProcName))
            {
                matchedSp = catalog.StoredProcedures.FirstOrDefault(s =>
                    s.ProcedureName.Equals(rawProcName, StringComparison.OrdinalIgnoreCase));
            }
        }

        // Also check if user mentioned an existing SP name directly in prose
        if (matchedSp == null && catalog.StoredProcedures.Count > 0)
        {
            matchedSp = catalog.StoredProcedures.FirstOrDefault(s =>
                s.ProcedureName.Length >= 4 &&
                Regex.IsMatch(rawInput, $@"\b{Regex.Escape(s.ProcedureName)}\b", RegexOptions.IgnoreCase));
            if (matchedSp != null)
            {
                rawSchema = matchedSp.SchemaName;
                rawProcName = matchedSp.ProcedureName;
            }
        }

        if (!execMatch.Success && matchedSp == null)
            return null;

        string effectiveSchema = !string.IsNullOrWhiteSpace(matchedSp?.SchemaName)
            ? matchedSp!.SchemaName
            : (!string.IsNullOrWhiteSpace(rawSchema) ? rawSchema! : (isSqlServer ? "dbo" : "public"));
        string effectiveProc = matchedSp?.ProcedureName ?? rawProcName ?? "ProcedureName";

        // On PostgreSQL: check if the migrated SP body itself has broken T-SQL (IIF/CHARINDEX/NVARCHAR/bare SELECT inside PROCEDURE)
        if (isPostgres && matchedSp != null && !string.IsNullOrWhiteSpace(matchedSp.Definition))
        {
            string def = matchedSp.Definition;
            bool isProcWithBareSelect = matchedSp.RoutineType.Equals("PROCEDURE", StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(def, @"\bSELECT\b", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(def, @"\bRETURN\s+QUERY\b", RegexOptions.IgnoreCase);
            bool hasUntranslatedTSql = Regex.IsMatch(def, @"\b(?:iif|charindex|nvarchar)\b", RegexOptions.IgnoreCase);

            if (isProcWithBareSelect || hasUntranslatedTSql)
            {
                // Extract & repair the SP's main SELECT query so clicking "Run query" IMMEDIATELY returns real data rows!
                string? runnableSelect = await ExtractAndRepairRunnablePostgresSelectAsync(def, request.ConnectionId, catalog);
                if (!string.IsNullOrWhiteSpace(runnableSelect))
                {
                    return new CopilotFixResponseDto
                    {
                        Success = true,
                        FixedQuery = runnableSelect,
                        Explanation = $"PostgreSQL does not support SQL Server's 'EXEC' syntax (use CALL/SELECT * FROM). Furthermore, migrated procedure '{effectiveProc}' contains T-SQL constructs (IIF/CHARINDEX/NVARCHAR) and a bare SELECT inside a PROCEDURE (which PostgreSQL does not allow). Extracted and auto-translated its live report query into valid, case-quoted PostgreSQL SQL with sample parameters so you can run it immediately.",
                        UsedEngine = "SchemaAwareCopilot",
                        ActiveDatabase = catalog.ActiveDatabase,
                        TablesScanned = catalog.AllTableNames.Count > 0 ? catalog.AllTableNames.Count : catalog.Tables.Count,
                        InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
                    };
                }
            }
        }

        // Build clean dialect-native execution statement (CALL / SELECT * FROM / EXEC / BEGIN...END)
        string fixedCall = BuildDialectProcedureCall(effectiveSchema, effectiveProc, matchedSp, isSqlServer, isMySql, isOracle);
        string diag = isPostgres
            ? $"Replaced SQL Server 'EXEC' with PostgreSQL '{(matchedSp?.RoutineType == "FUNCTION" ? "SELECT * FROM" : "CALL")}' syntax for \"{effectiveSchema}\".\"{effectiveProc}\"."
            : isMySql
                ? $"Converted stored procedure invocation to MySQL 'CALL `{effectiveProc}`(...)' syntax."
                : isOracle
                    ? $"Converted stored procedure invocation to Oracle PL/SQL 'BEGIN \"{effectiveProc}\"(...); END;' block."
                    : $"Formatted MS SQL Server 'EXEC [{effectiveSchema}].[{effectiveProc}]' invocation.";

        return new CopilotFixResponseDto
        {
            Success = true,
            FixedQuery = fixedCall,
            Explanation = diag,
            UsedEngine = "SchemaAwareCopilot",
            ActiveDatabase = catalog.ActiveDatabase,
            TablesScanned = catalog.AllTableNames.Count > 0 ? catalog.AllTableNames.Count : catalog.Tables.Count,
            InspectedTables = catalog.Tables.Select(t => t.TableName).Take(20).ToList()
        };
    }

    private static string BuildDialectProcedureCall(
        string schema,
        string procName,
        StoredProcedureDto? sp,
        bool isSqlServer,
        bool isMySql,
        bool isOracle)
    {
        var args = new List<string>();
        if (sp?.Parameters != null && sp.Parameters.Count > 0)
        {
            foreach (var p in sp.Parameters)
            {
                string val = InferDefaultLiteralForParam(p.ParameterName, p.DataType, isSqlServer);
                args.Add(isSqlServer ? $"{p.ParameterName} = {val}" : $"{val} /* {p.ParameterName} */");
            }
        }

        bool isFunc = sp?.RoutineType?.Equals("FUNCTION", StringComparison.OrdinalIgnoreCase) == true;
        if (isSqlServer)
        {
            return isFunc
                ? $"SELECT * FROM [{schema}].[{procName}]({string.Join(", ", args)});"
                : args.Count > 0
                    ? $"EXEC [{schema}].[{procName}]\n    {string.Join(",\n    ", args)};"
                    : $"EXEC [{schema}].[{procName}];";
        }
        if (isMySql)
        {
            return isFunc
                ? $"SELECT `{procName}`({string.Join(", ", args)});"
                : $"CALL `{procName}`({string.Join(", ", args)});";
        }
        if (isOracle)
        {
            return isFunc
                ? $"SELECT \"{procName}\"({string.Join(", ", args)}) FROM DUAL;"
                : $"BEGIN\n    \"{procName}\"({string.Join(", ", args)});\nEND;";
        }

        // PostgreSQL
        return isFunc
            ? $"SELECT * FROM \"{schema}\".\"{procName}\"({string.Join(", ", args)});"
            : $"CALL \"{schema}\".\"{procName}\"({string.Join(", ", args)});";
    }

    private async Task<string?> ExtractAndRepairRunnablePostgresSelectAsync(
        string procDef,
        Guid? connectionId,
        SchemaCatalog catalog)
    {
        // Strip outer CREATE PROCEDURE ... AS $function$ ... $function$ wrapper if present
        string body = procDef;
        var dollarMatch = Regex.Match(body, @"\$[a-zA-Z0-9_]*\$([\s\S]*)\$[a-zA-Z0-9_]*\$");
        if (dollarMatch.Success)
            body = dollarMatch.Groups[1].Value;

        // Find the first standalone SELECT (not inside INSERT INTO)
        var selMatches = Regex.Matches(body, @"(?m)^\s*SELECT\b", RegexOptions.IgnoreCase);
        Match? startSel = null;
        foreach (Match m in selMatches)
        {
            string before = body[..m.Index].TrimEnd();
            if (!Regex.IsMatch(before, @"\b(?:INSERT\s+INTO[^\n;]*|UNION(?:\s+ALL)?|\()\s*$", RegexOptions.IgnoreCase))
            {
                startSel = m;
                break;
            }
        }
        if (startSel == null) return null;

        int endIdx = body.LastIndexOf("END", StringComparison.OrdinalIgnoreCase);
        if (endIdx <= startSel.Index) endIdx = body.Length;

        string selectSql = body[startSel.Index..endIdx].Trim().TrimEnd(';');

        // 1. Translate all T-SQL expressions (IIF, CHARINDEX, NVARCHAR, concat, GETDATE, ISNULL)
        selectSql = CrossDialectObjectMigrator.TranslateTSqlBodyToPostgres(selectSql);

        // 2. Substitute unbound p_* parameters with concrete runnable values (annotated with comments)
        var paramNames = Regex.Matches(selectSql, @"\bp_([a-zA-Z0-9_]+)\b")
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var headerComments = new StringBuilder();
        headerComments.AppendLine("-- Auto-repaired PostgreSQL query extracted from stored procedure (ready to run)");
        if (paramNames.Count > 0)
        {
            headerComments.AppendLine("-- Adjust parameter values below as needed:");
            foreach (var pName in paramNames)
            {
                string literal = InferDefaultLiteralForParam(pName, string.Empty, isSqlServer: false);
                headerComments.AppendLine($"--   {pName} = {literal}");
                selectSql = Regex.Replace(selectSql, $@"\b{Regex.Escape(pName)}\b", literal, RegexOptions.IgnoreCase);
            }
        }

        // 3. Exact-case quote real PostgreSQL tables & columns from the live database (all 567+ tables!)
        selectSql = await QuotePostgresTablesAndColumnsAsync(selectSql, connectionId, catalog);

        return headerComments.ToString() + selectSql + ";";
    }

    private async Task<string> RepairRoutineBodyForPostgresAsync(
        string rawBody,
        Guid? connectionId,
        SchemaCatalog catalog,
        string? procNameHint)
    {
        string name = procNameHint ?? "repaired_procedure";
        var nameMatch = Regex.Match(rawBody, @"CREATE\s+(?:OR\s+(?:REPLACE|ALTER)\s+)?(?:PROC(?:EDURE)?|FUNCTION)\s+(?:[^\s.(]+\.)?[""\[\`]?([a-zA-Z0-9_]+)[""\]\`]?", RegexOptions.IgnoreCase);
        if (nameMatch.Success) name = nameMatch.Groups[1].Value;

        string body = CrossDialectObjectMigrator.TranslateTSqlBodyToPostgres(rawBody);
        body = await QuotePostgresTablesAndColumnsAsync(body, connectionId, catalog);

        // Strip outer CREATE ... AS $$ ... $$ if already present so we rebuild a clean valid PostgreSQL FUNCTION
        var dollarMatch = Regex.Match(body, @"\$[a-zA-Z0-9_]*\$([\s\S]*)\$[a-zA-Z0-9_]*\$");
        if (dollarMatch.Success)
            body = dollarMatch.Groups[1].Value.Trim();

        // Infer all p_* parameters referenced in the body
        var pMatches = Regex.Matches(body, @"\bp_([a-zA-Z0-9_]+)\b")
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var paramDefs = pMatches.Select(p =>
        {
            string pgType = InferPostgresTypeForParam(p);
            string defVal = InferDefaultLiteralForParam(p, pgType, isSqlServer: false);
            return $"{p} {pgType} DEFAULT {defVal}";
        }).ToList();

        bool hasBareSelect = Regex.IsMatch(body, @"(?m)^\s*SELECT\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(body, @"\bRETURN\s+QUERY\b", RegexOptions.IgnoreCase);

        if (hasBareSelect)
        {
            var selMatches = Regex.Matches(body, @"(?m)^\s*SELECT\b", RegexOptions.IgnoreCase);
            Match? startSel = null;
            foreach (Match m in selMatches)
            {
                string before = body[..m.Index].TrimEnd();
                if (!Regex.IsMatch(before, @"\b(?:INSERT\s+INTO[^\n;]*|UNION(?:\s+ALL)?|\()\s*$", RegexOptions.IgnoreCase))
                {
                    startSel = m;
                    break;
                }
            }
            if (startSel != null)
            {
                int endIdx = body.LastIndexOf("END", StringComparison.OrdinalIgnoreCase);
                if (endIdx <= startSel.Index) endIdx = body.Length;
                string prefix = body[..startSel.Index];
                string selChunk = body[startSel.Index..endIdx].Trim().TrimEnd(';');
                string suffix = endIdx < body.Length ? "\n" + body[endIdx..] : "\nEND;";
                body = $"{prefix}RETURN QUERY\nSELECT to_jsonb(_sp_row) FROM (\n{selChunk}\n) AS _sp_row;{suffix}";
            }
        }

        if (!Regex.IsMatch(body, @"^\s*BEGIN\b", RegexOptions.IgnoreCase))
            body = $"BEGIN\n{body.TrimEnd(';')};\nEND;";
        if (!body.TrimEnd().EndsWith(";"))
            body = body.TrimEnd() + ";";

        string qName = $"\"{name}\"";
        if (hasBareSelect)
        {
            return $"DROP PROCEDURE IF EXISTS {qName};\nCREATE OR REPLACE FUNCTION {qName}(\n    {string.Join(",\n    ", paramDefs)}\n)\nRETURNS SETOF JSONB\nLANGUAGE plpgsql\nAS $$\n{body}\n$$;\n\n-- Run with:\n-- SELECT * FROM {qName}();";
        }

        return $"CREATE OR REPLACE PROCEDURE {qName}(\n    {string.Join(",\n    ", paramDefs)}\n)\nLANGUAGE plpgsql\nAS $$\n{body}\n$$;";
    }

    private async Task<string> QuotePostgresTablesAndColumnsAsync(string sql, Guid? connectionId, SchemaCatalog catalog)
    {
        var allNames = catalog.AllTableNames.Count > 0
            ? catalog.AllTableNames
            : catalog.Tables.Select(t => t.TableName).ToList();
        if (allNames.Count == 0) return sql;

        // 1. Find all real tables referenced in this SQL (case-insensitive across ALL 567+ tables!)
        var tableLookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in allNames)
        {
            string shortT = CleanIdent(t);
            if (!tableLookup.ContainsKey(shortT)) tableLookup[shortT] = shortT;
        }

        var referencedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in tableLookup)
        {
            if (Regex.IsMatch(sql, $@"(?<!"")\b{Regex.Escape(kv.Key)}\b(?!"")", RegexOptions.IgnoreCase))
            {
                referencedTables.Add(kv.Value);
            }
        }

        if (referencedTables.Count == 0) return sql;

        // 2. Hydrate exact column names PER TABLE from live DB
        var tableColumns = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var allRealCols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (connectionId.HasValue && connectionId.Value != Guid.Empty)
        {
            try
            {
                var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(connectionId.Value);
                var provider = _providerFactory.GetProvider(conn.DatabaseType);
                foreach (var tblName in referencedTables.Take(20))
                {
                    var cached = catalog.Tables.FirstOrDefault(t => CleanIdent(t.TableName).Equals(tblName, StringComparison.OrdinalIgnoreCase));
                    var cols = cached?.Columns;
                    if (cols == null || cols.Count == 0)
                    {
                        try { cols = await provider.GetColumnsAsync(conn, catalog.ActiveDatabase, tblName, pass, cs); }
                        catch { cols = new List<ColumnSchemaDto>(); }
                    }
                    var colMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (cols != null)
                    {
                        foreach (var c in cols)
                        {
                            string cn = c.ColumnName.Trim();
                            if (!string.IsNullOrEmpty(cn))
                            {
                                colMap[cn] = cn;
                                if (!allRealCols.ContainsKey(cn))
                                    allRealCols[cn] = cn;
                            }
                        }
                    }
                    tableColumns[tblName] = colMap;
                }
            }
            catch { }
        }

        // 3. Build alias -> realTable map (e.g., MAC -> GL_MAIN_ACCOUNT, GA -> GL_ACCOUNT, GVA -> GL_VOUCHER_ACCOUNT)
        var aliasToTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tbl in referencedTables)
        {
            aliasToTable[tbl] = tbl;
            var aliasMatches = Regex.Matches(
                sql,
                $@"(?:\b(?:FROM|JOIN)\s+|,\s*)[""]?{Regex.Escape(tbl)}[""]?\s+(?:AS\s+)?([a-zA-Z_][a-zA-Z0-9_]*)\b",
                RegexOptions.IgnoreCase);
            foreach (Match am in aliasMatches)
            {
                string alias = am.Groups[1].Value;
                if (!SqlKeywords.Contains(alias))
                    aliasToTable[alias] = tbl;
            }
        }

        // 4. Process SQL segments OUTSIDE single-quoted literals, double-quoted identifiers, and -- comments
        var tokens = Regex.Split(sql, @"('(?:''|[^'])*'|--[^\r\n]*|""[^""]*"")");
        for (int i = 0; i < tokens.Length; i++)
        {
            string seg = tokens[i];
            if (string.IsNullOrEmpty(seg) || seg.StartsWith("'") || seg.StartsWith("--") || seg.StartsWith("\""))
                continue;

            // 4a. Quote real table names with exact DB casing (after FROM, JOIN, INTO, UPDATE, or comma in FROM list)
            foreach (var tbl in referencedTables.OrderByDescending(x => x.Length))
            {
                if (tbl.Any(char.IsUpper))
                {
                    seg = Regex.Replace(
                        seg,
                        $@"(?<=\b(?:FROM|JOIN|INTO|UPDATE)\s+|,\s*)\b{Regex.Escape(tbl)}\b",
                        $"\"{tbl}\"",
                        RegexOptions.IgnoreCase);
                }
            }

            // 4b. Quote QUALIFIED alias.column references using exact per-table column casing (e.g., Mac.id -> Mac."Id", GA.id -> GA."ID")
            seg = Regex.Replace(
                seg,
                @"\b([a-zA-Z_][a-zA-Z0-9_]*)\.([a-zA-Z_][a-zA-Z0-9_]*)\b",
                m =>
                {
                    string alias = m.Groups[1].Value;
                    string rawCol = m.Groups[2].Value;
                    if (aliasToTable.TryGetValue(alias, out var realTbl)
                        && tableColumns.TryGetValue(realTbl, out var colMap)
                        && colMap.TryGetValue(rawCol, out var exactCol))
                    {
                        return exactCol.Any(char.IsUpper) ? $"{alias}.\"{exactCol}\"" : $"{alias}.{exactCol}";
                    }
                    // Derived-table alias (like prd.ACCOUNT_CODE) -> match exact column casing from referenced tables
                    if (allRealCols.TryGetValue(rawCol, out var globalExact) && globalExact.Any(char.IsUpper))
                    {
                        return $"{alias}.\"{globalExact}\"";
                    }
                    return m.Value;
                });

            // 4c. Quote UNQUALIFIED column references (e.g., local_debit_amount -> "LOCAL_DEBIT_AMOUNT", -1*id -> -1*"ID")
            // Skip tokens immediately preceded by "." (handled above) or by another identifier/quote/digit (column aliases like `1 balance_nature` or `MAC."X" X`)
            foreach (var col in allRealCols.Values.Where(c => c.Any(char.IsUpper)).OrderByDescending(x => x.Length))
            {
                if (SqlKeywords.Contains(col)) continue;
                seg = Regex.Replace(
                    seg,
                    $@"(?<=(?:^|[(,=+\-*/<>\r\n]|\b(?:SELECT|GROUP\s+BY|AND|OR|WHEN|THEN|ELSE|CASE|DISTINCT|ON|WHERE|HAVING)\s+)[ \t]*)\b{Regex.Escape(col)}\b(?!\s*\()",
                    $"\"{col}\"",
                    RegexOptions.IgnoreCase);
            }

            tokens[i] = seg;
        }

        return string.Concat(tokens);
    }

    private static string InferPostgresTypeForParam(string paramName)
    {
        string lower = (paramName ?? string.Empty).ToLowerInvariant();
        if (lower.Contains("date") || lower.Contains("time")) return "TIMESTAMP";
        if (lower.EndsWith("id") || lower.Contains("level") || lower.Contains("zero") || lower.Contains("count") || lower.Contains("page") || lower.Contains("year") || lower.Contains("month"))
            return "INTEGER";
        if (lower.Contains("amount") || lower.Contains("price") || lower.Contains("rate")) return "NUMERIC";
        if (lower.StartsWith("p_is") || lower.Contains("flag") || lower.Contains("active")) return "BOOLEAN";
        return "TEXT";
    }

    private static string InferDefaultLiteralForParam(string paramName, string dataType, bool isSqlServer)
    {
        string pLower = (paramName ?? string.Empty).ToLowerInvariant();
        string tLower = (dataType ?? string.Empty).ToLowerInvariant();

        if (tLower.Contains("date") || tLower.Contains("time") || pLower.Contains("date") || pLower.Contains("time"))
        {
            string dt = (pLower.Contains("from") || pLower.Contains("start")) ? "2018-01-01" : "2026-12-31";
            return isSqlServer ? $"'{dt}'" : $"TIMESTAMP '{dt}'";
        }
        if (tLower.Contains("bool") || tLower.Contains("bit"))
            return isSqlServer ? "1" : "TRUE";
        if (tLower.Contains("int") || tLower.Contains("num") || tLower.Contains("dec") || tLower.Contains("float") ||
            pLower.EndsWith("id") || pLower.Contains("level") || pLower.Contains("zero") || pLower.Contains("branch") || pLower.Contains("group") || pLower.Contains("office"))
        {
            return (pLower.Contains("zero") || pLower.Contains("report")) ? "0" : "1";
        }
        if (pLower.Contains("lang"))
            return isSqlServer ? "N'en'" : "'en'";
        return isSqlServer ? "N''" : "''";
    }

    private static string FirstNonEmpty(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    /// <summary>
    /// Dynamically hydrates column metadata for ANY table in the active database (even beyond the initial 60 tables)
    /// that matches words in the user's query, plain-text prompt, or error message.
    /// Ensures AI Auto-Fix works universally on any database of any size (10 to 10,000+ tables).
    /// </summary>
    private async Task HydrateMentionedTablesOnDemandAsync(string rawInput, CopilotFixRequestDto request, SchemaCatalog catalog)
    {
        if (!request.ConnectionId.HasValue || request.ConnectionId.Value == Guid.Empty) return;
        if (catalog.AllTableNames.Count <= catalog.Tables.Count) return;

        var alreadyLoaded = new HashSet<string>(catalog.Tables.Select(t => CleanIdent(t.TableName)), StringComparer.OrdinalIgnoreCase);

        string combined = $"{rawInput} {request.TableName} {request.ErrorMessage}";
        var queryTokens = Regex.Matches(combined, @"[a-zA-Z_][a-zA-Z0-9_]{1,}")
            .Select(m => m.Value)
            .Where(w => !SqlKeywords.Contains(w) && !ProseStopWords.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (queryTokens.Count == 0) return;

        // Score every unloaded table across the entire active database
        var candidates = new List<(string tableName, int score)>();
        foreach (var fullTbl in catalog.AllTableNames)
        {
            string shortTbl = CleanIdent(fullTbl);
            if (alreadyLoaded.Contains(shortTbl)) continue;

            int bestScore = 0;
            string tblLower = shortTbl.ToLowerInvariant();
            string tblSingular = SingularizeWord(tblLower);
            var tblParts = Regex.Split(shortTbl, @"(?=[A-Z])|_").Where(p => p.Length >= 3).Select(p => p.ToLowerInvariant()).ToList();

            foreach (var tok in queryTokens)
            {
                string tLower = tok.ToLowerInvariant();
                string tSingular = SingularizeWord(tLower);

                if (tblLower == tLower || tblSingular == tSingular)
                    bestScore = Math.Max(bestScore, 100);
                else if (tblLower.Contains(tLower) && tLower.Length >= 4)
                    bestScore = Math.Max(bestScore, 70);
                else if (tblParts.Any(p => p == tLower || SingularizeWord(p) == tSingular))
                    bestScore = Math.Max(bestScore, 60);
                else if (Math.Abs(tblLower.Length - tLower.Length) <= 2 && tLower.Length >= 4 && Levenshtein(tblLower, tLower) <= 2)
                    bestScore = Math.Max(bestScore, 80);
            }

            if (bestScore >= 60)
                candidates.Add((fullTbl, bestScore));
        }

        var toHydrate = candidates
            .OrderByDescending(c => c.score)
            .Take(15)
            .Select(c => c.tableName)
            .ToList();

        if (toHydrate.Count == 0) return;

        try
        {
            var (conn, pass, cs) = await _connectionAppService.ResolveConnectionCredentialsAsync(request.ConnectionId.Value);
            var provider = _providerFactory.GetProvider(conn.DatabaseType);

            using var sem = new SemaphoreSlim(6);
            var tasks = toHydrate.Select(async tblName =>
            {
                await sem.WaitAsync();
                try
                {
                    var cols = await provider.GetColumnsAsync(conn, catalog.ActiveDatabase, tblName, pass, cs);
                    return new TableWithColumnsDto
                    {
                        TableName = tblName,
                        SchemaName = conn.DatabaseType == DatabaseType.SqlServer ? "dbo" : "public",
                        TableType = "TABLE",
                        Columns = cols ?? new List<ColumnSchemaDto>()
                    };
                }
                catch
                {
                    return null;
                }
                finally
                {
                    sem.Release();
                }
            });

            var hydrated = await Task.WhenAll(tasks);
            foreach (var item in hydrated)
            {
                if (item != null && !alreadyLoaded.Contains(CleanIdent(item.TableName)))
                {
                    catalog.Tables.Add(item);
                    alreadyLoaded.Add(CleanIdent(item.TableName));
                }
            }
        }
        catch { }
    }

    private static string SingularizeWord(string w)
    {
        if (string.IsNullOrEmpty(w) || w.Length <= 3) return w;
        if (w.EndsWith("ies")) return w[..^3] + "y";
        if (w.EndsWith("ses") || w.EndsWith("xes") || w.EndsWith("zes")) return w[..^2];
        if (w.EndsWith("s") && !w.EndsWith("ss")) return w[..^1];
        return w;
    }
}
