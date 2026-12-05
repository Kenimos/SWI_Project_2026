using Microsoft.EntityFrameworkCore;
using ParkingReservation.Api.Contracts;
using ParkingReservation.Api.Data;
using ParkingReservation.Api.Domain;
using ParkingReservation.Api.Services;

namespace ParkingReservation.Api.Tests;

/// <summary>
/// C02 verification examples for OP-03 Confirm Reservation and OP-04 Cancel
/// Reservation (see docs/specification.md). "Current time" is controlled through
/// FakeClock, so the tests do not depend on the real date.
/// </summary>
public class ReservationConfirmCancelTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"parking-test-{Guid.NewGuid():N}.db");
    private readonly ParkingDbContext _db;
    private readonly FakeClock _clock;
    private readonly ReservationService _service;
    private readonly TestLogger<ReservationService> _logger = new();
    private readonly int _areaId;

    // Fixed reference moment "now" that the test start/end times are computed from.
    private static readonly DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Placeholder value for the OP-03/OP-04 tests (without approval) - the exact length
    // is TBD, see OP-05 in docs/specification.md. The expiry tests (OP-05) use
    // their own, much shorter window.
    private static readonly TimeSpan ApprovalWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan NoShowGrace = TimeSpan.FromMinutes(15);

    public ReservationConfirmCancelTests()
    {
        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        _db = new ParkingDbContext(options);
        _db.Database.Migrate();
        _db.Users.AddRange(
            new User { Id = 1, Role = UserRole.Driver },
            new User { Id = 9, Role = UserRole.Approver });
        var area = new ParkingArea { Name = "Test area" };
        _db.ParkingAreas.Add(area);
        _db.SaveChanges();
        _areaId = area.Id;
        _clock = new FakeClock { UtcNow = Now };
        _service = new ReservationService(_db, _clock, ApprovalWindow, NoShowGrace, _logger);
    }

    private async Task<ParkingSpot> AddSpotAsync(bool isActive = true, ParkingSpotType type = ParkingSpotType.Standard)
    {
        var spot = new ParkingSpot { AreaId = _areaId, Type = type, State = isActive ? ParkingSpotState.Free : ParkingSpotState.OutOfService };
        _db.ParkingSpots.Add(spot);
        await _db.SaveChangesAsync();
        return spot;
    }

    private async Task<Reservation> AddReservationAsync(
        int spotId, DateTime start, DateTime end, ReservationState state = ReservationState.Draft, int userId = 1)
    {
        var reservation = new Reservation
        {
            SpotId = spotId,
            UserId = userId,
            StartTime = start,
            EndTime = end,
            State = state
        };
        _db.Reservations.Add(reservation);
        await _db.SaveChangesAsync();
        return reservation;
    }

    // ---------- OP-03 Confirm Reservation ----------

    [Fact]
    public async Task Confirm_draft_on_active_spot_without_overlap_succeeds()
    {
        var spot = await AddSpotAsync();
        var reservation = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var result = await _service.ConfirmReservationAsync(reservation.Id, userId: 1);

        Assert.True(result.Success);
        Assert.Equal(ReservationState.Confirmed, result.State);
        Assert.Contains(_logger.Entries, entry =>
            entry.Level == Microsoft.Extensions.Logging.LogLevel.Information &&
            entry.Message.Contains("confirmed for spot", StringComparison.Ordinal));

        await using var verificationDb = new ParkingDbContext(
            new DbContextOptionsBuilder<ParkingDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        var persisted = await verificationDb.Reservations.AsNoTracking().SingleAsync(item => item.Id == reservation.Id);
        Assert.Equal(ReservationState.Confirmed, persisted.State);
    }

    [Fact]
    public async Task Confirm_rejected_when_overlaps_existing_confirmed_reservation()
    {
        var spot = await AddSpotAsync();
        await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2), ReservationState.Confirmed);
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1.5), Now.AddHours(2.5));

        var result = await _service.ConfirmReservationAsync(draft.Id, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(ConfirmReservationError.Overlap, result.Error);
        Assert.Equal(ReservationState.Draft, (await _db.Reservations.FindAsync(draft.Id))!.State);
        Assert.Contains(_logger.Entries, entry =>
            entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning &&
            entry.Message.Contains("rejected due to an overlap", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Confirm_succeeds_when_intervals_only_touch_at_boundary()
    {
        // BR-01: [start,end) - the end of the existing CONFIRMED (2:00) does not overlap the start of the new one (2:00).
        var spot = await AddSpotAsync();
        await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2), ReservationState.Confirmed);
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(2), Now.AddHours(3));

        var result = await _service.ConfirmReservationAsync(draft.Id, userId: 1);

        Assert.True(result.Success);
        Assert.Equal(ReservationState.Confirmed, result.State);
    }

    [Fact]
    public async Task Confirm_rejected_on_inactive_spot()
    {
        var spot = await AddSpotAsync(isActive: false);
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var result = await _service.ConfirmReservationAsync(draft.Id, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(ConfirmReservationError.SpotInactive, result.Error);
    }

    [Fact]
    public async Task Confirm_rejected_when_already_confirmed()
    {
        var spot = await AddSpotAsync();
        var reservation = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2), ReservationState.Confirmed);

        var result = await _service.ConfirmReservationAsync(reservation.Id, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(ConfirmReservationError.InvalidState, result.Error);
    }

    [Fact]
    public async Task Confirm_rejected_when_start_already_passed()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(-1), Now.AddHours(1));

        var result = await _service.ConfirmReservationAsync(draft.Id, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(ConfirmReservationError.TooLate, result.Error);
    }

    [Fact]
    public async Task Confirm_rejected_when_unauthorized()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var result = await _service.ConfirmReservationAsync(draft.Id, userId: 0);

        Assert.False(result.Success);
        Assert.Equal(ConfirmReservationError.Unauthorized, result.Error);
    }

    [Fact]
    public async Task Concurrent_conflicting_confirms_on_same_spot_exactly_one_succeeds()
    {
        // REQ-04: "Two concurrent conflicting DRAFTs on the same ParkingSpot
        // -> exactly one CONFIRMED, the other rejected and DRAFT."
        var spot = await AddSpotAsync();
        var draftA = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));
        var draftB = await AddReservationAsync(spot.Id, Now.AddHours(1.5), Now.AddHours(2.5));

        // Each "concurrent" call has its own DbContext/service, just like
        // two independent HTTP requests in ASP.NET Core (scoped DbContext).
        var optionsA = new DbContextOptionsBuilder<ParkingDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        var optionsB = new DbContextOptionsBuilder<ParkingDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        using var dbA = new ParkingDbContext(optionsA);
        using var dbB = new ParkingDbContext(optionsB);
        var serviceA = new ReservationService(dbA, _clock, ApprovalWindow, NoShowGrace, new TestLogger<ReservationService>());
        var serviceB = new ReservationService(dbB, _clock, ApprovalWindow, NoShowGrace, new TestLogger<ReservationService>());

        var taskA = serviceA.ConfirmReservationAsync(draftA.Id, userId: 1);
        var taskB = serviceB.ConfirmReservationAsync(draftB.Id, userId: 1);
        await Task.WhenAll(taskA, taskB);

        var results = new[] { taskA.Result, taskB.Result };
        Assert.Single(results, r => r.Success && r.State == ReservationState.Confirmed);
        Assert.Single(results, r => !r.Success && r.Error == ConfirmReservationError.Overlap);
    }

    // ---------- OP-04 Cancel Reservation ----------

    [Fact]
    public async Task Cancel_draft_before_start_succeeds()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var result = await _service.CancelReservationAsync(draft.Id, userId: 1);

        Assert.True(result.Success);
        Assert.Equal(ReservationState.Cancelled, result.State);
    }

    [Fact]
    public async Task Cancel_confirmed_before_start_succeeds_and_frees_the_spot()
    {
        var spot = await AddSpotAsync();
        var confirmed = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2), ReservationState.Confirmed);

        var cancelResult = await _service.CancelReservationAsync(confirmed.Id, userId: 1);
        Assert.True(cancelResult.Success);
        Assert.Equal(ReservationState.Cancelled, cancelResult.State);

        // Postcondition: "no longer blocks its ParkingSpot" - verified through OP-02.
        var availability = await _service.CheckAvailabilityAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));
        Assert.True(availability.Available);
    }

    [Fact]
    public async Task Cancel_already_cancelled_is_idempotent_even_after_start()
    {
        var spot = await AddSpotAsync();
        var reservation = await AddReservationAsync(spot.Id, Now.AddHours(-2), Now.AddHours(-1), ReservationState.Cancelled);

        var result = await _service.CancelReservationAsync(reservation.Id, userId: 1);

        Assert.True(result.Success);
        Assert.Equal(ReservationState.Cancelled, result.State);
    }

    [Fact]
    public async Task Cancel_rejected_when_start_already_passed()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(-1), Now.AddHours(1));

        var result = await _service.CancelReservationAsync(draft.Id, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(CancelReservationError.TooLate, result.Error);
        Assert.Equal(ReservationState.Draft, (await _db.Reservations.FindAsync(draft.Id))!.State);
    }

    [Fact]
    public async Task Cancel_rejected_when_unauthorized()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var result = await _service.CancelReservationAsync(draft.Id, userId: 0);

        Assert.False(result.Success);
        Assert.Equal(CancelReservationError.Unauthorized, result.Error);
    }

    [Fact]
    public async Task Cancel_rejected_for_unknown_reservation()
    {
        var result = await _service.CancelReservationAsync(999, userId: 1);

        Assert.False(result.Success);
        Assert.Equal(CancelReservationError.NotFound, result.Error);
    }

    [Fact]
    public async Task Cancel_rejected_when_confirm_persisted_after_cancel_read()
    {
        var spot = await AddSpotAsync();
        var draft = await AddReservationAsync(spot.Id, Now.AddHours(1), Now.AddHours(2));

        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        using var cancelDb = new ParkingDbContext(options);
        var cancelService = new ReservationService(cancelDb, _clock, ApprovalWindow, NoShowGrace, new TestLogger<ReservationService>());

        // Load the DRAFT into the cancelling request before Confirm persists.
        _ = await cancelDb.Reservations.FindAsync(draft.Id);
        var confirmResult = await _service.ConfirmReservationAsync(draft.Id, userId: 1);
        var cancelResult = await cancelService.CancelReservationAsync(draft.Id, userId: 1);

        Assert.True(confirmResult.Success);
        Assert.Equal(ReservationState.Confirmed, confirmResult.State);
        Assert.False(cancelResult.Success);
        Assert.Equal(CancelReservationError.Conflict, cancelResult.Error);
        Assert.Equal(ReservationState.Confirmed, (await _db.Reservations.FindAsync(draft.Id))!.State);
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}
