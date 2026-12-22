using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Infrastructure.DbProviders;

/// <summary>
/// Ephemeral in-memory SQLite federation engine used by the Cross-Database Bridge
/// to execute full ANSI SQL JOINs, aggregations, filters, and sorting across ANY two heterogeneous database engines.
/// </summary>
public class SqliteMemoryFederatedExecutor : IFederatedQueryExecutor
{
    public async Task<QueryResultDto> ExecuteFederatedSqlAsync(List<FederatedDataset> datasets, string rewrittenSql, int maxRows)
    {
        var sw = Stopwatch.StartNew();
        var result = new QueryResultDto { Success = true };

        using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();

        try
        {
            // 1. Stage each remote dataset into a fast in-memory table inside a transaction
            foreach (var ds in datasets)
            {
                var rawColNames = ds.Columns.Count > 0
                    ? ds.Columns.Select(c => c.ColumnName).ToList()
                    : (ds.Rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
                if (rawColNames.Count == 0) rawColNames.Add("_empty");

                // Deduplicate column names case-insensitively so SQLite staging never collides across Oracle/MSSQL/Mongo schemas
                var colNames = new List<string>();
                var seenCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var cn in rawColNames)
                {
                    if (seenCols.Add(cn))
                        colNames.Add(cn);
                }

                var colTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in ds.Columns)
                {
                    string dt = (c.DataType ?? "").ToLowerInvariant();
                    if (dt.Contains("int") || dt.Contains("bool") || dt == "bit")
                        colTypes[c.ColumnName] = "INTEGER";
                    else if (dt.Contains("real") || dt.Contains("float") || dt.Contains("double") || dt.Contains("dec") || dt.Contains("num") || dt.Contains("money"))
                        colTypes[c.ColumnName] = "REAL";
                    else
                        colTypes[c.ColumnName] = "TEXT";
                }

                string safeTable = QuoteSqlite(ds.AliasTableName);
                string colDefs = string.Join(", ", colNames.Select(cn =>
                    $"{QuoteSqlite(cn)} {(colTypes.TryGetValue(cn, out var t) ? t : "TEXT")}"));

                using (var createCmd = conn.CreateCommand())
                {
                    createCmd.CommandText = $"CREATE TABLE {safeTable} ({colDefs});";
                    await createCmd.ExecuteNonQueryAsync();
                }

                if (ds.Rows.Count > 0)
                {
                    using var tx = conn.BeginTransaction();
                    using var insertCmd = conn.CreateCommand();
                    insertCmd.Transaction = tx;

                    var paramNames = colNames.Select((_, i) => $"@p{i}").ToList();
                    insertCmd.CommandText = $"INSERT INTO {safeTable} ({string.Join(", ", colNames.Select(QuoteSqlite))}) VALUES ({string.Join(", ", paramNames)});";

                    var parameters = paramNames.Select(p =>
                    {
                        var prm = insertCmd.CreateParameter();
                        prm.ParameterName = p;
                        insertCmd.Parameters.Add(prm);
                        return prm;
                    }).ToList();

                    foreach (var row in ds.Rows)
                    {
                        for (int i = 0; i < colNames.Count; i++)
                        {
                            row.TryGetValue(colNames[i], out var val);
                            parameters[i].Value = NormalizeForSqlite(val, colTypes.TryGetValue(colNames[i], out var ct) ? ct : "TEXT");
                        }
                        await insertCmd.ExecuteNonQueryAsync();
                    }
                    tx.Commit();
                }
            }

            // 2. Execute the federated SQL across all staged heterogeneous tables
            using var queryCmd = conn.CreateCommand();
            queryCmd.CommandText = rewrittenSql;
            queryCmd.CommandTimeout = 30;

            using var reader = await queryCmd.ExecuteReaderAsync();
            if (reader.FieldCount > 0)
            {
                var uniqueNames = new List<string>();
                var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    string rawName = reader.GetName(i);
                    if (seen.TryGetValue(rawName, out int idx))
                    {
                        seen[rawName] = idx + 1;
                        uniqueNames.Add($"{rawName}_{idx + 1}");
                    }
                    else
                    {
                        seen[rawName] = 1;
                        uniqueNames.Add(rawName);
                    }
                }

                result.Columns = uniqueNames;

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
                        row[uniqueNames[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }
                    result.Rows.Add(row);
                    count++;
                }
                result.RowsAffected = count;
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

    private static string QuoteSqlite(string ident) => $"\"{ident.Replace("\"", "\"\"")}\"";

    private static object NormalizeForSqlite(object? val, string sqliteType)
    {
        if (val == null || val is DBNull) return DBNull.Value;
        if (val is bool b) return b ? 1 : 0;
        if (val is byte[] bytes) return Convert.ToBase64String(bytes);
        if (val is DateTime dt) return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        if (val is DateTimeOffset dto) return dto.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        if (val is Guid g) return g.ToString();

        if (sqliteType == "INTEGER")
        {
            if (val is int or long or short or byte) return val;
            if (long.TryParse(val.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out long l)) return l;
        }
        else if (sqliteType == "REAL")
        {
            if (val is double or float or decimal) return Convert.ToDouble(val, CultureInfo.InvariantCulture);
            if (double.TryParse(val.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double d)) return d;
        }

        return val.ToString() ?? string.Empty;
    }
}
