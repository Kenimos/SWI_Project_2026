using System.Data.Common;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace ParkingReservation.Api.Services;

public sealed class DatabaseFailureLoggingMiddleware(
    RequestDelegate next,
    ILogger<DatabaseFailureLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DbUpdateException exception) when (exception.InnerException is DbException databaseException)
        {
            logger.LogError(
                "Database write failure during {HttpMethod} {Operation} ({ExceptionType}).",
                context.Request.Method,
                OperationOf(context),
                databaseException.GetType().Name);
            throw;
        }
        catch (DbException exception)
        {
            logger.LogError(
                "Database failure during {HttpMethod} {Operation} ({ExceptionType}).",
                context.Request.Method,
                OperationOf(context),
                exception.GetType().Name);
            throw;
        }
    }

    /// <summary>
    /// The operation that failed, for diagnosis (C10): the endpoint name, e.g. "ConfirmReservation",
    /// else the route template. Never the concrete path, so no ids from the request are logged.
    /// </summary>
    private static string OperationOf(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        return endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName
            ?? (endpoint as RouteEndpoint)?.RoutePattern.RawText
            ?? "unknown operation";
    }
}
