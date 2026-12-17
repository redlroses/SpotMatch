using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpotMatch.Media;

namespace SpotMatch.Api.Common;

/// <summary>
/// Maps unhandled exceptions and concurrency conflicts to RFC 9457 ProblemDetails responses.
/// </summary>
public sealed class GlobalExceptionHandler(
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (statusCode, title, detail, code) = exception switch
        {
            DbUpdateConcurrencyException => (
                StatusCodes.Status409Conflict,
                "Concurrency conflict",
                "The resource was modified by another request. Reload and retry.",
                "concurrency.conflict"),
            BadHttpRequestException badRequest => (
                StatusCodes.Status400BadRequest,
                "Bad request",
                badRequest.Message,
                "request.invalid"),
            InvalidImageException invalidImage => (
                StatusCodes.Status400BadRequest,
                "Invalid image",
                invalidImage.Message,
                "media.invalid"),
            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal server error",
                environment.IsDevelopment() ? exception.Message : "An unexpected error occurred.",
                "server.error")
        };

        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = statusCode;

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Extensions = { ["code"] = code }
        };

        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}
