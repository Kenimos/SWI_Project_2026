using System.Data.Common;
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
                "Database write failure during {HttpMethod} request ({ExceptionType}).",
                context.Request.Method,
                databaseException.GetType().Name);
            throw;
        }
        catch (DbException exception)
        {
            logger.LogError(
                "Database failure during {HttpMethod} request ({ExceptionType}).",
                context.Request.Method,
                exception.GetType().Name);
            throw;
        }
    }
}
