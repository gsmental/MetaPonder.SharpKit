using MetaPonder.SharpKit.Extensions;
using System.Data;

namespace MetaPonder.SharpKit;

/// <summary>
/// Standard API response. Replaces JsonResponse from MetaPonderUtils.
/// Same JSON shape — your frontend won't need any changes.
///
/// JSON output:
///   { "success": true, "statusCode": 200, "data": [...], "message": "ok" }
/// </summary>
public class ApiResponse
{
    public bool success { get; set; } = true;
    public int statusCode { get; set; } = 200;
    public object? data { get; set; }
    public string message { get; set; } = "ok";


    // ─── Factory methods (cleaner than setting properties manually) ───

    public static ApiResponse Ok(DataTable dt)
    {
        if (dt == null || dt.Rows.Count == 0)
            return NoData();

        return new ApiResponse { data = dt.ToDynamic() };
    }

    public static ApiResponse Ok(object? data)
    {
        if (data == null)
            return NoData();

        return new ApiResponse { data = data };
    }

    /// <summary>
    /// Success with a custom message (insert/update/delete).
    /// The text is also kept in "data", where older frontends read it from.
    /// </summary>
    public static ApiResponse OkMessage(string message)
        => new() { data = message, message = message };

    public static ApiResponse NoData(string message = "No Record Found")
    {
        return new ApiResponse
        {
            success = false,
            statusCode = 404,
            data = null,
            message = message
        };
    }

    public static ApiResponse Fail(string error, int code = 500)
    {
        return new ApiResponse
        {
            success = false,
            statusCode = code,
            data = null,
            message = error
        };
    }

    public static ApiResponse BadRequest(string error)
        => Fail(error, 400);
}


/// <summary>
/// Strongly-typed API response.
/// </summary>
public class ApiResponse<T>
{
    public bool success { get; set; } = true;
    public int statusCode { get; set; } = 200;
    public T? data { get; set; }
    public string message { get; set; } = "ok";

    public static ApiResponse<T> Ok(T? data)
    {
        if (data == null)
            return new ApiResponse<T>
            {
                success = false,
                statusCode = 404,
                data = default,
                message = "No Record Found"
            };

        return new ApiResponse<T> { data = data };
    }

    public static ApiResponse<T> Fail(string error, int code = 500)
    {
        return new ApiResponse<T>
        {
            success = false,
            statusCode = code,
            data = default,
            message = error
        };
    }
}
