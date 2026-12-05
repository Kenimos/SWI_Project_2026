using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ParkingReservation.Api.Contracts;
using ParkingReservation.Api.Data;
using ParkingReservation.Api.Domain;
using ParkingReservation.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();

// Enums in JSON as text ("Garage", "Standard"), the same as in the DB; numbers are still accepted.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSwaggerGen();

// SQLite database; the connection string is in appsettings.json (ConnectionStrings:DefaultConnection).
builder.Services.AddDbContext<ParkingDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddSingleton<IClock, SystemClock>();

// v0.2 - the approval window length (REQ-08) is explicitly TBD in
// docs/specification.md; "Reservations:ApprovalWindowHours" in appsettings.json is only
// a demonstration placeholder (default 24h), not an agreed business rule.
var approvalWindow = TimeSpan.FromHours(builder.Configuration.GetValue("Reservations:ApprovalWindowHours", 24.0));

// v0.3 (BR-08, CR-01) - how long after its start a CONFIRMED reservation may still be
// checked in before it counts as a no-show. "Reservations:NoShowGraceMinutes" in
// appsettings.json; the agreed default is 15 minutes and the value is still to be
// confirmed with the parking manager.
var noShowGrace = TimeSpan.FromMinutes(builder.Configuration.GetValue("Reservations:NoShowGraceMinutes", 15.0));
builder.Services.AddScoped(sp =>
    new ReservationService(
        sp.GetRequiredService<ParkingDbContext>(),
        sp.GetRequiredService<IClock>(),
        approvalWindow,
        noShowGrace,
        sp.GetRequiredService<ILogger<ReservationService>>()));

var app = builder.Build();

app.UseMiddleware<DatabaseFailureLoggingMiddleware>();
app.Logger.LogInformation("Parking reservation API started.");

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// OP-01 — Create Reservation (docs/specification.md)
app.MapPost("/reservations", async (CreateReservationRequest request, ReservationService service) =>
{
    var result = await service.CreateReservationAsync(request);

    if (!result.Success)
    {
        return result.Error switch
        {
            CreateReservationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            CreateReservationError.SpotNotFound => Results.Json(new { error = "spot_not_found" }, statusCode: 404),
            CreateReservationError.InvalidInterval => Results.Json(new { error = "invalid_interval" }, statusCode: 400),
            CreateReservationError.SpotRequiresEligibility => Results.Json(new { error = "spot_requires_eligibility" }, statusCode: 400),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Created($"/reservations/{result.ReservationId}", new { id = result.ReservationId, state = result.State!.Value.ToString() });
})
.WithName("CreateReservation")
.WithOpenApi();

// OP-02 — Check Availability (docs/specification.md)
app.MapGet("/parking-spots/{spotId:int}/availability", async (int spotId, DateTime start, DateTime end, ReservationService service) =>
{
    var result = await service.CheckAvailabilityAsync(spotId, start, end);

    if (!result.Success)
    {
        return result.Error switch
        {
            AvailabilityError.SpotNotFound => Results.Json(new { error = "spot_not_found" }, statusCode: 404),
            AvailabilityError.InvalidInterval => Results.Json(new { error = "invalid_interval" }, statusCode: 400),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(new { available = result.Available });
})
.WithName("CheckAvailability")
.WithOpenApi();

// OP-03 — Confirm Reservation (docs/specification.md)
app.MapPost("/reservations/{id:int}/confirm", async (int id, ConfirmReservationRequest request, ReservationService service) =>
{
    var result = await service.ConfirmReservationAsync(id, request.UserId);

    if (!result.Success)
    {
        return result.Error switch
        {
            ConfirmReservationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            ConfirmReservationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ConfirmReservationError.InvalidState => Results.Json(new { error = "invalid_state" }, statusCode: 409),
            ConfirmReservationError.TooLate => Results.Json(new { error = "too_late" }, statusCode: 409),
            ConfirmReservationError.SpotInactive => Results.Json(new { error = "spot_inactive" }, statusCode: 409),
            ConfirmReservationError.Overlap => Results.Json(new { error = "overlap" }, statusCode: 409),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("ConfirmReservation")
.WithOpenApi();

// OP-04 — Cancel Reservation (docs/specification.md)
app.MapPost("/reservations/{id:int}/cancel", async (int id, CancelReservationRequest request, ReservationService service) =>
{
    var result = await service.CancelReservationAsync(id, request.UserId);

    if (!result.Success)
    {
        return result.Error switch
        {
            CancelReservationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            CancelReservationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            CancelReservationError.TooLate => Results.Json(new { error = "too_late" }, statusCode: 409),
            CancelReservationError.Conflict => Results.Json(new { error = "conflict" }, statusCode: 409),
            CancelReservationError.InvalidState => Results.Json(new { error = "invalid_state" }, statusCode: 409),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("CancelReservation")
.WithOpenApi();

// OP-05 — Approve Reservation: approve branch (docs/specification.md, v0.2)
app.MapPost("/reservations/{id:int}/approve", async (int id, ApproveReservationRequest request, ReservationService service) =>
{
    var result = await service.ApproveReservationAsync(id, request.ApproverUserId);

    if (!result.Success)
    {
        return result.Error switch
        {
            ApproveReservationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            ApproveReservationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ApproveReservationError.InvalidState => Results.Json(new { error = "invalid_state" }, statusCode: 409),
            ApproveReservationError.Expired => Results.Json(new { error = "expired" }, statusCode: 409),
            ApproveReservationError.TooLate => Results.Json(new { error = "too_late" }, statusCode: 409),
            ApproveReservationError.SpotInactive => Results.Json(new { error = "spot_inactive" }, statusCode: 409),
            ApproveReservationError.Overlap => Results.Json(new { error = "overlap" }, statusCode: 409),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("ApproveReservation")
.WithOpenApi();

// OP-05 — Approve Reservation: reject branch (docs/specification.md, v0.2)
app.MapPost("/reservations/{id:int}/reject", async (int id, RejectReservationRequest request, ReservationService service) =>
{
    var result = await service.RejectReservationAsync(id, request.ApproverUserId);

    if (!result.Success)
    {
        return result.Error switch
        {
            RejectReservationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            RejectReservationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            RejectReservationError.InvalidState => Results.Json(new { error = "invalid_state" }, statusCode: 409),
            RejectReservationError.Expired => Results.Json(new { error = "expired" }, statusCode: 409),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("RejectReservation")
.WithOpenApi();

app.MapPost("/parking-areas", async (CreateParkingAreaRequest request, ReservationService service) =>
{
    var result = await service.CreateParkingAreaAsync(request);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingAreaError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingAreaError.InvalidName => Results.Json(new { error = "invalid_name" }, statusCode: 400),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Created($"/parking-areas/{result.AreaId}", new { id = result.AreaId });
})
.WithName("CreateParkingArea")
.WithOpenApi();

app.MapPost("/parking-areas/{areaId:int}/spots", async (int areaId, CreateParkingSpotRequest request, ReservationService service) =>
{
    var result = await service.CreateParkingSpotAsync(areaId, request);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingAreaError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingAreaError.NotFound => Results.NotFound(new { error = "area_not_found" }),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Created($"/parking-spots/{result.SpotId}", new { id = result.SpotId, state = ParkingSpotState.Free.ToString() });
})
.WithName("CreateParkingSpot")
.WithOpenApi();

app.MapGet("/parking-areas/{areaId:int}/availability", async (int areaId, DateTime start, DateTime end, ReservationService service) =>
{
    var result = await service.CheckAreaAvailabilityAsync(areaId, start, end);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingAreaAvailabilityError.NotFound => Results.NotFound(new { error = "area_not_found" }),
            ParkingAreaAvailabilityError.InvalidInterval => Results.Json(new { error = "invalid_interval" }, statusCode: 400),
            _ => Results.Json(new { error = "unknown" }, statusCode: 400)
        };
    }

    return Results.Ok(result.Spots);
})
.WithName("CheckParkingAreaAvailability")
.WithOpenApi();

app.MapPost("/parking-spots/{spotId:int}/out-of-service", async (int spotId, SpotOperationRequest request, ReservationService service) =>
{
    var result = await service.SetSpotOutOfServiceAsync(spotId, request.ApproverUserId);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingSpotOperationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingSpotOperationError.NotFound => Results.NotFound(new { error = "spot_not_found" }),
            _ => Results.Json(new { error = "invalid_state" }, statusCode: 409)
        };
    }

    return Results.Ok(new { id = spotId, state = result.State!.Value.ToString() });
})
.WithName("SetSpotOutOfService")
.WithOpenApi();

app.MapPost("/parking-spots/{spotId:int}/restore", async (int spotId, SpotOperationRequest request, ReservationService service) =>
{
    var result = await service.RestoreSpotAsync(spotId, request.ApproverUserId);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingSpotOperationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingSpotOperationError.NotFound => Results.NotFound(new { error = "spot_not_found" }),
            _ => Results.Json(new { error = "invalid_state" }, statusCode: 409)
        };
    }

    return Results.Ok(new { id = spotId, state = result.State!.Value.ToString() });
})
.WithName("RestoreSpot")
.WithOpenApi();

app.MapPost("/reservations/{id:int}/check-in", async (int id, CheckInReservationRequest request, ReservationService service) =>
{
    var result = await service.CheckInAsync(id, request.ApproverUserId);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingSpotOperationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingSpotOperationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            ParkingSpotOperationError.OutsideReservationWindow => Results.Json(new { error = "outside_reservation_window" }, statusCode: 409),
            ParkingSpotOperationError.SpotUnavailable => Results.Json(new { error = "spot_unavailable" }, statusCode: 409),
            ParkingSpotOperationError.NoShow => Results.Json(new { error = "no_show" }, statusCode: 409),
            _ => Results.Json(new { error = "invalid_state" }, statusCode: 409)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("CheckInReservation")
.WithOpenApi();

app.MapPost("/reservations/{id:int}/check-out", async (int id, CheckOutReservationRequest request, ReservationService service) =>
{
    var result = await service.CheckOutAsync(id, request.ApproverUserId);
    if (!result.Success)
    {
        return result.Error switch
        {
            ParkingSpotOperationError.Unauthorized => Results.Json(new { error = "unauthorized" }, statusCode: 401),
            ParkingSpotOperationError.NotFound => Results.NotFound(new { error = "reservation_not_found" }),
            _ => Results.Json(new { error = "invalid_state" }, statusCode: 409)
        };
    }

    return Results.Ok(new { id, state = result.State!.Value.ToString() });
})
.WithName("CheckOutReservation")
.WithOpenApi();

app.Run();

// For xUnit tests through WebApplicationFactory<Program>.
public partial class Program { }
