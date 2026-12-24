using MetaPonder.SharpKit.Logging;
using System.Runtime.CompilerServices;

namespace MetaPonder.SharpKit.Data;

/// <summary>
/// Universal try-catch wrapper. Kills ALL boilerplate try-catch blocks.
/// NOW WITH AUTO ERROR LOGGING — every error goes to DB automatically.
///
/// BEFORE (8 lines per method × 100 methods = 800 lines):
///   try { var obj = dll.Method(x); return getResponse(obj); }
///   catch (Exception ex) { return ErrorResponse(ex.Message); }
///
/// AFTER (1 line):
///   Safe.Run(() => dll.Method(x));
/// </summary>
public static class Safe
{
    // ─── DataTable → ApiResponse ───
    public static ApiResponse Run(
        Func<System.Data.DataTable> action,
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            var result = action();
            return ApiResponse.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(DbErrors.ClientMessage(ex));
        }
    }

    // ─── Any object → ApiResponse ───
    public static ApiResponse Run(
        Func<object> action,
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            var result = action();
            return ApiResponse.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(DbErrors.ClientMessage(ex));
        }
    }

    // ─── Typed → ApiResponse<T> ───
    public static ApiResponse<T> Run<T>(
        Func<T> action,
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0) where T : class
    {
        try
        {
            var result = action();
            return ApiResponse<T>.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse<T>.Fail(DbErrors.ClientMessage(ex));
        }
    }

    // ─── Void (Insert/Update/Delete) → ApiResponse ───
    public static ApiResponse RunVoid(
        Action action,
        string successMsg = "Success",
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            action();
            return ApiResponse.OkMessage(successMsg);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(DbErrors.ClientMessage(ex));
        }
    }

    // ─── Async DataTable ───
    public static async Task<ApiResponse> RunAsync(
        Func<Task<System.Data.DataTable>> action,
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0)
    {
        try
        {
            var result = await action();
            return ApiResponse.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse.Fail(DbErrors.ClientMessage(ex));
        }
    }

    // ─── Async Typed ───
    public static async Task<ApiResponse<T>> RunAsync<T>(
        Func<Task<T>> action,
        int? userId = null,
        string? controller = null,
        string? actionName = null,
        [CallerMemberName] string? callerMethod = null,
        [CallerFilePath] string? callerFile = null,
        [CallerLineNumber] int callerLine = 0) where T : class
    {
        try
        {
            var result = await action();
            return ApiResponse<T>.Ok(result);
        }
        catch (Exception ex)
        {
            ErrorLogger.Log(ex,
                userId: userId,
                controller: controller,
                action: actionName,
                callerMethod: callerMethod,
                callerFile: callerFile,
                callerLine: callerLine);
            return ApiResponse<T>.Fail(DbErrors.ClientMessage(ex));
        }
    }
}
