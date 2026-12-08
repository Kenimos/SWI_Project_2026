using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ParkingReservation.Api.Services;

namespace ParkingReservation.Api.Tests;

public class OperationalLoggingTests
{
    [Fact]
    public async Task Database_failure_is_logged_without_request_path_or_exception_details_and_rethrown()
    {
        var logger = new TestLogger<DatabaseFailureLoggingMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/reservations/42/confirm";
        var databaseException = new SimulatedDatabaseException("private database detail");
        var middleware = new DatabaseFailureLoggingMiddleware(
            _ => Task.FromException(databaseException),
            logger);

        var thrown = await Assert.ThrowsAsync<SimulatedDatabaseException>(() => middleware.InvokeAsync(context));

        Assert.Same(databaseException, thrown);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, entry.Level);
        Assert.Contains("POST", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("42", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private database detail", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Database_write_failure_is_logged_and_rethrown()
    {
        var logger = new TestLogger<DatabaseFailureLoggingMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        var databaseException = new SimulatedDatabaseException("private database detail");
        var updateException = new DbUpdateException("write failed", databaseException);
        var middleware = new DatabaseFailureLoggingMiddleware(
            _ => Task.FromException(updateException),
            logger);

        var thrown = await Assert.ThrowsAsync<DbUpdateException>(() => middleware.InvokeAsync(context));

        Assert.Same(updateException, thrown);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, entry.Level);
        Assert.Contains("Database write failure", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private database detail", entry.Message, StringComparison.Ordinal);
    }

    [Fact] // C10 review of PR #8: the failure log names the operation, still without ids from the path
    public async Task Database_failure_log_names_the_operation_without_the_concrete_path()
    {
        var logger = new TestLogger<DatabaseFailureLoggingMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/reservations/42/confirm";
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new EndpointNameMetadata("ConfirmReservation")), "confirm"));
        var middleware = new DatabaseFailureLoggingMiddleware(
            _ => Task.FromException(new SimulatedDatabaseException("private database detail")),
            logger);

        await Assert.ThrowsAsync<SimulatedDatabaseException>(() => middleware.InvokeAsync(context));

        var entry = Assert.Single(logger.Entries);
        Assert.Contains("ConfirmReservation", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("42", entry.Message, StringComparison.Ordinal);
    }

    private sealed class SimulatedDatabaseException(string message) : DbException(message);
}
