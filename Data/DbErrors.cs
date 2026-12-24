using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace MetaPonder.SharpKit.Data;

/// <summary>
/// Decides which error text SafeTable / SafeList / SafeExec / Safe.Run send to the client.
/// The full error is always written to the error log.
///
/// Messages your stored procedures raise on purpose (RAISERROR / THROW) are still returned.
/// Other database errors, which reveal table, column and server names, become GenericMessage.
/// </summary>
public static class DbErrors
{
    /// <summary>Return raw database errors to the client. Development only.</summary>
    public static bool ExposeDetails { get; set; }

    /// <summary>Text returned in place of a raw database error.</summary>
    public static string GenericMessage { get; set; } = "A database error occurred. Please try again later.";

    // SQL Server reserves 50000 and above for RAISERROR / THROW
    private const int FirstUserErrorNumber = 50000;

    /// <summary>Get the text that is safe to return to the client.</summary>
    public static string ClientMessage(Exception ex)
    {
        if (ExposeDetails) return ex.Message;

        for (Exception? current = ex; current != null; current = current.InnerException)
        {
            if (current is SqlException sql)
                return ClientMessage(sql.Errors.Cast<SqlError>().Select(e => (e.Number, e.Message)));
            if (current is DbException)
                return GenericMessage;
        }
        return ex.Message;
    }

    private static string ClientMessage(IEnumerable<(int Number, string Message)> errors)
    {
        var raised = errors.Where(e => e.Number >= FirstUserErrorNumber).Select(e => e.Message).ToList();
        return raised.Count > 0 ? string.Join(Environment.NewLine, raised) : GenericMessage;
    }
}
