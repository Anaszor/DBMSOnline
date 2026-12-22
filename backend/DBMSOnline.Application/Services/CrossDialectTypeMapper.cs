using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Application.Services;

public static class CrossDialectTypeMapper
{
    public static (string canonicalType, string targetType, string? warning) MapColumnType(
        string sourceDataType,
        int maxLength,
        DatabaseType sourceEngine,
        DatabaseType targetEngine)
    {
        string canonical = ToCanonicalType(sourceDataType, sourceEngine);
        var (targetType, warning) = FromCanonicalType(canonical, maxLength, targetEngine);
        return (canonical, targetType, warning);
    }

    public static string ToCanonicalType(string? rawType, DatabaseType sourceEngine)
    {
        if (string.IsNullOrWhiteSpace(rawType))
            return "Text";

        string t = rawType.Trim().ToLowerInvariant();
        int parenIdx = t.IndexOf('(');
        string baseType = parenIdx > 0 ? t[..parenIdx].Trim() : t;

        // Boolean
        if (baseType is "bit" or "bool" or "boolean" || t == "tinyint(1)")
            return "Boolean";

        // GUID / UUID
        if (baseType is "uniqueidentifier" or "uuid" or "objectid")
            return "Guid";

        // JSON / Document / Array
        if (baseType is "json" or "jsonb" or "document" or "array")
            return "Json";

        // Binary / Blob (NOTE: In MS SQL Server, 'timestamp' is an alias for 'rowversion' = 8-byte binary, NOT a DateTime!)
        if (sourceEngine == DatabaseType.SqlServer && (baseType == "timestamp" || baseType == "rowversion"))
            return "Binary";
        if (baseType.Contains("binary") || baseType.Contains("blob") || baseType is "bytea" or "raw" or "long raw" or "image" or "rowversion")
            return "Binary";

        // Date / Time
        if (baseType == "date")
            return "Date";
        if (baseType.Contains("datetime") || baseType.Contains("timestamp") || baseType is "smalldatetime" or "datetimeoffset")
            return "DateTime";

        // Integers
        if (baseType is "bigint" or "int8" or "int64" or "bigserial")
            return "Int64";
        if (baseType is "int" or "integer" or "int4" or "int32" or "smallint" or "tinyint" or "mediumint" or "serial" or "smallserial")
            return "Int32";

        // Oracle NUMBER(p, s)
        if (baseType == "number")
        {
            if (t.Contains(',')) return "Decimal";
            return "Decimal";
        }

        // Exact Decimal / Money
        if (baseType is "decimal" or "numeric" or "money" or "smallmoney" or "decimal128")
            return "Decimal";

        // Floating Point
        if (baseType is "real" or "float" or "float4" or "float8" or "double" or "double precision" or "binary_float" or "binary_double")
            return "Float";

        // Large Text
        if (baseType is "text" or "ntext" or "clob" or "nclob" or "longtext" or "mediumtext" or "xml")
            return "Text";

        // String / Varchar
        if (baseType.Contains("char") || baseType is "string" or "varchar2" or "nvarchar2" or "enum" or "set")
            return "String";

        return "Text";
    }

    public static (string targetType, string? warning) FromCanonicalType(string canonical, int maxLength, DatabaseType targetEngine)
    {
        bool isUnbounded = maxLength <= 0 || maxLength > 4000;
        int len = isUnbounded ? 255 : maxLength;

        return targetEngine switch
        {
            DatabaseType.SqlServer => canonical switch
            {
                "Int32" => ("INT", null),
                "Int64" => ("BIGINT", null),
                "Decimal" => ("DECIMAL(18,4)", null),
                "Float" => ("FLOAT", null),
                "Boolean" => ("BIT", null),
                "Guid" => ("NVARCHAR(64)", null),
                "Date" => ("DATE", null),
                "DateTime" => ("DATETIME2", null),
                "Binary" => ("VARBINARY(MAX)", null),
                "Json" => ("NVARCHAR(MAX)", "JSON stored as NVARCHAR(MAX) in SQL Server"),
                "String" => (isUnbounded ? "NVARCHAR(MAX)" : $"NVARCHAR({len})", null),
                _ => ("NVARCHAR(MAX)", null)
            },

            DatabaseType.PostgreSql => canonical switch
            {
                "Int32" => ("INTEGER", null),
                "Int64" => ("BIGINT", null),
                "Decimal" => ("NUMERIC(18,4)", null),
                "Float" => ("DOUBLE PRECISION", null),
                "Boolean" => ("BOOLEAN", null),
                "Guid" => ("VARCHAR(64)", null),
                "Date" => ("DATE", null),
                "DateTime" => ("TIMESTAMP", null),
                "Binary" => ("BYTEA", null),
                "Json" => ("JSONB", null),
                "String" => (isUnbounded ? "TEXT" : $"VARCHAR({len})", null),
                _ => ("TEXT", null)
            },

            DatabaseType.MySql => canonical switch
            {
                "Int32" => ("INT", null),
                "Int64" => ("BIGINT", null),
                "Decimal" => ("DECIMAL(18,4)", null),
                "Float" => ("DOUBLE", null),
                "Boolean" => ("TINYINT(1)", null),
                "Guid" => ("VARCHAR(64)", null),
                "Date" => ("DATE", null),
                "DateTime" => ("DATETIME", null),
                "Binary" => ("LONGBLOB", null),
                "Json" => ("JSON", null),
                "String" => (isUnbounded ? "LONGTEXT" : $"VARCHAR({Math.Min(len, 1024)})", null),
                _ => ("LONGTEXT", null)
            },

            DatabaseType.Oracle => canonical switch
            {
                "Int32" => ("NUMBER(10)", null),
                "Int64" => ("NUMBER(19)", null),
                "Decimal" => ("NUMBER(18,4)", null),
                "Float" => ("BINARY_DOUBLE", null),
                "Boolean" => ("NUMBER(1)", "Boolean mapped to NUMBER(1) in Oracle"),
                "Guid" => ("VARCHAR2(64)", null),
                "Date" => ("DATE", null),
                "DateTime" => ("TIMESTAMP", null),
                "Binary" => ("BLOB", null),
                "Json" => ("CLOB", "JSON stored as CLOB in Oracle"),
                "String" => (isUnbounded ? "CLOB" : $"VARCHAR2({Math.Min(len, 4000)})", null),
                _ => ("CLOB", null)
            },

            DatabaseType.Sqlite => canonical switch
            {
                "Int32" or "Int64" or "Boolean" => ("INTEGER", null),
                "Decimal" or "Float" => ("REAL", null),
                "Binary" => ("BLOB", null),
                _ => ("TEXT", null)
            },

            DatabaseType.MongoDb => canonical switch
            {
                "Int32" => ("Int32", null),
                "Int64" => ("Int64", null),
                "Decimal" or "Float" => ("Double", null),
                "Boolean" => ("Boolean", null),
                "Date" or "DateTime" => ("DateTime", null),
                "Json" => ("Document", null),
                "Binary" => ("Binary", null),
                _ => ("String", null)
            },

            _ => ("TEXT", null)
        };
    }

    public static string QuoteIdentifier(string identifier, DatabaseType dbType)
    {
        string clean = identifier.Trim().Trim('[', ']', '"', '`');
        if (clean.Contains('.'))
        {
            var parts = clean.Split('.', 2);
            return $"{QuoteIdentifier(parts[0], dbType)}.{QuoteIdentifier(parts[1], dbType)}";
        }

        return dbType switch
        {
            DatabaseType.SqlServer => $"[{clean}]",
            DatabaseType.MySql => $"`{clean}`",
            _ => $"\"{clean}\""
        };
    }

    public static string GenerateCreateTableDdl(string tableName, List<MigrationColumnMappingDto> columns, DatabaseType targetEngine)
    {
        var uniqueCols = columns
            .GroupBy(c => c.TargetColumn, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (targetEngine == DatabaseType.MongoDb)
        {
            return $"// MongoDB schemaless collection '{tableName}' (auto-created on first document insert)\n// Fields: {string.Join(", ", uniqueCols.Select(c => $"{c.TargetColumn}:{c.TargetDataType}"))}";
        }

        string qt = QuoteIdentifier(tableName, targetEngine);
        var pkCols = uniqueCols.Where(c => c.IsPrimaryKey).ToList();
        bool singlePk = pkCols.Count == 1;

        var colLines = new List<string>();
        foreach (var col in uniqueCols)
        {
            string qc = QuoteIdentifier(col.TargetColumn, targetEngine);
            string colType = col.TargetDataType;

            // Avoid Oracle/MySQL/SQLServer PK on unbounded TEXT/CLOB/NVARCHAR(MAX)
            if (col.IsPrimaryKey)
            {
                if (targetEngine == DatabaseType.SqlServer && colType.Equals("NVARCHAR(MAX)", StringComparison.OrdinalIgnoreCase))
                    colType = "NVARCHAR(255)";
                else if (targetEngine == DatabaseType.MySql && colType.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
                    colType = "VARCHAR(255)";
                else if (targetEngine == DatabaseType.Oracle && colType.Equals("CLOB", StringComparison.OrdinalIgnoreCase))
                    colType = "VARCHAR2(255)";
            }

            string nullSql = (col.IsNullable && !col.IsPrimaryKey) ? "NULL" : "NOT NULL";
            string pkSql = singlePk && col.IsPrimaryKey ? " PRIMARY KEY" : "";

            colLines.Add($"    {qc} {colType} {nullSql}{pkSql}");
        }

        if (pkCols.Count > 1)
        {
            string pkList = string.Join(", ", pkCols.Select(c => QuoteIdentifier(c.TargetColumn, targetEngine)));
            colLines.Add($"    PRIMARY KEY ({pkList})");
        }

        string body = string.Join(",\n", colLines);

        return targetEngine switch
        {
            DatabaseType.SqlServer =>
                $"IF OBJECT_ID(N'{tableName.Replace("'", "''")}', N'U') IS NULL\nBEGIN\nCREATE TABLE {qt} (\n{body}\n);\nEND;",
            DatabaseType.Oracle =>
                $"CREATE TABLE {qt} (\n{body}\n)",
            _ =>
                $"CREATE TABLE IF NOT EXISTS {qt} (\n{body}\n);"
        };
    }

    public static string GenerateDropTableDdl(string tableName, DatabaseType targetEngine)
    {
        string qt = QuoteIdentifier(tableName, targetEngine);
        return targetEngine switch
        {
            DatabaseType.SqlServer => $"IF OBJECT_ID(N'{tableName.Replace("'", "''")}', N'U') IS NOT NULL DROP TABLE {qt};",
            DatabaseType.Oracle => $"BEGIN EXECUTE IMMEDIATE 'DROP TABLE {qt} CASCADE CONSTRAINTS'; EXCEPTION WHEN OTHERS THEN IF SQLCODE != -942 THEN RAISE; END IF; END;",
            _ => $"DROP TABLE IF EXISTS {qt};"
        };
    }

    public static string GenerateTruncateTableDdl(string tableName, DatabaseType targetEngine)
    {
        string qt = QuoteIdentifier(tableName, targetEngine);
        return targetEngine switch
        {
            DatabaseType.Sqlite => $"DELETE FROM {qt};",
            DatabaseType.Oracle => $"DELETE FROM {qt}",
            _ => $"DELETE FROM {qt};"
        };
    }

    public static object? CoerceValueForTarget(object? rawValue, string canonicalType, DatabaseType targetEngine)
    {
        if (rawValue == null || rawValue is DBNull)
            return null;

        if (rawValue is JsonElement je)
        {
            rawValue = je.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => je.GetString(),
                JsonValueKind.Number => je.TryGetInt64(out var l) ? l : je.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => je.GetRawText()
            };
            if (rawValue == null) return null;
        }

        if (rawValue is byte[] rawBytes)
        {
            if (canonicalType == "Binary")
                return rawBytes;
            return Convert.ToHexString(rawBytes);
        }

        string str = rawValue.ToString() ?? string.Empty;
        if (targetEngine == DatabaseType.PostgreSql && str.IndexOf('\0') >= 0)
        {
            str = str.Replace("\0", string.Empty);
        }

        try
        {
            return canonicalType switch
            {
                "Binary" => rawValue is byte[] b ? b : Encoding.UTF8.GetBytes(str),
                "Boolean" => targetEngine switch
                {
                    DatabaseType.Oracle or DatabaseType.Sqlite => (str.Equals("true", StringComparison.OrdinalIgnoreCase) || str == "1") ? 1 : 0,
                    _ => (str.Equals("true", StringComparison.OrdinalIgnoreCase) || str == "1")
                },
                "Int32" => int.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out int i32)
                    ? i32
                    : (double.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out double d32) ? Convert.ToInt32(d32) : 0),
                "Int64" => long.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out long i64)
                    ? i64
                    : (double.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out double d64) ? Convert.ToInt64(d64) : 0L),
                "Decimal" => decimal.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal dec) ? dec : 0m,
                "Float" => double.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out double dbl) ? dbl : 0d,
                "DateTime" or "Date" => targetEngine == DatabaseType.Sqlite
                    ? (rawValue is DateTime dt ? dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : str)
                    : (rawValue is DateTime dtVal
                        ? DateTime.SpecifyKind(dtVal, DateTimeKind.Unspecified)
                        : (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDt)
                            ? DateTime.SpecifyKind(parsedDt, DateTimeKind.Unspecified)
                            : (object)str)),
                _ => str
            };
        }
        catch
        {
            return str;
        }
    }

    public static string FormatEngineName(DatabaseType dbType) => dbType switch
    {
        DatabaseType.SqlServer => "MS SQL Server",
        DatabaseType.PostgreSql => "PostgreSQL",
        DatabaseType.MySql => "MySQL",
        DatabaseType.Sqlite => "SQLite",
        DatabaseType.MongoDb => "MongoDB",
        DatabaseType.Oracle => "Oracle",
        _ => dbType.ToString()
    };

    public static BridgeNativeScriptResultDto BuildNativeBridgeBlueprint(
        SavedConnection source,
        string sourceDb,
        SavedConnection target,
        string targetDb)
    {
        string srcName = FormatEngineName(source.DatabaseType);
        string tgtName = FormatEngineName(target.DatabaseType);
        string linkAlias = RegexSafeAlias($"{source.DatabaseType}_{target.DatabaseType}_BRIDGE");

        var result = new BridgeNativeScriptResultDto
        {
            ArchitectureTitle = $"{srcName} ↔ {tgtName} Enterprise Bridge Blueprint",
            Summary = $"DBMSOnline Studio already provides a zero-driver live Federated Query & Sync Bridge between {srcName} ({source.Host}) and {tgtName} ({target.Host}). Below are the optional database-native gateway DDL scripts if your infrastructure team also wants server-level linked servers / FDWs."
        };

        // Case 1: Oracle <-> SQL Server (the classic enterprise pair!)
        if ((source.DatabaseType == DatabaseType.Oracle && target.DatabaseType == DatabaseType.SqlServer) ||
            (source.DatabaseType == DatabaseType.SqlServer && target.DatabaseType == DatabaseType.Oracle))
        {
            var oracleConn = source.DatabaseType == DatabaseType.Oracle ? source : target;
            var mssqlConn = source.DatabaseType == DatabaseType.SqlServer ? source : target;
            string oraDb = source.DatabaseType == DatabaseType.Oracle ? sourceDb : targetDb;
            string sqlDb = source.DatabaseType == DatabaseType.SqlServer ? sourceDb : targetDb;

            result.PrimaryScriptTitle = "MS SQL Server → Oracle Linked Server (OraOLEDB.Oracle)";
            result.PrimaryScript = $@"-- Run on MS SQL Server ({mssqlConn.Host} / {sqlDb})
-- 1. Enable AllowInProcess on Oracle OLE DB Provider
EXEC master.dbo.sp_MSset_oledb_prop N'OraOLEDB.Oracle', N'AllowInProcess', 1;
EXEC master.dbo.sp_MSset_oledb_prop N'OraOLEDB.Oracle', N'DynamicParameters', 1;

-- 2. Register Linked Server pointing to Oracle ({oracleConn.Host}:{oracleConn.Port}/{oraDb})
EXEC master.dbo.sp_addlinkedserver
    @server     = N'ORACLE_BRIDGE_LINK',
    @srvproduct = N'Oracle',
    @provider   = N'OraOLEDB.Oracle',
    @datasrc    = N'//{oracleConn.Host}:{(oracleConn.Port > 0 ? oracleConn.Port : 1521)}/{oraDb}';

-- 3. Map Credentials (replace <ORACLE_PASSWORD>)
EXEC master.dbo.sp_addlinkedsrvlogin
    @rmtsrvname  = N'ORACLE_BRIDGE_LINK',
    @useself     = N'False',
    @rmtuser     = N'{oracleConn.Username}',
    @rmtpassword = N'<ORACLE_PASSWORD>';

-- 4. Test Cross-Database Query using OPENQUERY
SELECT * FROM OPENQUERY(ORACLE_BRIDGE_LINK, 'SELECT TABLE_NAME FROM USER_TABLES FETCH FIRST 20 ROWS ONLY');";

            result.AlternativeScriptTitle = "Oracle → MS SQL Server Database Link (Oracle Database Gateway for SQL Server / DG4MSQL)";
            result.AlternativeScript = $@"-- Run on Oracle ({oracleConn.Host} / {oraDb}) after configuring dg4msql listener
CREATE PUBLIC DATABASE LINK MSSQL_BRIDGE_LINK
CONNECT TO ""{mssqlConn.Username}"" IDENTIFIED BY ""<MSSQL_PASSWORD>""
USING '(DESCRIPTION=
  (ADDRESS=(PROTOCOL=TCP)(HOST={mssqlConn.Host})(PORT=1521))
  (CONNECT_DATA=(SID=dg4msql))
  (HS=OK)
)';

-- Test Cross-Database Join from Oracle to MS SQL Server
SELECT * FROM ""dbo"".""Orders""@MSSQL_BRIDGE_LINK FETCH FIRST 20 ROWS ONLY;";

            result.Prerequisites = new List<string>
            {
                "For live zero-setup bridging inside DBMSOnline Studio: no native drivers or DBAs required — use Federated SQL & Live Sync directly in this tab.",
                "For SQL Server Linked Server: install Oracle ODAC (OraOLEDB.Oracle 64-bit) on the SQL Server host.",
                "For Oracle → MSSQL DB Link: configure Oracle Database Gateway for SQL Server (DG4MSQL) or ODBC Heterogeneous Services (DG4ODBC)."
            };
            return result;
        }

        // Universal 6x6 Native Bridge Script Generator (all 36 pairs across SqlServer, PostgreSql, MySql, Oracle, Sqlite, MongoDb)
        var (primaryTitle, primarySql, prereq1) = BuildDirectedNativeBridgeScript(source, sourceDb, target, targetDb, linkAlias);
        var (reverseTitle, reverseSql, prereq2) = BuildDirectedNativeBridgeScript(target, targetDb, source, sourceDb, $"{linkAlias}_REV");

        result.PrimaryScriptTitle = primaryTitle;
        result.PrimaryScript = primarySql;
        result.AlternativeScriptTitle = reverseTitle;
        result.AlternativeScript = reverseSql;
        result.Prerequisites = new List<string>
        {
            $"Zero-setup option: DBMSOnline Studio Live Federated SQL, Enterprise REST API Gateway (/api/bridge/gateway/<slug>), and Auto-Sync work immediately for {srcName} ↔ {tgtName} without installing DB drivers on your database servers."
        };
        if (!string.IsNullOrWhiteSpace(prereq1)) result.Prerequisites.Add(prereq1);
        if (!string.IsNullOrWhiteSpace(prereq2) && !prereq2.Equals(prereq1, StringComparison.OrdinalIgnoreCase)) result.Prerequisites.Add(prereq2);

        return result;
    }

    /// <summary>
    /// Generates an authentic, production-ready native link/federation DDL script from ANY host DB engine to ANY remote DB engine (full 6x6 matrix).
    /// </summary>
    private static (string title, string script, string prerequisite) BuildDirectedNativeBridgeScript(
        SavedConnection host,
        string hostDb,
        SavedConnection remote,
        string remoteDb,
        string alias)
    {
        string hName = FormatEngineName(host.DatabaseType);
        string rName = FormatEngineName(remote.DatabaseType);
        string hHost = string.IsNullOrWhiteSpace(host.Host) ? "localhost" : host.Host;
        string rHost = string.IsNullOrWhiteSpace(remote.Host) ? "localhost" : remote.Host;
        string rUser = string.IsNullOrWhiteSpace(remote.Username) ? "remote_user" : remote.Username;
        string rDb = string.IsNullOrWhiteSpace(remoteDb) ? remote.DatabaseName : remoteDb;
        string safeAlias = RegexSafeAlias(alias).ToUpperInvariant();
        string lowerAlias = safeAlias.ToLowerInvariant();

        switch (host.DatabaseType)
        {
            // 1. HOST = MS SQL SERVER -> ANY OF 6 ENGINES
            case DatabaseType.SqlServer:
                return remote.DatabaseType switch
                {
                    DatabaseType.Oracle => (
                        $"MS SQL Server → Oracle Linked Server (OraOLEDB.Oracle)",
                        $@"-- Run on MS SQL Server ({hHost} / {hostDb})
EXEC master.dbo.sp_MSset_oledb_prop N'OraOLEDB.Oracle', N'AllowInProcess', 1;
EXEC master.dbo.sp_MSset_oledb_prop N'OraOLEDB.Oracle', N'DynamicParameters', 1;

EXEC master.dbo.sp_addlinkedserver
    @server     = N'{safeAlias}',
    @srvproduct = N'Oracle',
    @provider   = N'OraOLEDB.Oracle',
    @datasrc    = N'//{rHost}:{(remote.Port > 0 ? remote.Port : 1521)}/{rDb}';

EXEC master.dbo.sp_addlinkedsrvlogin
    @rmtsrvname  = N'{safeAlias}',
    @useself     = N'False',
    @rmtuser     = N'{rUser}',
    @rmtpassword = N'<ORACLE_PASSWORD>';

-- Query remote Oracle live via OPENQUERY
SELECT * FROM OPENQUERY({safeAlias}, 'SELECT TABLE_NAME FROM USER_TABLES FETCH FIRST 20 ROWS ONLY');",
                        "For MS SQL → Oracle Linked Server: install Oracle ODAC (OraOLEDB.Oracle 64-bit) on the SQL Server host."
                    ),
                    DatabaseType.SqlServer => (
                        $"MS SQL Server → MS SQL Server Linked Server (MSOLEDBSQL)",
                        $@"-- Run on MS SQL Server ({hHost} / {hostDb})
EXEC master.dbo.sp_addlinkedserver
    @server     = N'{safeAlias}',
    @srvproduct = N'',
    @provider   = N'MSOLEDBSQL',
    @datasrc    = N'{rHost}{(remote.Port > 0 && remote.Port != 1433 ? $",{remote.Port}" : "")}',
    @catalog    = N'{rDb}';

EXEC master.dbo.sp_addlinkedsrvlogin
    @rmtsrvname  = N'{safeAlias}',
    @useself     = N'False',
    @rmtuser     = N'{rUser}',
    @rmtpassword = N'<MSSQL_PASSWORD>';

-- Query remote SQL Server via 4-part name
SELECT TOP 50 * FROM [{safeAlias}].[{rDb}].[dbo].[<TableName>];",
                        "For MS SQL → MS SQL Linked Server: ensure TCP/IP port 1433 is open and MSOLEDBSQL driver is installed."
                    ),
                    DatabaseType.PostgreSql => (
                        $"MS SQL Server → PostgreSQL Linked Server (psqlODBC / PGNP)",
                        $@"-- Run on MS SQL Server ({hHost} / {hostDb}) after installing PostgreSQL Unicode(x64) ODBC Driver
EXEC master.dbo.sp_addlinkedserver
    @server     = N'{safeAlias}',
    @srvproduct = N'PostgreSQL',
    @provider   = N'MSDASQL',
    @provstr    = N'Driver={{PostgreSQL Unicode(x64)}};Server={rHost};Port={(remote.Port > 0 ? remote.Port : 5432)};Database={rDb};Uid={rUser};Pwd=<PG_PASSWORD>;';

-- Expose remote PostgreSQL table as a native SQL Server View for enterprise apps
CREATE OR ALTER VIEW dbo.vw_PG_RemoteData AS
SELECT * FROM OPENQUERY({safeAlias}, 'SELECT * FROM public.<table_name> LIMIT 1000');",
                        "For MS SQL → PostgreSQL Linked Server: install psqlODBC (PostgreSQL Unicode x64) on the SQL Server machine."
                    ),
                    DatabaseType.MySql => (
                        $"MS SQL Server → MySQL Linked Server (MySQL ODBC 8.0)",
                        $@"-- Run on MS SQL Server ({hHost} / {hostDb}) after installing MySQL ODBC 8.0 Unicode Driver
EXEC master.dbo.sp_addlinkedserver
    @server     = N'{safeAlias}',
    @srvproduct = N'MySQL',
    @provider   = N'MSDASQL',
    @provstr    = N'Driver={{MySQL ODBC 8.0 Unicode Driver}};Server={rHost};Port={(remote.Port > 0 ? remote.Port : 3306)};Database={rDb};User={rUser};Password=<MYSQL_PASSWORD>;Option=3;';

-- Query MySQL live from SQL Server
SELECT * FROM OPENQUERY({safeAlias}, 'SELECT * FROM <table_name> LIMIT 100');",
                        "For MS SQL → MySQL Linked Server: install MySQL Connector/ODBC 8.0 (64-bit) on the SQL Server host."
                    ),
                    DatabaseType.MongoDb => (
                        $"MS SQL Server → MongoDB PolyBase External Table",
                        $@"-- Run on MS SQL Server 2019+ ({hHost} / {hostDb}) with PolyBase enabled
CREATE DATABASE SCOPED CREDENTIAL [{safeAlias}_Cred]
WITH IDENTITY = '{rUser}', SECRET = '<MONGO_PASSWORD>';

CREATE EXTERNAL DATA SOURCE [{safeAlias}_Mongo]
WITH (
    LOCATION = 'mongodb://{rHost}:{(remote.Port > 0 ? remote.Port : 27017)}',
    CREDENTIAL = [{safeAlias}_Cred]
);

CREATE EXTERNAL TABLE dbo.Mongo_RemoteCollection (
    [_id] NVARCHAR(64) NOT NULL,
    [Name] NVARCHAR(255) NULL
)
WITH (
    LOCATION = '{rDb}.<CollectionName>',
    DATA_SOURCE = [{safeAlias}_Mongo]
);

SELECT TOP 50 * FROM dbo.Mongo_RemoteCollection;",
                        "For MS SQL → MongoDB PolyBase: enable SQL Server PolyBase feature (`sp_configure 'polybase enabled', 1`)."
                    ),
                    _ => (
                        $"MS SQL Server → SQLite Linked Server (SQLite3 ODBC)",
                        $@"-- Run on MS SQL Server ({hHost} / {hostDb}) with SQLite3 ODBC Driver (64-bit)
EXEC master.dbo.sp_addlinkedserver
    @server     = N'{safeAlias}',
    @srvproduct = N'SQLite',
    @provider   = N'MSDASQL',
    @provstr    = N'Driver={{SQLite3 ODBC Driver}};Database={rDb};';

SELECT * FROM OPENQUERY({safeAlias}, 'SELECT * FROM <TableName> LIMIT 100');",
                        "For MS SQL → SQLite Linked Server: install SQLite3 ODBC Driver (64-bit) on the SQL Server host."
                    )
                };

            // 2. HOST = POSTGRESQL -> ANY OF 6 ENGINES (NATIVE FDW)
            case DatabaseType.PostgreSql:
                {
                    string fdwExt = remote.DatabaseType switch
                    {
                        DatabaseType.Oracle => "oracle_fdw",
                        DatabaseType.SqlServer => "tds_fdw",
                        DatabaseType.MySql => "mysql_fdw",
                        DatabaseType.MongoDb => "mongo_fdw",
                        DatabaseType.Sqlite => "sqlite_fdw",
                        _ => "postgres_fdw"
                    };

                    string serverOptions = remote.DatabaseType switch
                    {
                        DatabaseType.Oracle => $"dbserver '//{rHost}:{(remote.Port > 0 ? remote.Port : 1521)}/{rDb}'",
                        DatabaseType.SqlServer => $"servername '{rHost}', port '{(remote.Port > 0 ? remote.Port : 1433)}', database '{rDb}', tds_version '7.4'",
                        DatabaseType.MySql => $"host '{rHost}', port '{(remote.Port > 0 ? remote.Port : 3306)}'",
                        DatabaseType.MongoDb => $"address '{rHost}', port '{(remote.Port > 0 ? remote.Port : 27017)}'",
                        DatabaseType.Sqlite => $"database '{rDb}'",
                        _ => $"host '{rHost}', port '{(remote.Port > 0 ? remote.Port : 5432)}', dbname '{rDb}'"
                    };

                    string userMapOptions = remote.DatabaseType switch
                    {
                        DatabaseType.Sqlite => "-- SQLite FDW requires no user mapping credentials",
                        DatabaseType.Oracle => $@"CREATE USER MAPPING IF NOT EXISTS FOR CURRENT_USER
SERVER {lowerAlias}_srv
OPTIONS (user '{rUser}', password '<REMOTE_PASSWORD>');",
                        _ => $@"CREATE USER MAPPING IF NOT EXISTS FOR CURRENT_USER
SERVER {lowerAlias}_srv
OPTIONS (username '{rUser}', password '<REMOTE_PASSWORD>');"
                    };

                    string importSnippet = remote.DatabaseType switch
                    {
                        DatabaseType.MongoDb => $@"CREATE FOREIGN TABLE bridged_mongo_col (
    _id NAME,
    name TEXT
) SERVER {lowerAlias}_srv OPTIONS (database '{rDb}', collection '<CollectionName>');",
                        DatabaseType.MySql => $@"CREATE SCHEMA IF NOT EXISTS bridged_mysql;
IMPORT FOREIGN SCHEMA ""{rDb}"" FROM SERVER {lowerAlias}_srv INTO bridged_mysql;",
                        DatabaseType.SqlServer => $@"CREATE SCHEMA IF NOT EXISTS bridged_mssql;
IMPORT FOREIGN SCHEMA dbo FROM SERVER {lowerAlias}_srv INTO bridged_mssql;",
                        DatabaseType.Sqlite => $@"CREATE SCHEMA IF NOT EXISTS bridged_sqlite;
IMPORT FOREIGN SCHEMA public FROM SERVER {lowerAlias}_srv INTO bridged_sqlite;",
                        _ => $@"CREATE SCHEMA IF NOT EXISTS bridged_{remote.DatabaseType.ToString().ToLowerInvariant()};
IMPORT FOREIGN SCHEMA public FROM SERVER {lowerAlias}_srv INTO bridged_{remote.DatabaseType.ToString().ToLowerInvariant()};"
                    };

                    return (
                        $"PostgreSQL Foreign Data Wrapper ({fdwExt}) → {rName}",
                        $@"-- Run on PostgreSQL ({hHost} / {hostDb}) to mount {rName} ({rHost}) as native foreign tables
CREATE EXTENSION IF NOT EXISTS {fdwExt};

CREATE SERVER IF NOT EXISTS {lowerAlias}_srv
FOREIGN DATA WRAPPER {fdwExt}
OPTIONS ({serverOptions});

{userMapOptions}

{importSnippet}",
                        $"For native PostgreSQL → {rName} FDW: install the `{fdwExt}` extension on the PostgreSQL server."
                    );
                }

            // 3. HOST = ORACLE -> ANY OF 6 ENGINES (NATIVE DB LINK / DG4MSQL / DG4ODBC)
            case DatabaseType.Oracle:
                if (remote.DatabaseType == DatabaseType.Oracle)
                {
                    return (
                        $"Oracle → Oracle Native Database Link",
                        $@"-- Run on Oracle ({hHost} / {hostDb})
CREATE PUBLIC DATABASE LINK {safeAlias}
CONNECT TO ""{rUser}"" IDENTIFIED BY ""<ORACLE_PASSWORD>""
USING '(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={rHost})(PORT={(remote.Port > 0 ? remote.Port : 1521)}))(CONNECT_DATA=(SERVICE_NAME={rDb})))';

-- Query remote Oracle live
SELECT * FROM <TABLE_NAME>@{safeAlias} FETCH FIRST 50 ROWS ONLY;",
                        "For Oracle → Oracle DB Link: ensure SQL*Net port 1521 is reachable between both Oracle hosts."
                    );
                }
                else
                {
                    string gatewaySid = remote.DatabaseType == DatabaseType.SqlServer ? "dg4msql" : "dg4odbc";
                    string gatewayLabel = remote.DatabaseType == DatabaseType.SqlServer ? "DG4MSQL (Database Gateway for SQL Server)" : $"DG4ODBC (Heterogeneous Services for {rName})";
                    return (
                        $"Oracle → {rName} Database Link ({gatewayLabel})",
                        $@"-- 1. Configure Oracle {gatewaySid} listener ($ORACLE_HOME/hs/admin/init{gatewaySid}.ora) pointing to {rName} ({rHost} / {rDb})
-- 2. Run on Oracle ({hHost} / {hostDb}):
CREATE PUBLIC DATABASE LINK {safeAlias}
CONNECT TO ""{rUser}"" IDENTIFIED BY ""<REMOTE_PASSWORD>""
USING '(DESCRIPTION=
  (ADDRESS=(PROTOCOL=TCP)(HOST={hHost})(PORT=1521))
  (CONNECT_DATA=(SID={gatewaySid}))
  (HS=OK)
)';

-- Query remote {rName} live from Oracle
SELECT * FROM ""<TableName>""@{safeAlias} FETCH FIRST 50 ROWS ONLY;",
                        $"For Oracle → {rName}: configure Oracle {gatewayLabel} with the {rName} ODBC driver."
                    );
                }

            // 4. HOST = MYSQL / MARIADB -> ANY OF 6 ENGINES (FEDERATED / CONNECT ENGINE)
            case DatabaseType.MySql:
                if (remote.DatabaseType == DatabaseType.MySql)
                {
                    return (
                        $"MySQL → MySQL FEDERATED Storage Engine Link",
                        $@"-- Run on MySQL ({hHost} / {hostDb}) with `federated` plugin enabled in my.cnf
CREATE SERVER {lowerAlias}_srv
FOREIGN DATA WRAPPER mysql
OPTIONS (
    USER '{rUser}',
    PASSWORD '<MYSQL_PASSWORD>',
    HOST '{rHost}',
    PORT {(remote.Port > 0 ? remote.Port : 3306)},
    DATABASE '{rDb}'
);

CREATE TABLE bridged_remote_table (
    Id INT PRIMARY KEY,
    Name VARCHAR(255)
) ENGINE=FEDERATED CONNECTION='{lowerAlias}_srv/<RemoteTableName>';

SELECT * FROM bridged_remote_table LIMIT 50;",
                        "For MySQL → MySQL FEDERATED: enable `federated` in my.cnf / my.ini and restart MySQL."
                    );
                }
                else
                {
                    string connectType = remote.DatabaseType == DatabaseType.MongoDb ? "MONGO" : "ODBC";
                    string connStr = remote.DatabaseType switch
                    {
                        DatabaseType.SqlServer => $"Driver={{ODBC Driver 18 for SQL Server}};Server={rHost},{(remote.Port > 0 ? remote.Port : 1433)};Database={rDb};Uid={rUser};Pwd=<REMOTE_PASSWORD>;",
                        DatabaseType.PostgreSql => $"Driver={{PostgreSQL Unicode}};Server={rHost};Port={(remote.Port > 0 ? remote.Port : 5432)};Database={rDb};Uid={rUser};Pwd=<REMOTE_PASSWORD>;",
                        DatabaseType.Oracle => $"Driver={{Oracle in instantclient}};Dbq={rHost}:{(remote.Port > 0 ? remote.Port : 1521)}/{rDb};Uid={rUser};Pwd=<REMOTE_PASSWORD>;",
                        DatabaseType.Sqlite => $"Driver={{SQLite3 ODBC Driver}};Database={rDb};",
                        DatabaseType.MongoDb => $"mongodb://{rUser}:<REMOTE_PASSWORD>@{rHost}:{(remote.Port > 0 ? remote.Port : 27017)}/{rDb}",
                        _ => $"Server={rHost};Database={rDb};Uid={rUser};Pwd=<REMOTE_PASSWORD>;"
                    };

                    return (
                        $"MySQL / MariaDB CONNECT Engine → {rName}",
                        $@"-- Run on MariaDB / MySQL with CONNECT storage engine (`INSTALL SONAME 'ha_connect';`)
CREATE TABLE bridged_{remote.DatabaseType.ToString().ToLowerInvariant()}_tbl
ENGINE=CONNECT TABLE_TYPE={connectType}
TABNAME='<RemoteTableOrCollection>'
CONNECTION='{connStr}';

SELECT * FROM bridged_{remote.DatabaseType.ToString().ToLowerInvariant()}_tbl LIMIT 50;",
                        $"For MariaDB/MySQL → {rName}: install `ha_connect` plugin and the {rName} {connectType} client driver (or use DBMSOnline's zero-driver REST Gateway)."
                    );
                }

            // 5. HOST = MONGODB -> ANY OF 6 ENGINES
            case DatabaseType.MongoDb:
                if (remote.DatabaseType == DatabaseType.MongoDb)
                {
                    return (
                        $"MongoDB → MongoDB Aggregation / Atlas Federated Pipeline",
                        $@"// Run via mongosh or Atlas Data Federation ({hHost}/{hostDb} ↔ {rHost}/{rDb})
// Cross-database / cross-collection $lookup & $merge sync:
db.getSiblingDB('{hostDb}').<SourceCollection>.aggregate([
  {{ $lookup: {{
      from: '<TargetCollection>',
      localField: 'accountId',
      foreignField: '_id',
      as: 'linkedDocs'
  }} }},
  {{ $limit: 50 }}
]);",
                        "For MongoDB ↔ MongoDB across separate clusters: use MongoDB Atlas Data Federation or DBMSOnline's Live Bridge & Scheduled Sync."
                    );
                }
                else
                {
                    return (
                        $"MongoDB → {rName} Enterprise Bridge via DBMSOnline Gateway & BI Connector",
                        $@"// MongoDB does not natively execute SQL against {rName} inside mongod.
// Use DBMSOnline Studio's Live Cross-DB Federated SQL or Enterprise REST Gateway:
SELECT m._id, m.Name, r.*
FROM @source.<MongoCollection> m
INNER JOIN @target.<{rName}Table> r
  ON m.externalId = r.Id
LIMIT 100;

// Or sync MongoDB documents → {rName} tables automatically on a schedule
// via Bridge → Auto-Sync & Webhooks (with HMAC-SHA256 webhook notifications).",
                        $"MongoDB ↔ {rName} works natively inside DBMSOnline Studio (Federated SQL, REST API Gateway, and Scheduled Sync) with zero external connectors."
                    );
                }

            // 6. HOST = SQLITE -> ANY OF 6 ENGINES
            default:
                if (remote.DatabaseType == DatabaseType.Sqlite)
                {
                    return (
                        $"SQLite → SQLite Native ATTACH DATABASE Cross-DB Join",
                        $@"-- Run directly on SQLite ({hostDb})
ATTACH DATABASE '{rDb}' AS {lowerAlias};

SELECT s.*, t.*
FROM main.<SourceTable> s
INNER JOIN {lowerAlias}.<TargetTable> t
  ON s.Id = t.Id
LIMIT 100;",
                        "SQLite ATTACH DATABASE works natively when both SQLite files are accessible on the same host."
                    );
                }
                else
                {
                    return (
                        $"SQLite ↔ {rName} Live Bridge (DBMSOnline Federation + Virtual REST API)",
                        $@"-- Run live inside DBMSOnline Studio DB Bridge (joins local SQLite with remote {rName}):
SELECT s.*, t.*
FROM @source.<SqliteTable> s
INNER JOIN @target.<{rName}Table> t
  ON s.Id = t.Id
LIMIT 100;

-- Publish this query in 'Enterprise API Gateway' to give any C#/Python/Node/Power BI app
-- instant REST access to joined SQLite + {rName} data with an X-API-Key.",
                        $"SQLite has no remote network client built in — DBMSOnline acts as the live federation & sync bridge between SQLite and {rName}."
                    );
                }
        }
    }

    private static string RegexSafeAlias(string raw)
    {
        var sb = new StringBuilder();
        foreach (char c in raw)
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        return sb.ToString();
    }
}
