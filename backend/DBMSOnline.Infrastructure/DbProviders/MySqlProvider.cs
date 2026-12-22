using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading.Tasks;
using MySqlConnector;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Infrastructure.DbProviders;

public class MySqlProvider : IDbProvider
{
    public DatabaseType DatabaseType => DatabaseType.MySql;

    private string BuildConnectionString(SavedConnection connection, string databaseName, string decryptedPassword, string decryptedConnectionString)
    {
        if (!string.IsNullOrWhiteSpace(decryptedConnectionString))
            return decryptedConnectionString;

        var builder = new MySqlConnectionStringBuilder
        {
            Server = connection.Host,
            Port = connection.Port > 0 ? (uint)connection.Port : 3306,
            Database = string.IsNullOrWhiteSpace(databaseName) ? connection.DatabaseName : databaseName,
            UserID = connection.Username,
            Password = decryptedPassword,
            SslMode = connection.EnforceSsl ? MySqlSslMode.Required : MySqlSslMode.Preferred,
            AllowLoadLocalInfile = false,
            ConnectionTimeout = 15
        };

        return builder.ToString();
    }

    public async Task<bool> TestConnectionAsync(SavedConnection connection, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, connection.DatabaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();
        return conn.State == ConnectionState.Open;
    }

    public async Task<List<string>> GetDatabasesAsync(SavedConnection connection, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, string.Empty, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        var databases = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SHOW DATABASES;";

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            string db = reader.GetString(0);
            if (db != "information_schema" && db != "mysql" && db != "performance_schema" && db != "sys")
            {
                databases.Add(db);
            }
        }
        return databases;
    }

    public async Task<List<TableSchemaDto>> GetTablesAsync(SavedConnection connection, string databaseName, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, databaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        var tables = new List<TableSchemaDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = @dbName ORDER BY TABLE_NAME;";
        cmd.Parameters.AddWithValue("@dbName", string.IsNullOrWhiteSpace(databaseName) ? connection.DatabaseName : databaseName);

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(new TableSchemaDto
            {
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                TableType = reader.GetString(2).Contains("VIEW", StringComparison.OrdinalIgnoreCase) ? "VIEW" : "TABLE"
            });
        }
        return tables;
    }

    public async Task<List<ColumnSchemaDto>> GetColumnsAsync(SavedConnection connection, string databaseName, string tableName, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, databaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        var columns = new List<ColumnSchemaDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE, COLUMN_DEFAULT, COLUMN_KEY
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @dbName AND TABLE_NAME = @tableName
            ORDER BY ORDINAL_POSITION;";
        cmd.Parameters.AddWithValue("@dbName", string.IsNullOrWhiteSpace(databaseName) ? connection.DatabaseName : databaseName);
        cmd.Parameters.AddWithValue("@tableName", tableName);

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(new ColumnSchemaDto
            {
                ColumnName = reader.GetString(0),
                DataType = reader.GetString(1),
                IsNullable = reader.GetString(2).Equals("YES", StringComparison.OrdinalIgnoreCase),
                DefaultValue = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                IsPrimaryKey = !reader.IsDBNull(4) && reader.GetString(4).Equals("PRI", StringComparison.OrdinalIgnoreCase)
            });
        }
        return columns;
    }

    public async Task<QueryResultDto> ExecuteQueryAsync(SavedConnection connection, string databaseName, string queryText, int maxRows, int timeoutSeconds, string decryptedPassword, string decryptedConnectionString)
    {
        var sw = Stopwatch.StartNew();
        string cs = BuildConnectionString(connection, databaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = queryText;
        cmd.CommandTimeout = timeoutSeconds;

        var result = new QueryResultDto();
        try
        {
            using var reader = await cmd.ExecuteReaderAsync();
            if (reader.HasRows)
            {
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    result.Columns.Add(reader.GetName(i));
                }

                int count = 0;
                while (await reader.ReadAsync())
                {
                    if (count >= maxRows)
                    {
                        result.IsTruncated = true;
                        break;
                    }

                    var row = new Dictionary<string, object?>();
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }
                    result.Rows.Add(row);
                    count++;
                }
                result.RowsAffected = count;
            }
            else
            {
                result.RowsAffected = reader.RecordsAffected;
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
        }

        sw.Stop();
        result.ExecutionDurationMs = sw.ElapsedMilliseconds;
        return result;
    }

    private static string QuoteMySqlTable(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return tableName;
        string clean = tableName.Replace("`", "").Trim();
        if (clean.Contains('.'))
        {
            var parts = clean.Split('.', 2);
            return $"`{parts[0]}`.`{parts[1]}`";
        }
        return $"`{clean}`";
    }

    public async Task<DataPageResultDto> GetTableDataAsync(SavedConnection connection, DataPageRequestDto request, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, request.DatabaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        var columns = await GetColumnsAsync(connection, request.DatabaseName, request.TableName, decryptedPassword, decryptedConnectionString);

        string quotedTable = QuoteMySqlTable(request.TableName);

        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = $"SELECT COUNT(*) FROM {quotedTable};";
        long totalRows = Convert.ToInt64(await countCmd.ExecuteScalarAsync());

        int offset = (request.Page - 1) * request.PageSize;
        string orderClause = !string.IsNullOrEmpty(request.SortColumn)
            ? $"ORDER BY `{request.SortColumn.Replace("`", "")}` {(request.SortAscending ? "ASC" : "DESC")}"
            : "";

        using var pageCmd = conn.CreateCommand();
        pageCmd.CommandText = $"SELECT * FROM {quotedTable} {orderClause} LIMIT {request.PageSize} OFFSET {offset};";

        var rows = new List<Dictionary<string, object?>>();
        using var reader = await pageCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }
            rows.Add(row);
        }

        return new DataPageResultDto
        {
            Columns = columns,
            Rows = rows,
            TotalRows = totalRows,
            Page = request.Page,
            PageSize = request.PageSize
        };
    }

    public async Task StreamTableRowsAsync(
        SavedConnection connection,
        string databaseName,
        string tableName,
        int batchSize,
        Func<List<Dictionary<string, object?>>, Task> onBatch,
        string decryptedPassword,
        string decryptedConnectionString,
        System.Threading.CancellationToken cancellationToken = default)
    {
        string cs = BuildConnectionString(connection, databaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync(cancellationToken);

        string quotedTable = QuoteMySqlTable(tableName);
        using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 0;
        cmd.CommandText = $"SELECT * FROM {quotedTable};";

        using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
        int fieldCount = reader.FieldCount;
        var fieldNames = new string[fieldCount];
        for (int i = 0; i < fieldCount; i++)
            fieldNames[i] = reader.GetName(i);

        var batch = new List<Dictionary<string, object?>>(batchSize);
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>(fieldCount);
            for (int i = 0; i < fieldCount; i++)
            {
                row[fieldNames[i]] = await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i);
            }
            batch.Add(row);

            if (batch.Count >= batchSize)
            {
                await onBatch(batch);
                batch = new List<Dictionary<string, object?>>(batchSize);
            }
        }

        if (batch.Count > 0)
            await onBatch(batch);
    }

    public async Task<int> InsertRowAsync(SavedConnection connection, RowMutationRequestDto request, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, request.DatabaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        var cols = new List<string>();
        var vals = new List<string>();
        using var cmd = conn.CreateCommand();

        int pIdx = 0;
        foreach (var kvp in request.Data)
        {
            cols.Add($"`{kvp.Key}`");
            string pName = $"@p{pIdx}";
            vals.Add(pName);
            cmd.Parameters.AddWithValue(pName, kvp.Value ?? DBNull.Value);
            pIdx++;
        }

        cmd.CommandText = $"INSERT INTO `{request.TableName}` ({string.Join(", ", cols)}) VALUES ({string.Join(", ", vals)});";
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<int> BulkInsertRowsAsync(SavedConnection connection, string databaseName, string tableName, List<string> columns, List<Dictionary<string, object?>> rows, string decryptedPassword, string decryptedConnectionString)
    {
        if (rows.Count == 0 || columns.Count == 0) return 0;

        string cs = BuildConnectionString(connection, databaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();

        string quotedTable = QuoteMySqlTable(tableName);
        string colList = string.Join(", ", columns.Select(c => $"`{c.Replace("`", "``")}`"));
        var paramPlaceholders = columns.Select((_, i) => $"@p{i}").ToList();
        string sql = $"INSERT INTO {quotedTable} ({colList}) VALUES ({string.Join(", ", paramPlaceholders)});";

        int totalInserted = 0;
        const int subBatchSize = 200;

        for (int offset = 0; offset < rows.Count; offset += subBatchSize)
        {
            using var batch = new MySqlBatch(conn, tx);
            int end = Math.Min(offset + subBatchSize, rows.Count);
            for (int r = offset; r < end; r++)
            {
                var row = rows[r];
                var batchCmd = new MySqlBatchCommand(sql);
                for (int c = 0; c < columns.Count; c++)
                {
                    row.TryGetValue(columns[c], out var val);
                    batchCmd.Parameters.AddWithValue(paramPlaceholders[c], val ?? DBNull.Value);
                }
                batch.BatchCommands.Add(batchCmd);
            }
            await batch.ExecuteNonQueryAsync();
            totalInserted += (end - offset);
        }

        await tx.CommitAsync();
        return totalInserted;
    }

    public async Task<int> UpdateRowAsync(SavedConnection connection, RowMutationRequestDto request, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, request.DatabaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        using var cmd = conn.CreateCommand();
        var setClauses = new List<string>();
        var whereClauses = new List<string>();

        int pIdx = 0;
        foreach (var kvp in request.Data)
        {
            if (request.PrimaryKey.ContainsKey(kvp.Key))
                continue;

            string pName = $"@p{pIdx}";
            setClauses.Add($"`{kvp.Key}` = {pName}");
            cmd.Parameters.AddWithValue(pName, kvp.Value ?? DBNull.Value);
            pIdx++;
        }

        if (setClauses.Count == 0)
            return 0;

        foreach (var kvp in request.PrimaryKey)
        {
            string pName = $"@pk{pIdx}";
            whereClauses.Add($"`{kvp.Key}` = {pName}");
            cmd.Parameters.AddWithValue(pName, kvp.Value ?? DBNull.Value);
            pIdx++;
        }

        cmd.CommandText = $"UPDATE `{request.TableName}` SET {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", whereClauses)};";
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<int> DeleteRowAsync(SavedConnection connection, RowMutationRequestDto request, string decryptedPassword, string decryptedConnectionString)
    {
        string cs = BuildConnectionString(connection, request.DatabaseName, decryptedPassword, decryptedConnectionString);
        using var conn = new MySqlConnection(cs);
        await conn.OpenAsync();

        using var cmd = conn.CreateCommand();
        var whereClauses = new List<string>();

        int pIdx = 0;
        foreach (var kvp in request.PrimaryKey)
        {
            string pName = $"@pk{pIdx}";
            whereClauses.Add($"`{kvp.Key}` = {pName}");
            cmd.Parameters.AddWithValue(pName, kvp.Value ?? DBNull.Value);
            pIdx++;
        }

        cmd.CommandText = $"DELETE FROM `{request.TableName}` WHERE {string.Join(" AND ", whereClauses)};";
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<StoredProcedureDto>> GetStoredProceduresAsync(SavedConnection connection, string databaseName, string decryptedPassword, string decryptedConnectionString)
    {
        return await Task.FromResult(new List<StoredProcedureDto>());
    }

    public async Task<List<TableRelationDto>> GetRelationsAsync(SavedConnection connection, string databaseName, string decryptedPassword, string decryptedConnectionString)
    {
        return await Task.FromResult(new List<TableRelationDto>());
    }
}
