using System.Data;
using Microsoft.Data.SqlClient;
using MetaPonder.SharpKit.Logging;
using MetaPonder.SharpKit.Security;

namespace MetaPonder.SharpKit.Data;

/// <summary>
/// High-performance bulk insert using SqlBulkCopy (10-50x faster than row-by-row).
///
/// SETUP: Uses DbExec.Default connection string. No separate setup needed.
///
/// BASIC USAGE:
///   BulkInsertHelper.Insert(dataTable, "tbl_Student");
///
/// SELECT COLUMNS (insert only specific columns):
///   BulkInsertHelper.Insert(dt, "tbl_Student", columns: "RollNo", "Name", "BrId");
///
/// MAP COLUMNS (DataTable column name → DB column name):
///   BulkInsertHelper.Insert(dt, "tbl_Student", map: new Dictionary&lt;string, string&gt;
///   {
///       { "Student Name", "Name" },
///       { "Roll No.", "RollNo" }
///   });
///
/// EXCLUDE COLUMNS:
///   BulkInsertHelper.Insert(dt, "tbl_Student", exclude: "Id", "CreatedAt");
///
/// FLUENT BUILDER:
///   BulkInsertHelper.For("tbl_Student")
///       .Column("RollNo")
///       .Column("StudentName", toDbColumn: "Name")
///       .BatchSize(1000)
///       .WithTransaction()
///       .Insert(dt);
/// </summary>
public static class BulkInsertHelper
{
    private static string GetConnectionString()
    {
        if (DbExec.Default == null)
            throw new InvalidOperationException("DbExec.Default is not initialized. Set it in Program.cs first.");
        return DbExec.Default.ConnectionString;
    }

    // ═══════════════════════════════════════════════════════════
    //  INSERT — DataTable
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Bulk insert all columns from DataTable into SQL table.
    /// </summary>
    public static BulkResult Insert(DataTable data, string tableName,
        int batchSize = 1000, int timeoutSeconds = 120, bool useTransaction = true)
    {
        return InsertInternal(data, tableName, null, null, null, batchSize, timeoutSeconds, useTransaction);
    }

    /// <summary>
    /// Bulk insert only specified columns from DataTable.
    /// </summary>
    /// <param name="data">Source DataTable</param>
    /// <param name="tableName">Target SQL table name</param>
    /// <param name="columns">Column names to insert (must exist in both DataTable and SQL table)</param>
    public static BulkResult Insert(DataTable data, string tableName, params string[] columns)
    {
        return InsertInternal(data, tableName, columns, null, null, 1000, 120, true);
    }

    /// <summary>
    /// Bulk insert with column name mapping (DataTable column → DB column).
    /// </summary>
    /// <param name="data">Source DataTable</param>
    /// <param name="tableName">Target SQL table name</param>
    /// <param name="map">Dictionary: key = DataTable column name, value = DB column name</param>
    public static BulkResult Insert(DataTable data, string tableName, Dictionary<string, string> map,
        int batchSize = 1000, int timeoutSeconds = 120, bool useTransaction = true)
    {
        return InsertInternal(data, tableName, null, map, null, batchSize, timeoutSeconds, useTransaction);
    }

    /// <summary>
    /// Bulk insert all columns EXCEPT the specified ones.
    /// </summary>
    /// <param name="data">Source DataTable</param>
    /// <param name="tableName">Target SQL table name</param>
    /// <param name="exclude">Column names to exclude</param>
    public static BulkResult InsertExclude(DataTable data, string tableName, params string[] exclude)
    {
        return InsertInternal(data, tableName, null, null, exclude, 1000, 120, true);
    }

    // ═══════════════════════════════════════════════════════════
    //  INSERT — List<T>
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Bulk insert from List&lt;T&gt; (auto-converts to DataTable).
    /// </summary>
    public static BulkResult Insert<T>(List<T> list, string tableName,
        int batchSize = 1000, int timeoutSeconds = 120, bool useTransaction = true)
    {
        var dt = ListToDataTable(list);
        return InsertInternal(dt, tableName, null, null, null, batchSize, timeoutSeconds, useTransaction);
    }

    /// <summary>
    /// Bulk insert from List&lt;T&gt; with specific columns only.
    /// </summary>
    public static BulkResult Insert<T>(List<T> list, string tableName, params string[] columns)
    {
        var dt = ListToDataTable(list);
        return InsertInternal(dt, tableName, columns, null, null, 1000, 120, true);
    }

    /// <summary>
    /// Bulk insert from List&lt;T&gt; with column mapping.
    /// </summary>
    public static BulkResult Insert<T>(List<T> list, string tableName, Dictionary<string, string> map,
        int batchSize = 1000, int timeoutSeconds = 120, bool useTransaction = true)
    {
        var dt = ListToDataTable(list);
        return InsertInternal(dt, tableName, null, map, null, batchSize, timeoutSeconds, useTransaction);
    }

    // ═══════════════════════════════════════════════════════════
    //  INSERT WITH STORED PROCEDURE (TVP)
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Bulk insert using Table-Valued Parameter with a Stored Procedure.
    /// </summary>
    /// <param name="data">Source DataTable</param>
    /// <param name="spName">Stored procedure name (e.g., "usp_BulkInsertStudents")</param>
    /// <param name="tvpName">SQL Table Type name (e.g., "StudentTableType")</param>
    /// <param name="tvpParamName">SP parameter name (default: "@Data")</param>
    public static BulkResult InsertWithSP(DataTable data, string spName, string tvpName,
        string tvpParamName = "@Data")
    {
        try
        {
            if (data == null || data.Rows.Count == 0)
                return BulkResult.Fail("No data to insert.");

            using var conn = new SqlConnection(GetConnectionString());
            conn.Open();

            using var cmd = new SqlCommand(spName, conn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = 120;

            var param = cmd.Parameters.AddWithValue(tvpParamName, data);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = tvpName;

            var rowsAffected = cmd.ExecuteNonQuery();

            AuditLogger.Log("BULK_INSERT_TVP", spName,
                $"Inserted {data.Rows.Count} rows via TVP '{tvpName}'");

            return BulkResult.Ok(data.Rows.Count, rowsAffected);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BulkInsertHelper", action: "InsertWithSP");
            return BulkResult.Fail($"TVP insert failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Bulk insert List&lt;T&gt; using Table-Valued Parameter with a Stored Procedure.
    /// </summary>
    public static BulkResult InsertWithSP<T>(List<T> list, string spName, string tvpName,
        string tvpParamName = "@Data")
    {
        var dt = ListToDataTable(list);
        return InsertWithSP(dt, spName, tvpName, tvpParamName);
    }

    /// <summary>
    /// Bulk insert using TVP with additional parameters alongside the table data.
    ///
    /// USAGE:
    ///   BulkInsertHelper.InsertWithSP(dt, "usp_BulkInsertStudents", "StudentTableType",
    ///       otherParams: new { InstId = 5, SessionId = 2026, CreatedBy = "Admin" });
    ///
    ///   // With custom TVP param name:
    ///   BulkInsertHelper.InsertWithSP(dt, "usp_ImportMarks", "MarksTableType",
    ///       tvpParamName: "@MarksData",
    ///       otherParams: new { ExamId = 101, ClassId = 3 });
    /// </summary>
    /// <param name="data">Source DataTable</param>
    /// <param name="spName">Stored procedure name</param>
    /// <param name="tvpName">SQL Table Type name</param>
    /// <param name="tvpParamName">SP parameter name for TVP (default: "@Data")</param>
    /// <param name="otherParams">Additional SP parameters as anonymous object (e.g., new { InstId = 5 })</param>
    /// <param name="timeoutSeconds">Command timeout (default 120)</param>
    public static BulkResult InsertWithSP(DataTable data, string spName, string tvpName,
        string tvpParamName = "@Data", object? otherParams = null, int timeoutSeconds = 120)
    {
        try
        {
            if (data == null || data.Rows.Count == 0)
                return BulkResult.Fail("No data to insert.");

            using var conn = new SqlConnection(GetConnectionString());
            conn.Open();

            using var cmd = new SqlCommand(spName, conn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = timeoutSeconds;

            // Add TVP parameter
            var param = cmd.Parameters.AddWithValue(tvpParamName, data);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = tvpName;

            // Add other parameters
            if (otherParams != null)
            {
                foreach (var prop in otherParams.GetType().GetProperties())
                {
                    var paramName = prop.Name.StartsWith("@") ? prop.Name : "@" + prop.Name;
                    cmd.Parameters.AddWithValue(paramName, prop.GetValue(otherParams) ?? DBNull.Value);
                }
            }

            var rowsAffected = cmd.ExecuteNonQuery();

            var paramInfo = otherParams != null
                ? $" with params: {string.Join(", ", otherParams.GetType().GetProperties().Select(p => $"{p.Name}={p.GetValue(otherParams)}"))}"
                : "";

            AuditLogger.Log("BULK_INSERT_TVP", spName,
                $"Inserted {data.Rows.Count} rows via TVP '{tvpName}'{paramInfo}");

            return BulkResult.Ok(data.Rows.Count, rowsAffected);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BulkInsertHelper", action: "InsertWithSP");
            return BulkResult.Fail($"TVP insert failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Bulk insert List&lt;T&gt; using TVP with additional parameters.
    /// </summary>
    public static BulkResult InsertWithSP<T>(List<T> list, string spName, string tvpName,
        string tvpParamName = "@Data", object? otherParams = null, int timeoutSeconds = 120)
    {
        var dt = ListToDataTable(list);
        return InsertWithSP(dt, spName, tvpName, tvpParamName, otherParams, timeoutSeconds);
    }

    // ═══════════════════════════════════════════════════════════
    //  FLUENT BUILDER
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Start fluent bulk insert builder.
    /// </summary>
    /// <param name="tableName">Target SQL table name</param>
    public static BulkInsertBuilder For(string tableName) => new(tableName);

    // ═══════════════════════════════════════════════════════════
    //  INTERNAL
    // ═══════════════════════════════════════════════════════════

    internal static BulkResult InsertInternal(DataTable data, string tableName,
        string[]? columns, Dictionary<string, string>? map, string[]? exclude,
        int batchSize, int timeoutSeconds, bool useTransaction)
    {
        try
        {
            if (data == null || data.Rows.Count == 0)
                return BulkResult.Fail("No data to insert.");

            if (string.IsNullOrWhiteSpace(tableName))
                return BulkResult.Fail("Table name is required.");

            var connStr = GetConnectionString();

            using var conn = new SqlConnection(connStr);
            conn.Open();

            SqlTransaction? transaction = null;
            if (useTransaction)
                transaction = conn.BeginTransaction();

            try
            {
                using var bulkCopy = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, transaction);
                bulkCopy.DestinationTableName = tableName;
                bulkCopy.BatchSize = batchSize;
                bulkCopy.BulkCopyTimeout = timeoutSeconds;
                bulkCopy.EnableStreaming = true;

                // ── Build column mappings ──
                if (map != null && map.Count > 0)
                {
                    // Explicit mapping: DataTable col → DB col
                    foreach (var kvp in map)
                        bulkCopy.ColumnMappings.Add(kvp.Key, kvp.Value);
                }
                else if (columns != null && columns.Length > 0)
                {
                    // Select specific columns (same name in both)
                    foreach (var col in columns)
                        bulkCopy.ColumnMappings.Add(col, col);
                }
                else if (exclude != null && exclude.Length > 0)
                {
                    // All columns EXCEPT excluded ones
                    var excludeSet = new HashSet<string>(exclude, StringComparer.OrdinalIgnoreCase);
                    foreach (DataColumn col in data.Columns)
                    {
                        if (!excludeSet.Contains(col.ColumnName))
                            bulkCopy.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    }
                }
                else
                {
                    // All columns — map by name
                    foreach (DataColumn col in data.Columns)
                        bulkCopy.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                }

                bulkCopy.WriteToServer(data);

                transaction?.Commit();

                AuditLogger.Log("BULK_INSERT", tableName,
                    $"Inserted {data.Rows.Count} rows into {tableName}");

                return BulkResult.Ok(data.Rows.Count);
            }
            catch
            {
                transaction?.Rollback();
                throw;
            }
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex, controller: "BulkInsertHelper", action: "Insert");
            return BulkResult.Fail($"Bulk insert failed: {ex.Message}");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  HELPER: List<T> → DataTable
    // ═══════════════════════════════════════════════════════════

    private static DataTable ListToDataTable<T>(List<T> list)
    {
        var dt = new DataTable();
        var props = typeof(T).GetProperties()
            .Where(p => p.CanRead && IsSimpleType(p.PropertyType))
            .ToArray();

        foreach (var prop in props)
        {
            var colType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            dt.Columns.Add(prop.Name, colType);
        }

        foreach (var item in list)
        {
            var row = dt.NewRow();
            foreach (var prop in props)
            {
                var val = prop.GetValue(item);
                row[prop.Name] = val ?? DBNull.Value;
            }
            dt.Rows.Add(row);
        }

        return dt;
    }

    private static bool IsSimpleType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type == typeof(string) || type == typeof(decimal)
            || type == typeof(DateTime) || type == typeof(Guid) || type == typeof(byte[])
            || type == typeof(TimeSpan) || type == typeof(DateTimeOffset);
    }
}

// ═══════════════════════════════════════════════════════════
//  RESULT CLASS
// ═══════════════════════════════════════════════════════════

/// <summary>
/// Result of a bulk insert operation.
/// </summary>
public class BulkResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public int RowsSent { get; set; }
    public int RowsAffected { get; set; }

    public static BulkResult Ok(int rowsSent, int rowsAffected = 0)
        => new() { Success = true, Message = $"{rowsSent} rows inserted successfully.", RowsSent = rowsSent, RowsAffected = rowsAffected > 0 ? rowsAffected : rowsSent };

    public static BulkResult Fail(string message)
        => new() { Success = false, Message = message };
}

// ═══════════════════════════════════════════════════════════
//  FLUENT BUILDER
// ═══════════════════════════════════════════════════════════

/// <summary>
/// Fluent builder for complex bulk insert scenarios.
///
/// USAGE:
///   BulkInsertHelper.For("tbl_Student")
///       .Column("RollNo")
///       .Column("StudentName", toDbColumn: "Name")
///       .Column("BrId")
///       .BatchSize(1000)
///       .WithTransaction()
///       .Insert(dataTable);
/// </summary>
public class BulkInsertBuilder
{
    private readonly string _tableName;
    private readonly Dictionary<string, string> _columnMap = new();
    private int _batchSize = 1000;
    private int _timeout = 120;
    private bool _useTransaction = true;

    internal BulkInsertBuilder(string tableName)
    {
        _tableName = tableName;
    }

    /// <summary>Add a column (same name in DataTable and DB).</summary>
    public BulkInsertBuilder Column(string name)
    {
        _columnMap[name] = name;
        return this;
    }

    /// <summary>Add a column with mapping (DataTable name → DB column name).</summary>
    public BulkInsertBuilder Column(string fromDataTableColumn, string toDbColumn)
    {
        _columnMap[fromDataTableColumn] = toDbColumn;
        return this;
    }

    /// <summary>Set batch size (default 1000).</summary>
    public BulkInsertBuilder BatchSize(int size)
    {
        _batchSize = size;
        return this;
    }

    /// <summary>Set timeout in seconds (default 120).</summary>
    public BulkInsertBuilder Timeout(int seconds)
    {
        _timeout = seconds;
        return this;
    }

    /// <summary>Use transaction (default true). Set false for very large imports.</summary>
    public BulkInsertBuilder WithTransaction(bool use = true)
    {
        _useTransaction = use;
        return this;
    }

    /// <summary>Execute bulk insert from DataTable.</summary>
    public BulkResult Insert(DataTable data)
    {
        var map = _columnMap.Count > 0 ? _columnMap : null;
        return BulkInsertHelper.InsertInternal(data, _tableName, null, map, null, _batchSize, _timeout, _useTransaction);
    }

    /// <summary>Execute bulk insert from List&lt;T&gt;.</summary>
    public BulkResult Insert<T>(List<T> list)
    {
        var dt = ListToDataTableFiltered(list);
        var map = _columnMap.Count > 0 ? _columnMap : null;
        return BulkInsertHelper.InsertInternal(dt, _tableName, null, map, null, _batchSize, _timeout, _useTransaction);
    }

    private DataTable ListToDataTableFiltered<T>(List<T> list)
    {
        var dt = new DataTable();
        var allProps = typeof(T).GetProperties().Where(p => p.CanRead).ToArray();

        // If columns specified, only include those properties
        var propNames = _columnMap.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var props = propNames.Count > 0
            ? allProps.Where(p => propNames.Contains(p.Name)).ToArray()
            : allProps;

        foreach (var prop in props)
        {
            var colType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            dt.Columns.Add(prop.Name, colType);
        }

        foreach (var item in list)
        {
            var row = dt.NewRow();
            foreach (var prop in props)
            {
                var val = prop.GetValue(item);
                row[prop.Name] = val ?? DBNull.Value;
            }
            dt.Rows.Add(row);
        }

        return dt;
    }
}
