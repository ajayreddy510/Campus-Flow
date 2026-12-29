using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Core;

/// <summary>An expected failure whose message is safe to show to the user.</summary>
public class ApiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
    public static ApiException BadRequest(string m) => new(400, m);
    public static ApiException Forbidden(string m) => new(403, m);
    public static ApiException NotFound(string what) => new(404, $"{what} was not found.");
    public static ApiException Conflict(string m) => new(409, m);
}

public class ApiExceptionHandler(ILogger<ApiExceptionHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        var (status, message) = ex switch
        {
            ApiException a => (a.Status, a.Message),
            DbUpdateException => (409, "That conflicts with an existing record. Refresh and try again."),
            BadHttpRequestException b => (b.StatusCode, "The request could not be read."),
            _ => (500, "Something went wrong on the server. Please try again.")
        };
        if (ex is not ApiException) log.LogError(ex, "Unhandled error on {Method} {Path}", http.Request.Method, http.Request.Path);
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = message }, ct);
        return true;
    }
}
