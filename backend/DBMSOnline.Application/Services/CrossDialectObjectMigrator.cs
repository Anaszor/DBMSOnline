using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Application.Services;

/// <summary>
/// Extracts and cross-dialect translates full database objects (Views, Indexes, Stored Procedures, Functions, Triggers)
/// across all supported relational engines (MS SQL Server, PostgreSQL, MySQL, Oracle, SQLite).
/// </summary>
public static class CrossDialectObjectMigrator
{
    public static async Task<List<MigrationObjectPlanDto>> InspectAllObjectsAsync(
        IDbProvider srcProvider,
        SavedConnection srcConn,
        string srcDb,
        string srcPass,
        string srcCs,
        DatabaseType targetType)
    {
        var objects = new List<MigrationObjectPlanDto>();
        if (srcConn.DatabaseType == DatabaseType.MongoDb)
            return objects;

        // Run all 4 object introspections concurrently
        var viewsTask = ExtractViewsAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, targetType);
        var indexesTask = ExtractIndexesAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, targetType);
        var routinesTask = ExtractRoutinesAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, targetType);
        var triggersTask = ExtractTriggersAsync(srcProvider, srcConn, srcDb, srcPass, srcCs, targetType);

        await Task.WhenAll(viewsTask, indexesTask, routinesTask, triggersTask);

        objects.AddRange(indexesTask.Result);
        objects.AddRange(viewsTask.Result);
        objects.AddRange(routinesTask.Result);
        objects.AddRange(triggersTask.Result);
        return objects;
    }

    // =========================================================================
    // 1. VIEWS EXTRACTION & TRANSLATION
    // =========================================================================

    private static async Task<List<MigrationObjectPlanDto>> ExtractViewsAsync(
        IDbProvider provider, SavedConnection conn, string db, string pass, string cs, DatabaseType targetType)
    {
        var list = new List<MigrationObjectPlanDto>();
        string sql = conn.DatabaseType switch
        {
            DatabaseType.SqlServer => @"
                SELECT v.name AS ObjName, m.definition AS ObjDef
                FROM sys.views v
                INNER JOIN sys.sql_modules m ON v.object_id = m.object_id
                WHERE v.is_ms_shipped = 0
                ORDER BY v.name",
            DatabaseType.PostgreSql => @"
                SELECT viewname AS ObjName, definition AS ObjDef
                FROM pg_views
                WHERE schemaname = 'public'
                ORDER BY viewname",
            DatabaseType.MySql => $@"
                SELECT TABLE_NAME AS ObjName, VIEW_DEFINITION AS ObjDef
                FROM INFORMATION_SCHEMA.VIEWS
                WHERE TABLE_SCHEMA = '{db.Replace("'", "''")}'
                ORDER BY TABLE_NAME",
            DatabaseType.Oracle => @"
                SELECT VIEW_NAME AS ObjName, TEXT AS ObjDef
                FROM USER_VIEWS
                ORDER BY VIEW_NAME",
            DatabaseType.Sqlite => @"
                SELECT name AS ObjName, sql AS ObjDef
                FROM sqlite_master
                WHERE type = 'view' AND sql IS NOT NULL
                ORDER BY name",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(sql)) return list;

        try
        {
            var res = await provider.ExecuteQueryAsync(conn, db, sql, 1000, 30, pass, cs);
            if (!res.Success) return list;

            foreach (var row in res.Rows)
            {
                string name = GetStringCI(row, "ObjName").Trim();
                string rawDef = GetStringCI(row, "ObjDef").Trim();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(rawDef)) continue;

                string targetName = StripSchemaPrefix(name);
                var (translated, warning) = TranslateViewDdl(targetName, rawDef, conn.DatabaseType, targetType);

                list.Add(new MigrationObjectPlanDto
                {
                    ObjectType = "View",
                    Name = name,
                    TargetName = targetName,
                    Selected = true,
                    SourceDefinition = rawDef,
                    TranslatedTargetDdl = translated,
                    Warning = warning
                });
            }
        }
        catch { }

        return list;
    }

    public static (string ddl, string? warning) TranslateViewDdl(
        string targetName, string sourceDef, DatabaseType srcType, DatabaseType tgtType)
    {
        if (tgtType == DatabaseType.MongoDb)
            return ($"// MongoDB target does not support SQL views (source view: {targetName})", "Views are skipped for MongoDB targets.");

        string quotedName = CrossDialectTypeMapper.QuoteIdentifier(targetName, tgtType);

        // Extract just the SELECT body regardless of whether sourceDef starts with CREATE VIEW ... AS or pure SELECT
        string selectBody = ExtractViewSelectBody(sourceDef);

        if (srcType == tgtType)
        {
            return tgtType switch
            {
                DatabaseType.SqlServer => ($"CREATE OR ALTER VIEW {quotedName} AS\n{selectBody};", null),
                DatabaseType.PostgreSql => ($"CREATE OR REPLACE VIEW {quotedName} AS\n{selectBody};", null),
                DatabaseType.MySql => ($"CREATE OR REPLACE VIEW {quotedName} AS\n{selectBody};", null),
                DatabaseType.Oracle => ($"CREATE OR REPLACE VIEW {quotedName} AS\n{selectBody}", null),
                DatabaseType.Sqlite => ($"DROP VIEW IF EXISTS {quotedName};\nCREATE VIEW {quotedName} AS\n{selectBody};", null),
                _ => ($"CREATE VIEW {quotedName} AS\n{selectBody};", null)
            };
        }

        string translatedSelect = TranslateSelectExpression(selectBody, srcType, tgtType);
        string warning = $"Auto-translated View SQL ({CrossDialectTypeMapper.FormatEngineName(srcType)} → {CrossDialectTypeMapper.FormatEngineName(tgtType)}). Complex vendor expressions may need review.";

        string ddl = tgtType switch
        {
            DatabaseType.SqlServer => $"CREATE OR ALTER VIEW {quotedName} AS\n{translatedSelect};",
            DatabaseType.PostgreSql => $"CREATE OR REPLACE VIEW {quotedName} AS\n{translatedSelect};",
            DatabaseType.MySql => $"CREATE OR REPLACE VIEW {quotedName} AS\n{translatedSelect};",
            DatabaseType.Oracle => $"CREATE OR REPLACE VIEW {quotedName} AS\n{translatedSelect}",
            DatabaseType.Sqlite => $"DROP VIEW IF EXISTS {quotedName};\nCREATE VIEW {quotedName} AS\n{translatedSelect};",
            _ => $"CREATE VIEW {quotedName} AS\n{translatedSelect};"
        };

        return (ddl, warning);
    }

    // =========================================================================
    // 2. INDEXES EXTRACTION & TRANSLATION
    // =========================================================================

    private static async Task<List<MigrationObjectPlanDto>> ExtractIndexesAsync(
        IDbProvider provider, SavedConnection conn, string db, string pass, string cs, DatabaseType targetType)
    {
        var list = new List<MigrationObjectPlanDto>();
        if (targetType == DatabaseType.MongoDb) return list;

        try
        {
            if (conn.DatabaseType == DatabaseType.SqlServer)
            {
                string sql = @"
                    SELECT
                        t.name AS TableName,
                        i.name AS IndexName,
                        i.is_unique AS IsUnique,
                        c.name AS ColumnName,
                        ic.key_ordinal AS KeyOrdinal
                    FROM sys.indexes i
                    INNER JOIN sys.tables t ON i.object_id = t.object_id
                    INNER JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                    INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                    WHERE i.is_primary_key = 0 AND i.is_unique_constraint = 0 AND i.name IS NOT NULL AND ic.is_included_column = 0 AND t.is_ms_shipped = 0
                    ORDER BY t.name, i.name, ic.key_ordinal";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 5000, 30, pass, cs);
                if (res.Success)
                {
                    var grouped = res.Rows.GroupBy(r => (Table: GetStringCI(r, "TableName"), Idx: GetStringCI(r, "IndexName")));
                    foreach (var g in grouped)
                    {
                        var cols = g.Select(r => GetStringCI(r, "ColumnName").Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
                        bool isUnique = IsTruthy(g.First(), "IsUnique");
                        if (cols.Count == 0 || string.IsNullOrWhiteSpace(g.Key.Idx)) continue;
                        string ddl = GenerateCreateIndexDdl(g.Key.Idx, g.Key.Table, cols, isUnique, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = "Index",
                            Name = g.Key.Idx,
                            TargetName = g.Key.Idx,
                            ParentTable = g.Key.Table,
                            Selected = true,
                            SourceDefinition = $"{(isUnique ? "UNIQUE " : "")}INDEX {g.Key.Idx} ON {g.Key.Table} ({string.Join(", ", cols)})",
                            TranslatedTargetDdl = ddl
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.PostgreSql)
            {
                string sql = @"
                    SELECT tablename AS TableName, indexname AS IndexName, indexdef AS IndexDef
                    FROM pg_indexes
                    WHERE schemaname = 'public' AND indexname NOT LIKE '%_pkey'
                    ORDER BY tablename, indexname";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 5000, 30, pass, cs);
                if (res.Success)
                {
                    foreach (var r in res.Rows)
                    {
                        string tbl = GetStringCI(r, "TableName");
                        string idx = GetStringCI(r, "IndexName");
                        string def = GetStringCI(r, "IndexDef");
                        var (cols, isUnique) = ParseColumnsFromIndexSql(def);
                        if (cols.Count == 0) continue;
                        string ddl = GenerateCreateIndexDdl(idx, tbl, cols, isUnique, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = "Index",
                            Name = idx,
                            TargetName = idx,
                            ParentTable = tbl,
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = ddl
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.MySql)
            {
                string sql = $@"
                    SELECT TABLE_NAME AS TableName, INDEX_NAME AS IndexName, NON_UNIQUE AS NonUnique, COLUMN_NAME AS ColumnName, SEQ_IN_INDEX AS Seq
                    FROM INFORMATION_SCHEMA.STATISTICS
                    WHERE TABLE_SCHEMA = '{db.Replace("'", "''")}' AND INDEX_NAME != 'PRIMARY'
                    ORDER BY TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 5000, 30, pass, cs);
                if (res.Success)
                {
                    var grouped = res.Rows.GroupBy(r => (Table: GetStringCI(r, "TableName"), Idx: GetStringCI(r, "IndexName")));
                    foreach (var g in grouped)
                    {
                        var cols = g.Select(r => GetStringCI(r, "ColumnName").Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
                        bool isUnique = !IsTruthy(g.First(), "NonUnique");
                        if (cols.Count == 0) continue;
                        string ddl = GenerateCreateIndexDdl(g.Key.Idx, g.Key.Table, cols, isUnique, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = "Index",
                            Name = g.Key.Idx,
                            TargetName = g.Key.Idx,
                            ParentTable = g.Key.Table,
                            Selected = true,
                            SourceDefinition = $"{(isUnique ? "UNIQUE " : "")}INDEX {g.Key.Idx} ON {g.Key.Table} ({string.Join(", ", cols)})",
                            TranslatedTargetDdl = ddl
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.Oracle)
            {
                string sql = @"
                    SELECT i.TABLE_NAME AS TableName, i.INDEX_NAME AS IndexName, i.UNIQUENESS AS Uniqueness, c.COLUMN_NAME AS ColumnName
                    FROM USER_INDEXES i
                    INNER JOIN USER_IND_COLUMNS c ON i.INDEX_NAME = c.INDEX_NAME
                    WHERE i.GENERATED = 'N'
                    ORDER BY i.TABLE_NAME, i.INDEX_NAME, c.COLUMN_POSITION";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 5000, 30, pass, cs);
                if (res.Success)
                {
                    var grouped = res.Rows.GroupBy(r => (Table: GetStringCI(r, "TableName"), Idx: GetStringCI(r, "IndexName")));
                    foreach (var g in grouped)
                    {
                        var cols = g.Select(r => GetStringCI(r, "ColumnName").Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
                        bool isUnique = GetStringCI(g.First(), "Uniqueness").Equals("UNIQUE", StringComparison.OrdinalIgnoreCase);
                        if (cols.Count == 0) continue;
                        string ddl = GenerateCreateIndexDdl(g.Key.Idx, g.Key.Table, cols, isUnique, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = "Index",
                            Name = g.Key.Idx,
                            TargetName = g.Key.Idx,
                            ParentTable = g.Key.Table,
                            Selected = true,
                            SourceDefinition = $"{(isUnique ? "UNIQUE " : "")}INDEX {g.Key.Idx} ON {g.Key.Table} ({string.Join(", ", cols)})",
                            TranslatedTargetDdl = ddl
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.Sqlite)
            {
                string sql = @"
                    SELECT tbl_name AS TableName, name AS IndexName, sql AS IndexDef
                    FROM sqlite_master
                    WHERE type = 'index' AND sql IS NOT NULL
                    ORDER BY tbl_name, name";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 5000, 30, pass, cs);
                if (res.Success)
                {
                    foreach (var r in res.Rows)
                    {
                        string tbl = GetStringCI(r, "TableName");
                        string idx = GetStringCI(r, "IndexName");
                        string def = GetStringCI(r, "IndexDef");
                        var (cols, isUnique) = ParseColumnsFromIndexSql(def);
                        if (cols.Count == 0) continue;
                        string ddl = GenerateCreateIndexDdl(idx, tbl, cols, isUnique, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = "Index",
                            Name = idx,
                            TargetName = idx,
                            ParentTable = tbl,
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = ddl
                        });
                    }
                }
            }
        }
        catch { }

        return list;
    }

    public static string GenerateCreateIndexDdl(
        string indexName, string tableName, List<string> columns, bool isUnique, DatabaseType targetType)
    {
        string uniqueKw = isUnique ? "UNIQUE " : "";
        string safeIdx = StripSchemaPrefix(indexName);
        string safeTbl = StripSchemaPrefix(tableName);
        string qIdx = CrossDialectTypeMapper.QuoteIdentifier(safeIdx, targetType);
        string qTbl = CrossDialectTypeMapper.QuoteIdentifier(safeTbl, targetType);
        string qCols = string.Join(", ", columns.Select(c => CrossDialectTypeMapper.QuoteIdentifier(c.Trim(), targetType)));

        return targetType switch
        {
            DatabaseType.PostgreSql => $"CREATE {uniqueKw}INDEX IF NOT EXISTS {qIdx} ON {qTbl} ({qCols});",
            DatabaseType.Sqlite => $"CREATE {uniqueKw}INDEX IF NOT EXISTS {qIdx} ON {qTbl} ({qCols});",
            DatabaseType.MySql => $"CREATE {uniqueKw}INDEX {qIdx} ON {qTbl} ({qCols});",
            DatabaseType.SqlServer => $"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{safeIdx.Replace("'", "''")}') CREATE {uniqueKw}INDEX {qIdx} ON {qTbl} ({qCols});",
            DatabaseType.Oracle => $"CREATE {uniqueKw}INDEX {qIdx} ON {qTbl} ({qCols})",
            _ => $"CREATE {uniqueKw}INDEX {qIdx} ON {qTbl} ({qCols});"
        };
    }

    // =========================================================================
    // 3. STORED PROCEDURES & FUNCTIONS EXTRACTION & TRANSLATION
    // =========================================================================

    private static async Task<List<MigrationObjectPlanDto>> ExtractRoutinesAsync(
        IDbProvider provider, SavedConnection conn, string db, string pass, string cs, DatabaseType targetType)
    {
        var list = new List<MigrationObjectPlanDto>();
        if (conn.DatabaseType == DatabaseType.Sqlite || conn.DatabaseType == DatabaseType.MongoDb)
            return list;

        try
        {
            if (conn.DatabaseType == DatabaseType.SqlServer)
            {
                string sql = @"
                    SELECT o.name AS ObjName, o.type AS ObjType, m.definition AS ObjDef
                    FROM sys.objects o
                    INNER JOIN sys.sql_modules m ON o.object_id = m.object_id
                    WHERE o.type IN ('P', 'FN', 'IF', 'TF') AND o.is_ms_shipped = 0
                    ORDER BY o.type, o.name";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 1000, 30, pass, cs);
                if (res.Success)
                {
                    foreach (var row in res.Rows)
                    {
                        string name = GetStringCI(row, "ObjName").Trim();
                        string rawType = GetStringCI(row, "ObjType").Trim().ToUpperInvariant();
                        string def = GetStringCI(row, "ObjDef").Trim();
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(def)) continue;

                        string objType = rawType == "P" ? "StoredProcedure" : "Function";
                        var (translated, warn) = TranslateRoutineDdl(objType, name, def, conn.DatabaseType, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = objType,
                            Name = name,
                            TargetName = StripSchemaPrefix(name),
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = translated,
                            Warning = warn
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.PostgreSql)
            {
                string sql = @"
                    SELECT p.proname AS ObjName, p.prokind::text AS ObjKind, pg_get_functiondef(p.oid) AS ObjDef
                    FROM pg_proc p
                    INNER JOIN pg_namespace n ON p.pronamespace = n.oid
                    WHERE n.nspname = 'public' AND p.prokind IN ('p', 'f')
                    ORDER BY p.prokind, p.proname";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 1000, 30, pass, cs);
                if (res.Success)
                {
                    foreach (var row in res.Rows)
                    {
                        string name = GetStringCI(row, "ObjName").Trim();
                        string kind = GetStringCI(row, "ObjKind").Trim().ToLowerInvariant();
                        string def = GetStringCI(row, "ObjDef").Trim();
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(def)) continue;

                        string objType = kind == "p" ? "StoredProcedure" : "Function";
                        var (translated, warn) = TranslateRoutineDdl(objType, name, def, conn.DatabaseType, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = objType,
                            Name = name,
                            TargetName = StripSchemaPrefix(name),
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = translated,
                            Warning = warn
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.MySql)
            {
                string sql = $@"
                    SELECT ROUTINE_NAME AS ObjName, ROUTINE_TYPE AS ObjType, ROUTINE_DEFINITION AS ObjDef
                    FROM INFORMATION_SCHEMA.ROUTINES
                    WHERE ROUTINE_SCHEMA = '{db.Replace("'", "''")}'
                    ORDER BY ROUTINE_TYPE, ROUTINE_NAME";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 1000, 30, pass, cs);
                if (res.Success)
                {
                    foreach (var row in res.Rows)
                    {
                        string name = GetStringCI(row, "ObjName").Trim();
                        string rawType = GetStringCI(row, "ObjType").Trim().ToUpperInvariant();
                        string def = GetStringCI(row, "ObjDef").Trim();
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(def)) continue;

                        string objType = rawType == "PROCEDURE" ? "StoredProcedure" : "Function";
                        var (translated, warn) = TranslateRoutineDdl(objType, name, def, conn.DatabaseType, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = objType,
                            Name = name,
                            TargetName = StripSchemaPrefix(name),
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = translated,
                            Warning = warn
                        });
                    }
                }
            }
            else if (conn.DatabaseType == DatabaseType.Oracle)
            {
                string sql = @"
                    SELECT NAME AS ObjName, TYPE AS ObjType, TEXT AS LineText, LINE
                    FROM USER_SOURCE
                    WHERE TYPE IN ('PROCEDURE', 'FUNCTION')
                    ORDER BY NAME, TYPE, LINE";
                var res = await provider.ExecuteQueryAsync(conn, db, sql, 10000, 30, pass, cs);
                if (res.Success)
                {
                    var grouped = res.Rows.GroupBy(r => (Name: GetStringCI(r, "ObjName").Trim(), Type: GetStringCI(r, "ObjType").Trim().ToUpperInvariant()));
                    foreach (var g in grouped)
                    {
                        string def = "CREATE OR REPLACE " + string.Concat(g.Select(r => GetStringCI(r, "LineText")));
                        string objType = g.Key.Type == "PROCEDURE" ? "StoredProcedure" : "Function";
                        var (translated, warn) = TranslateRoutineDdl(objType, g.Key.Name, def, conn.DatabaseType, targetType);
                        list.Add(new MigrationObjectPlanDto
                        {
                            ObjectType = objType,
                            Name = g.Key.Name,
                            TargetName = StripSchemaPrefix(g.Key.Name),
                            Selected = true,
                            SourceDefinition = def,
                            TranslatedTargetDdl = translated,
                            Warning = warn
                        });
                    }
                }
            }
        }
        catch { }

        return list;
    }

    public static (string ddl, string? warning) TranslateRoutineDdl(
        string objType, string name, string sourceDef, DatabaseType srcType, DatabaseType tgtType)
    {
        if (tgtType == DatabaseType.Sqlite || tgtType == DatabaseType.MongoDb)
        {
            return (
                $"-- {CrossDialectTypeMapper.FormatEngineName(tgtType)} does not natively support {objType}s.\n-- Original {CrossDialectTypeMapper.FormatEngineName(srcType)} {objType} '{name}' preserved in DDL export:\n/*\n{sourceDef}\n*/",
                $"{CrossDialectTypeMapper.FormatEngineName(tgtType)} does not support {objType}s; preserved in exported DDL script."
            );
        }

        // Same engine -> convert CREATE to CREATE OR ALTER / CREATE OR REPLACE for idempotent execution
        if (srcType == tgtType)
        {
            string normalized = sourceDef.Trim();
            if (tgtType == DatabaseType.SqlServer)
            {
                normalized = Regex.Replace(normalized, @"^\s*CREATE\s+(PROC(?:EDURE)?|FUNCTION)\b", "CREATE OR ALTER $1", RegexOptions.IgnoreCase);
            }
            else if (tgtType == DatabaseType.PostgreSql || tgtType == DatabaseType.Oracle)
            {
                normalized = Regex.Replace(normalized, @"^\s*CREATE\s+(?!OR\s+REPLACE\b)(PROCEDURE|FUNCTION)\b", "CREATE OR REPLACE $1", RegexOptions.IgnoreCase);
            }
            return (normalized, null);
        }

        // Cross-engine procedural translation (best-effort syntactic conversion + original preserved if target compiler rejects vendor-specific syntax)
        string cleanName = StripSchemaPrefix(name);
        string qName = CrossDialectTypeMapper.QuoteIdentifier(cleanName, tgtType);
        string translatedBody = TranslateProceduralBody(sourceDef, srcType, tgtType);
        string warn = $"Cross-engine {objType} ({CrossDialectTypeMapper.FormatEngineName(srcType)} → {CrossDialectTypeMapper.FormatEngineName(tgtType)}): auto-translated syntax; complex procedural constructs may need manual review.";

        if (tgtType == DatabaseType.PostgreSql && srcType == DatabaseType.SqlServer)
        {
            string kw = objType == "Function" ? "FUNCTION" : "PROCEDURE";
            // Extract basic parameter list if present and wrap in PL/pgSQL shell
            string pgSql = BuildPostgresRoutineFromTSql(cleanName, kw, sourceDef);
            return (pgSql, warn);
        }

        string header = tgtType switch
        {
            DatabaseType.SqlServer => $"-- Auto-translated {objType} {qName} from {CrossDialectTypeMapper.FormatEngineName(srcType)}\n{translatedBody}",
            DatabaseType.MySql => $"-- Auto-translated {objType} {qName} from {CrossDialectTypeMapper.FormatEngineName(srcType)}\n{translatedBody}",
            DatabaseType.Oracle => $"-- Auto-translated {objType} {qName} from {CrossDialectTypeMapper.FormatEngineName(srcType)}\n{translatedBody}",
            _ => translatedBody
        };
        return (header, warn);
    }

    // =========================================================================
    // 4. TRIGGERS EXTRACTION & TRANSLATION
    // =========================================================================

    private static async Task<List<MigrationObjectPlanDto>> ExtractTriggersAsync(
        IDbProvider provider, SavedConnection conn, string db, string pass, string cs, DatabaseType targetType)
    {
        var list = new List<MigrationObjectPlanDto>();
        if (conn.DatabaseType == DatabaseType.MongoDb)
            return list;

        string sql = conn.DatabaseType switch
        {
            DatabaseType.SqlServer => @"
                SELECT tr.name AS ObjName, OBJECT_NAME(tr.parent_id) AS ParentTable, m.definition AS ObjDef
                FROM sys.triggers tr
                INNER JOIN sys.sql_modules m ON tr.object_id = m.object_id
                WHERE tr.is_ms_shipped = 0 AND tr.parent_id > 0
                ORDER BY tr.name",
            DatabaseType.PostgreSql => @"
                SELECT t.tgname AS ObjName, c.relname AS ParentTable, pg_get_triggerdef(t.oid) AS ObjDef
                FROM pg_trigger t
                INNER JOIN pg_class c ON t.tgrelid = c.oid
                INNER JOIN pg_namespace n ON c.relnamespace = n.oid
                WHERE NOT t.tgisinternal AND n.nspname = 'public'
                ORDER BY t.tgname",
            DatabaseType.MySql => $@"
                SELECT TRIGGER_NAME AS ObjName, EVENT_OBJECT_TABLE AS ParentTable,
                       CONCAT('CREATE TRIGGER `', TRIGGER_NAME, '` ', ACTION_TIMING, ' ', EVENT_MANIPULATION, ' ON `', EVENT_OBJECT_TABLE, '` FOR EACH ROW ', ACTION_STATEMENT) AS ObjDef
                FROM INFORMATION_SCHEMA.TRIGGERS
                WHERE TRIGGER_SCHEMA = '{db.Replace("'", "''")}'
                ORDER BY TRIGGER_NAME",
            DatabaseType.Oracle => @"
                SELECT TRIGGER_NAME AS ObjName, TABLE_NAME AS ParentTable,
                       'CREATE OR REPLACE TRIGGER ' || DESCRIPTION || CHR(10) || TRIGGER_BODY AS ObjDef
                FROM USER_TRIGGERS
                ORDER BY TRIGGER_NAME",
            DatabaseType.Sqlite => @"
                SELECT name AS ObjName, tbl_name AS ParentTable, sql AS ObjDef
                FROM sqlite_master
                WHERE type = 'trigger' AND sql IS NOT NULL
                ORDER BY name",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(sql)) return list;

        try
        {
            var res = await provider.ExecuteQueryAsync(conn, db, sql, 1000, 30, pass, cs);
            if (!res.Success) return list;

            foreach (var row in res.Rows)
            {
                string name = GetStringCI(row, "ObjName").Trim();
                string parent = GetStringCI(row, "ParentTable").Trim();
                string def = GetStringCI(row, "ObjDef").Trim();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(def)) continue;

                string targetName = StripSchemaPrefix(name);
                string translated;
                string? warn = null;

                if (targetType == DatabaseType.MongoDb)
                {
                    translated = $"// MongoDB does not support SQL triggers (source trigger: {name} on {parent})";
                    warn = "Triggers are not supported on MongoDB targets.";
                }
                else if (conn.DatabaseType == targetType)
                {
                    translated = def;
                    if (targetType == DatabaseType.SqlServer)
                        translated = Regex.Replace(translated, @"^\s*CREATE\s+TRIGGER\b", "CREATE OR ALTER TRIGGER", RegexOptions.IgnoreCase);
                }
                else
                {
                    translated = TranslateProceduralBody(def, conn.DatabaseType, targetType);
                    warn = $"Cross-engine Trigger ({CrossDialectTypeMapper.FormatEngineName(conn.DatabaseType)} → {CrossDialectTypeMapper.FormatEngineName(targetType)}): trigger body syntax differs across DB engines; auto-translated best-effort.";
                }

                list.Add(new MigrationObjectPlanDto
                {
                    ObjectType = "Trigger",
                    Name = name,
                    TargetName = targetName,
                    ParentTable = StripSchemaPrefix(parent),
                    Selected = true,
                    SourceDefinition = def,
                    TranslatedTargetDdl = translated,
                    Warning = warn
                });
            }
        }
        catch { }

        return list;
    }

    // =========================================================================
    // DIALECT TRANSLATION HELPERS
    // =========================================================================

    private static string ExtractViewSelectBody(string rawDef)
    {
        string trimmed = rawDef.Trim().TrimEnd(';').Trim();
        var m = Regex.Match(trimmed, @"^\s*CREATE\s+(?:OR\s+(?:REPLACE|ALTER)\s+)?VIEW\s+(?:[^\s(]+(?:\s*\([^)]*\))?)\s+AS\s+([\s\S]+)$", RegexOptions.IgnoreCase);
        if (m.Success)
            return m.Groups[1].Value.Trim().TrimEnd(';');
        return trimmed;
    }

    private static string TranslateSelectExpression(string sql, DatabaseType srcType, DatabaseType tgtType)
    {
        string s = sql;

        // 1. Strip common source schema prefixes (dbo., public., [dbo]., "public".)
        s = Regex.Replace(s, @"(?:\[dbo\]|""dbo""|dbo|`dbo`)\.", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?:\[public\]|""public""|public)\.", "", RegexOptions.IgnoreCase);

        // 2. Convert identifier quoting to target dialect
        if (tgtType == DatabaseType.PostgreSql || tgtType == DatabaseType.Oracle || tgtType == DatabaseType.Sqlite)
        {
            s = Regex.Replace(s, @"\[([^\]]+)\]", "\"$1\"");
            s = Regex.Replace(s, @"`([^`]+)`", "\"$1\"");
        }
        else if (tgtType == DatabaseType.MySql)
        {
            s = Regex.Replace(s, @"\[([^\]]+)\]", "`$1`");
            s = Regex.Replace(s, @"""([^""]+)""", "`$1`");
        }
        else if (tgtType == DatabaseType.SqlServer)
        {
            s = Regex.Replace(s, @"`([^`]+)`", "[$1]");
            s = Regex.Replace(s, @"""([^""]+)""", "[$1]");
        }

        // 3. Common cross-dialect SQL functions
        if (tgtType != DatabaseType.SqlServer)
        {
            s = Regex.Replace(s, @"\bISNULL\s*\(", "COALESCE(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bGETDATE\s*\(\s*\)", "CURRENT_TIMESTAMP", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bGETUTCDATE\s*\(\s*\)", "CURRENT_TIMESTAMP", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bLEN\s*\(", "LENGTH(", RegexOptions.IgnoreCase);
            // Convert SELECT TOP N ... -> SELECT ... LIMIT N (for Postgres, MySQL, SQLite)
            if (tgtType is DatabaseType.PostgreSql or DatabaseType.MySql or DatabaseType.Sqlite)
            {
                var topMatch = Regex.Match(s, @"\bSELECT\s+(DISTINCT\s+)?TOP\s+\(?(\d+)\)?\s+", RegexOptions.IgnoreCase);
                if (topMatch.Success)
                {
                    string distinct = topMatch.Groups[1].Value;
                    string limitN = topMatch.Groups[2].Value;
                    s = s.Remove(topMatch.Index, topMatch.Length).Insert(topMatch.Index, $"SELECT {distinct}");
                    if (!Regex.IsMatch(s, @"\bLIMIT\s+\d+\s*$", RegexOptions.IgnoreCase))
                        s = $"{s.TrimEnd()} LIMIT {limitN}";
                }
            }
        }
        else
        {
            s = Regex.Replace(s, @"\bNVL\s*\(", "ISNULL(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bNOW\s*\(\s*\)", "GETDATE()", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bLENGTH\s*\(", "LEN(", RegexOptions.IgnoreCase);
        }

        if (srcType == DatabaseType.Oracle && tgtType != DatabaseType.Oracle)
        {
            s = Regex.Replace(s, @"\bNVL\s*\(", "COALESCE(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bSYSDATE\b", "CURRENT_TIMESTAMP", RegexOptions.IgnoreCase);
        }

        return s.Trim().TrimEnd(';');
    }

    private static string TranslateProceduralBody(string sql, DatabaseType srcType, DatabaseType tgtType)
    {
        return TranslateSelectExpression(sql, srcType, tgtType);
    }

    private static string BuildPostgresRoutineFromTSql(string cleanName, string pgKind, string tsqlDef)
    {
        string qName = CrossDialectTypeMapper.QuoteIdentifier(cleanName, DatabaseType.PostgreSql);

        // 1. Parse T-SQL parameter list before AS
        string paramSignature = string.Empty;
        var headerMatch = Regex.Match(
            tsqlDef,
            @"CREATE\s+(?:OR\s+ALTER\s+)?(?:PROC(?:EDURE)?|FUNCTION)\s+[^\s(]+(?:\s*\(([\s\S]*?)\)|\s+([\s\S]*?))?\s+\bAS\b",
            RegexOptions.IgnoreCase);

        if (headerMatch.Success)
        {
            string rawParams = !string.IsNullOrWhiteSpace(headerMatch.Groups[1].Value)
                ? headerMatch.Groups[1].Value
                : headerMatch.Groups[2].Value;
            paramSignature = TranslateTSqlParamsToPostgres(rawParams);
        }

        // 2. Extract body after AS
        var asMatch = Regex.Match(tsqlDef, @"\bAS\b\s*([\s\S]+)$", RegexOptions.IgnoreCase);
        string body = asMatch.Success ? asMatch.Groups[1].Value.Trim() : tsqlDef;
        body = TranslateTSqlBodyToPostgres(body);

        // 3. Detect if this T-SQL stored procedure returns a SELECT result set -> PostgreSQL FUNCTION RETURNS TABLE(row_data JSONB)
        bool hasTopLevelSelect = Regex.IsMatch(body, @"(?m)^\s*SELECT\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(body, @"\bRETURN\s+QUERY\b", RegexOptions.IgnoreCase);

        if (pgKind == "PROCEDURE" && hasTopLevelSelect)
        {
            // Wrap the final SELECT ... (including UNION ALL / ORDER BY) in RETURN QUERY SELECT to_jsonb(_r) FROM (...) _r;
            string wrappedBody = WrapFinalSelectAsReturnQueryJsonb(body);
            if (!Regex.IsMatch(wrappedBody, @"^\s*BEGIN\b", RegexOptions.IgnoreCase))
                wrappedBody = $"BEGIN\n{wrappedBody}\nEND;";

            return $"DROP PROCEDURE IF EXISTS {qName};\nCREATE OR REPLACE FUNCTION {qName}({paramSignature})\nRETURNS SETOF JSONB\nLANGUAGE plpgsql\nAS $$\n{wrappedBody}\n$$;";
        }

        if (!Regex.IsMatch(body, @"^\s*BEGIN\b", RegexOptions.IgnoreCase))
            body = $"BEGIN\n    {body.TrimEnd(';')};\nEND;";

        if (pgKind == "FUNCTION")
        {
            return $"CREATE OR REPLACE FUNCTION {qName}({paramSignature})\nRETURNS VOID\nLANGUAGE plpgsql\nAS $$\n{body}\n$$;";
        }

        return $"CREATE OR REPLACE PROCEDURE {qName}({paramSignature})\nLANGUAGE plpgsql\nAS $$\n{body}\n$$;";
    }

    public static string TranslateTSqlParamsToPostgres(string rawParams)
    {
        if (string.IsNullOrWhiteSpace(rawParams)) return string.Empty;
        var pgParams = new List<string>();
        var matches = Regex.Matches(
            rawParams,
            @"@([a-zA-Z_][a-zA-Z0-9_]*)\s+([a-zA-Z0-9_]+(?:\s*\([^)]*\))?)(?:\s*=\s*([^,\r\n]+))?",
            RegexOptions.IgnoreCase);

        foreach (Match m in matches)
        {
            string pName = "p_" + m.Groups[1].Value;
            string rawType = m.Groups[2].Value.Trim();
            string defaultPart = m.Groups[3].Value.Trim();

            string pgType = MapSingleTSqlTypeToPg(rawType);
            string defClause = string.Empty;
            if (!string.IsNullOrWhiteSpace(defaultPart))
            {
                string cleanDef = Regex.Replace(defaultPart, @"\bOUTPUT\b", "", RegexOptions.IgnoreCase).Trim();
                cleanDef = Regex.Replace(cleanDef, @"\bN'", "'");
                if (!string.IsNullOrWhiteSpace(cleanDef))
                    defClause = $" DEFAULT {cleanDef}";
            }
            else
            {
                defClause = " DEFAULT NULL";
            }

            pgParams.Add($"{pName} {pgType}{defClause}");
        }

        return string.Join(", ", pgParams);
    }

    public static string TranslateTSqlBodyToPostgres(string tsqlBody)
    {
        string body = tsqlBody ?? string.Empty;
        body = Regex.Replace(body, @"\bSET\s+NOCOUNT\s+(?:ON|OFF)\s*;?", "", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bSET\s+ANSI_NULLS\s+(?:ON|OFF)\s*;?", "", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bSET\s+QUOTED_IDENTIFIER\s+(?:ON|OFF)\s*;?", "", RegexOptions.IgnoreCase);

        body = TranslateSelectExpression(body, DatabaseType.SqlServer, DatabaseType.PostgreSql);

        // Replace @Param variables (outside single quotes) -> p_Param
        body = Regex.Replace(body, @"(?<!@)@([a-zA-Z_][a-zA-Z0-9_]*)", "p_$1");

        // Convert CAST(... AS NVARCHAR(n) / VARCHAR(MAX) / DATETIME / BIT) -> PostgreSQL types
        body = Regex.Replace(body, @"\bAS\s+N?VARCHAR\s*(?:\(\s*(?:MAX|\d+)\s*\))?", "AS TEXT", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bAS\s+N?CHAR\s*(?:\(\s*\d+\s*\))?", "AS TEXT", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bAS\s+(?:SMALL)?DATETIME2?\b", "AS TIMESTAMP", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bAS\s+BIT\b", "AS BOOLEAN", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bAS\s+UNIQUEIDENTIFIER\b", "AS UUID", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bAS\s+MONEY\b", "AS NUMERIC(19,4)", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"\bN'([^']*)'", "'$1'");

        // Convert string concatenation ('literal' + expr or expr + 'literal') -> ||
        body = Regex.Replace(body, @"('(?:''|[^'])*')\s*\+\s*", "$1 || ");
        body = Regex.Replace(body, @"\s*\+\s*('(?:''|[^'])*')", " || $1");

        // Convert balanced IIF(cond, trueExpr, falseExpr) -> CASE WHEN cond THEN trueExpr ELSE falseExpr END
        body = ReplaceFunctionCallsBalanced(body, "IIF", args =>
            args.Count == 3 ? $"CASE WHEN {args[0].Trim()} THEN {args[1].Trim()} ELSE {args[2].Trim()} END" : null);

        // Convert balanced CHARINDEX(needle, haystack) -> STRPOS(haystack, needle)
        body = ReplaceFunctionCallsBalanced(body, "CHARINDEX", args =>
            args.Count >= 2 ? $"STRPOS({args[1].Trim()}, {args[0].Trim()})" : null);

        return body.Trim();
    }

    public static string ReplaceFunctionCallsBalanced(string sql, string funcName, Func<List<string>, string?> replacer)
    {
        if (string.IsNullOrEmpty(sql)) return sql;
        var regex = new Regex($@"\b{Regex.Escape(funcName)}\s*\(", RegexOptions.IgnoreCase);

        // Loop until no more nested calls remain (inner-most / left-to-right safe, max 60 iterations)
        for (int iter = 0; iter < 60; iter++)
        {
            var match = regex.Match(sql);
            if (!match.Success) break;

            int openParen = match.Index + match.Length - 1;
            int depth = 1;
            bool inStr = false;
            int closeParen = -1;
            var args = new List<string>();
            int argStart = openParen + 1;

            for (int i = openParen + 1; i < sql.Length; i++)
            {
                char c = sql[i];
                if (c == '\'')
                {
                    if (inStr && i + 1 < sql.Length && sql[i + 1] == '\'')
                    {
                        i++;
                        continue;
                    }
                    inStr = !inStr;
                }
                else if (!inStr)
                {
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            args.Add(sql[argStart..i]);
                            closeParen = i;
                            break;
                        }
                    }
                    else if (c == ',' && depth == 1)
                    {
                        args.Add(sql[argStart..i]);
                        argStart = i + 1;
                    }
                }
            }

            if (closeParen < 0) break;
            string? replacement = replacer(args);
            if (replacement == null) break;

            sql = sql[..match.Index] + replacement + sql[(closeParen + 1)..];
        }

        return sql;
    }

    private static string WrapFinalSelectAsReturnQueryJsonb(string body)
    {
        // Find the last top-level SELECT statement inside the block (that is not inside INSERT INTO ... SELECT)
        var matches = Regex.Matches(body, @"(?m)^\s*SELECT\b", RegexOptions.IgnoreCase);
        if (matches.Count == 0) return body;

        // Pick the first SELECT that starts a result-set query (after INSERT statements)
        Match? targetSelect = null;
        foreach (Match m in matches)
        {
            string before = body[..m.Index].TrimEnd();
            if (!Regex.IsMatch(before, @"\b(?:INSERT\s+INTO[^\n;]*|UNION(?:\s+ALL)?|\()\s*$", RegexOptions.IgnoreCase))
            {
                targetSelect = m;
                break;
            }
        }
        if (targetSelect == null) return body;

        int endIdx = body.LastIndexOf("END", StringComparison.OrdinalIgnoreCase);
        if (endIdx <= targetSelect.Index) endIdx = body.Length;

        string prefix = body[..targetSelect.Index];
        string selectChunk = body[targetSelect.Index..endIdx].Trim().TrimEnd(';');
        string suffix = endIdx < body.Length ? "\n" + body[endIdx..] : string.Empty;

        return $"{prefix}RETURN QUERY\nSELECT to_jsonb(_sp_row) FROM (\n{selectChunk}\n) AS _sp_row;{suffix}";
    }

    private static string MapSingleTSqlTypeToPg(string rawType)
    {
        string lower = (rawType ?? "text").Trim().ToLowerInvariant();
        if (lower.StartsWith("bigint")) return "BIGINT";
        if (lower.StartsWith("smallint") || lower.StartsWith("tinyint")) return "SMALLINT";
        if (lower.StartsWith("int")) return "INTEGER";
        if (lower.StartsWith("bit")) return "BOOLEAN";
        if (lower.StartsWith("decimal") || lower.StartsWith("numeric") || lower.StartsWith("money")) return "NUMERIC";
        if (lower.StartsWith("float") || lower.StartsWith("real")) return "DOUBLE PRECISION";
        if (lower.StartsWith("datetime") || lower.StartsWith("smalldatetime")) return "TIMESTAMP";
        if (lower == "date") return "DATE";
        if (lower.StartsWith("uniqueidentifier")) return "UUID";
        return "TEXT";
    }

    private static (List<string> columns, bool isUnique) ParseColumnsFromIndexSql(string indexDef)
    {
        bool isUnique = Regex.IsMatch(indexDef, @"\bCREATE\s+UNIQUE\s+INDEX\b", RegexOptions.IgnoreCase);
        var m = Regex.Match(indexDef, @"\(([^)]+)\)\s*;?\s*$");
        if (!m.Success) return (new List<string>(), isUnique);

        var cols = m.Groups[1].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.Trim().Split(' ')[0].Trim('"', '`', '[', ']'))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .ToList();
        return (cols, isUnique);
    }

    private static string StripSchemaPrefix(string name)
        => name.Contains('.') ? name.Split('.').Last().Trim() : name.Trim();

    private static string GetStringCI(Dictionary<string, object?> row, string key)
    {
        foreach (var kv in row)
        {
            if (kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return kv.Value?.ToString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static bool IsTruthy(Dictionary<string, object?> row, string key)
    {
        string val = GetStringCI(row, key).Trim().ToLowerInvariant();
        return val is "1" or "true" or "t" or "yes";
    }
}
