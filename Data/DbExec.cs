using Dapper;
using MetaPonder.SharpKit.Logging;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System.Data;
using System.Runtime.CompilerServices;

namespace MetaPonder.SharpKit.Data;

/// <summary>
/// One-stop SQL Server execution. Stores connection string, provides
/// every return type through one class. Replaces SqlServerDb + all DLL classes.
///
/// USAGE:
///   var db = new DbExec("your_connection_string");
///   // or register once:  DbExec.Default = new DbExec(connStr);
///   // then use:           DbExec.Default.Table("usp_GetStudents", new { InstId = 5 });
/// </summary>
public class DbExec
{
    private readonly string _connStr;

    /// <summary>Connection string used by this instance (read-only, for internal helpers).</summary>
    public string ConnectionString => _connStr;

    // ─── Static default instances (set once in Program.cs) ───
    public static DbExec Default { get; set; } = null!;

    public DbExec(string connectionString)
    {
        _connStr = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    private SqlConnection Open()
    {
        var con = new SqlConnection(_connStr);
        con.Open();
        return con;
    }


    // ═══════════════════════════════════════════════════════════
    //  CORE METHODS — Cover every return type
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Execute SP → DataTable (your most common pattern).
    /// Replaces: ExecDataTable, ExecIDataReader + dt.Load
    /// </summary>
    public DataTable Table(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        using var reader = con.ExecuteReader(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }

    /// <summary>
    /// Execute SP → DataSet (multiple result sets).
    /// Replaces: ExecDataSet, ConvertDataReaderToDataSet
    /// </summary>
    public DataSet DataSet(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        using var reader = con.ExecuteReader(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
        var ds = new System.Data.DataSet();
        int i = 0;
        while (!reader.IsClosed)
        {
            var dt = new DataTable("Table" + i);
            dt.Load(reader);
            ds.Tables.Add(dt);
            i++;
        }
        return ds;
    }

    /// <summary>
    /// Execute SP → List&lt;T&gt; (Dapper auto-maps to your class).
    /// </summary>
    public List<T> List<T>(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return con.Query<T>(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout).ToList();
    }

    /// <summary>
    /// Execute SP → single T or default.
    /// Replaces: ExecInt, ExecString, ExecBool, ExecDateTime, ExecInt64 — ALL of them.
    /// </summary>
    public T? Scalar<T>(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return con.ExecuteScalar<T>(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }

    /// <summary>
    /// Execute SP → first row as T, or default.
    /// </summary>
    public T? Single<T>(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return con.QueryFirstOrDefault<T>(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }

    /// <summary>
    /// Execute SP → dynamic list (like ExecDynamic).
    /// </summary>
    public IEnumerable<dynamic> Dynamic(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return con.Query(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }

    /// <summary>
    /// Execute SP with no return value (INSERT/UPDATE/DELETE).
    /// Returns rows affected.
    /// </summary>
    public int Exec(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return con.Execute(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }

    /// <summary>
    /// Execute raw SQL text (not SP).
    /// </summary>
    public DataTable RawSql(string sql, object? param = null, int timeout = 30)
    {
        using var con = Open();
        using var reader = con.ExecuteReader(sql, param, commandType: CommandType.Text, commandTimeout: timeout);
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }


    // ═══════════════════════════════════════════════════════════
    //  ASYNC VERSIONS
    // ═══════════════════════════════════════════════════════════

    public async Task<DataTable> TableAsync(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        using var reader = await con.ExecuteReaderAsync(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }

    public async Task<List<T>> ListAsync<T>(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        var result = await con.QueryAsync<T>(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
        return result.ToList();
    }

    public async Task<T?> ScalarAsync<T>(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return await con.ExecuteScalarAsync<T>(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }

    public async Task<int> ExecAsync(string sp, object? param = null, int timeout = 30)
    {
        using var con = Open();
        return await con.ExecuteAsync(sp, param, commandType: CommandType.StoredProcedure, commandTimeout: timeout);
    }


    // ═══════════════════════════════════════════════════════════
    //  WITH DataTable PARAMETER (TVP)
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Execute SP that takes a DataTable as a Table-Valued Parameter.
    /// </summary>
    public DataTable TableWithTvp(string sp, string tvpParamName, DataTable tvpData,
        string tvpTypeName, object? otherParams = null, int timeout = 30)
    {
        using var con = Open();
        using var cmd = new SqlCommand(sp, con) { CommandType = CommandType.StoredProcedure, CommandTimeout = timeout };

        var tvp = cmd.Parameters.AddWithValue(tvpParamName, tvpData);
        tvp.SqlDbType = SqlDbType.Structured;
        tvp.TypeName = tvpTypeName;

        if (otherParams != null)
        {
            foreach (var prop in otherParams.GetType().GetProperties())
                cmd.Parameters.AddWithValue("@" + prop.Name, prop.GetValue(otherParams) ?? DBNull.Value);
        }

        using var reader = cmd.ExecuteReader();
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }


    // ═══════════════════════════════════════════════════════════
    //  SAFE WRAPPERS — DB call + JsonResponse in ONE line
    //  These replace your entire BLL layer.
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Execute SP → DataTable → ApiResponse. One line = entire BLL+DLL method.
    /// AUTO-LOGS errors to DB with SP name and parameters.
    /// </summary>
    public ApiResponse SafeTable(string sp, object? param = null, int timeout = 30,
        int? userId = null, string? controller = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            var result = Table(sp, param, timeout);
            return ApiResponse.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: callerMethod,
                spName: sp,
                inputParams: SerializeParam(param),
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Execute SP → List&lt;T&gt; → ApiResponse&lt;T&gt;. AUTO-LOGS errors.
    /// </summary>
    public ApiResponse<List<T>> SafeList<T>(string sp, object? param = null, int timeout = 30,
        int? userId = null, string? controller = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0) where T : class
    {
        try
        {
            var result = List<T>(sp, param, timeout);
            return ApiResponse<List<T>>.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: callerMethod,
                spName: sp,
                inputParams: SerializeParam(param),
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse<List<T>>.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Execute SP (no return) → ApiResponse with success message. AUTO-LOGS errors.
    /// </summary>
    public ApiResponse SafeExec(string sp, object? param = null, string msg = "Success", int timeout = 30,
        int? userId = null, string? controller = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            Exec(sp, param, timeout);
            return ApiResponse.Ok(msg);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: callerMethod,
                spName: sp,
                inputParams: SerializeParam(param),
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(ex.Message);
        }
    }

    // ─── Serialize params for logging (private helper) ───
    private static string? SerializeParam(object? param)
    {
        if (param == null) return null;
        try { return JsonConvert.SerializeObject(param); }
        catch { return param.ToString(); }
    }
}
