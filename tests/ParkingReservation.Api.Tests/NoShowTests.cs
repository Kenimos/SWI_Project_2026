using Microsoft.EntityFrameworkCore;
using ParkingReservation.Api.Contracts;
using ParkingReservation.Api.Data;
using ParkingReservation.Api.Domain;
using ParkingReservation.Api.Services;

namespace ParkingReservation.Api.Tests;

/// <summary>
/// C09 acceptance tests for CR-01 / BR-08 — a no-show releases the spot (option A).
/// The test basis and the expected results were fixed in the Change Card
/// (docs/intent-and-change.md) before the implementation; the TC ids below are that
/// card's ids and the expected results are copied from it unchanged.
/// </summary>
public class NoShowTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"parking-noshow-{Guid.NewGuid():N}.db");
    private readonly ParkingDbContext _db;
    private readonly FakeClock _clock;
    private readonly ReservationService _service;
    private readonly int _areaId;

    private static readonly DateTime BeforeStart = new(2030, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ten = new(2030, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan NoShowGrace = TimeSpan.FromMinutes(15);

    public NoShowTests()
    {
        var options = new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        _db = new ParkingDbContext(options);
        _db.Database.Migrate();
        _db.Users.AddRange(
            new User { Id = 1, Role = UserRole.Driver },
            new User { Id = 9, Role = UserRole.Approver });
        var area = new ParkingArea { Name = "No-show area" };
        _db.ParkingAreas.Add(area);
        _db.SaveChanges();
        _areaId = area.Id;
        _clock = new FakeClock { UtcNow = BeforeStart };
        _service = new ReservationService(_db, _clock, TimeSpan.FromHours(24), NoShowGrace, new TestLogger<ReservationService>());
    }

    // ---------- TC-C09-01 (AC-01) ----------

    [Fact]
    public async Task Check_in_just_before_grace_elapses_succeeds()
    {
        var spotId = await NewSpotAsync();
        var b1 = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        _clock.UtcNow = Ten.AddMinutes(14).AddSeconds(59);

        var result = await _service.CheckInAsync(b1, 9);

        Assert.True(result.Success);
        Assert.Equal(ParkingSpotState.Occupied, (await ReadSpotAsync(spotId)).State);
        var reservation = await ReadReservationAsync(b1);
        Assert.Equal(ReservationState.Confirmed, reservation.State);
        Assert.Equal(Ten.AddMinutes(14).AddSeconds(59), reservation.CheckedInAt);
    }

    // ---------- TC-C09-02 (AC-03) and TC-C09-03 (AC-02) ----------
    // The boundary itself already counts as a no-show: the >= convention of REQ-08.

    [Theory]
    [InlineData(0, 0)]    // TC-C09-02: exactly start + G
    [InlineData(0, 1)]    // TC-C09-03: one second later
    public async Task Check_in_at_or_after_grace_is_refused_and_stores_no_show(int extraMinutes, int extraSeconds)
    {
        var spotId = await NewSpotAsync();
        var b1 = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        _clock.UtcNow = Ten + NoShowGrace + TimeSpan.FromMinutes(extraMinutes) + TimeSpan.FromSeconds(extraSeconds);

        var result = await _service.CheckInAsync(b1, 9);

        Assert.False(result.Success);
        Assert.Equal(ParkingSpotOperationError.NoShow, result.Error);

        // Read back through a fresh DbContext, so the assertion is about what was persisted.
        var reservation = await ReadReservationAsync(b1);
        Assert.Equal(ReservationState.NoShow, reservation.State);
        Assert.Null(reservation.CheckedInAt);
        Assert.Equal(ParkingSpotState.Free, (await ReadSpotAsync(spotId)).State);
    }

    [Fact] // NO_SHOW is terminal: a second attempt does not revive the reservation.
    public async Task No_show_is_terminal_and_a_later_check_in_stays_refused()
    {
        var spotId = await NewSpotAsync();
        var b1 = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        _clock.UtcNow = Ten + NoShowGrace;
        Assert.Equal(ParkingSpotOperationError.NoShow, (await _service.CheckInAsync(b1, 9)).Error);

        _clock.UtcNow = Ten.AddMinutes(30);
        var second = await _service.CheckInAsync(b1, 9);

        Assert.Equal(ParkingSpotOperationError.InvalidState, second.Error);
        Assert.Equal(ReservationState.NoShow, (await ReadReservationAsync(b1)).State);
        Assert.Equal(ParkingSpotState.Free, (await ReadSpotAsync(spotId)).State);
    }

    // ---------- TC-C09-04 (AC-04) ----------

    [Fact]
    public async Task No_show_stops_blocking_and_the_rest_of_the_window_can_be_confirmed()
    {
        var spotId = await NewSpotAsync();
        var b1 = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        var b2 = await DraftAsync(spotId, Ten.AddHours(1), Ten.AddHours(2));
        _clock.UtcNow = Ten.AddMinutes(20);

        var availability = await _service.CheckAvailabilityAsync(spotId, Ten.AddHours(1), Ten.AddHours(2));
        var confirmB2 = await _service.ConfirmReservationAsync(b2, 1);

        Assert.True(availability.Available);
        Assert.True(confirmB2.Success);
        Assert.Equal(ReservationState.Confirmed, (await ReadReservationAsync(b2)).State);

        // B1 and B2 are never both blocking: B2 could only be confirmed because B1 had
        // stopped blocking. B1 is still stored as CONFIRMED — option A updates the stored
        // state lazily and lets the predicate decide about availability.
        Assert.Equal(ReservationState.Confirmed, (await ReadReservationAsync(b1)).State);
        Assert.Null((await ReadReservationAsync(b1)).CheckedInAt);
        Assert.False((await _service.CheckAvailabilityAsync(spotId, Ten.AddHours(1), Ten.AddHours(2))).Available);
    }

    // ---------- TC-C09-05 (AC-05) ----------

    [Fact]
    public async Task Checked_in_reservation_keeps_blocking_the_rest_of_its_window()
    {
        var spotId = await NewSpotAsync();
        var b1 = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        var b2 = await DraftAsync(spotId, Ten.AddHours(1), Ten.AddHours(2));
        _clock.UtcNow = Ten.AddMinutes(5);
        Assert.True((await _service.CheckInAsync(b1, 9)).Success);
        _clock.UtcNow = Ten.AddMinutes(20);

        var confirmB2 = await _service.ConfirmReservationAsync(b2, 1);

        Assert.False(confirmB2.Success);
        Assert.Equal(ConfirmReservationError.Overlap, confirmB2.Error);
        Assert.Equal(ReservationState.Draft, (await ReadReservationAsync(b2)).State);
    }

    [Fact] // AC-04 for the area query as well: both OP-02 and the area query use one predicate.
    public async Task Area_availability_agrees_with_the_spot_query_after_a_no_show()
    {
        var spotId = await NewSpotAsync();
        await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        _clock.UtcNow = Ten.AddMinutes(20);

        var area = await _service.CheckAreaAvailabilityAsync(_areaId, Ten.AddHours(1), Ten.AddHours(2));
        var single = await _service.CheckAvailabilityAsync(spotId, Ten.AddHours(1), Ten.AddHours(2));

        var item = Assert.Single(area.Spots.Where(s => s.SpotId == spotId));
        Assert.True(single.Available);
        Assert.Equal(single.Available, item.Available);
        Assert.Equal(ParkingSpotState.Free, item.State);
    }

    // ---------- Known limitation recorded with the C08 review ----------

    [Fact]
    // Not an acceptance condition of CR-01. This documents the limitation recorded by the
    // reviewer in docs/intent-and-change.md: because overstay is not modelled (ADR-007), a
    // driver whose check-in is refused with spot_unavailable still runs into the no-show
    // deadline. If this assertion ever starts failing, the limitation has been addressed and
    // the Change Card and the release record have to be updated.
    public async Task Known_limitation_check_in_blocked_by_an_overstay_still_becomes_a_no_show()
    {
        var spotId = await NewSpotAsync();
        var overstaying = await ConfirmedAsync(spotId, Ten, Ten.AddHours(2));
        var next = await ConfirmedAsync(spotId, Ten.AddHours(2), Ten.AddHours(4));
        _clock.UtcNow = Ten.AddMinutes(5);
        Assert.True((await _service.CheckInAsync(overstaying, 9)).Success);

        // The first driver never checks out, so the spot stays OCCUPIED past its window.
        _clock.UtcNow = Ten.AddHours(2).AddMinutes(5);
        var blocked = await _service.CheckInAsync(next, 9);

        _clock.UtcNow = Ten.AddHours(2) + NoShowGrace;
        var tooLate = await _service.CheckInAsync(next, 9);

        Assert.Equal(ParkingSpotOperationError.SpotUnavailable, blocked.Error);
        Assert.Equal(ParkingSpotOperationError.NoShow, tooLate.Error);
        Assert.Equal(ReservationState.NoShow, (await ReadReservationAsync(next)).State);
    }

    // ---------- helpers ----------

    private async Task<int> NewSpotAsync()
    {
        var spot = new ParkingSpot { AreaId = _areaId };
        _db.ParkingSpots.Add(spot);
        await _db.SaveChangesAsync();
        return spot.Id;
    }

    private async Task<int> DraftAsync(int spotId, DateTime start, DateTime end)
    {
        var created = await _service.CreateReservationAsync(new CreateReservationRequest(1, spotId, start, end));
        Assert.True(created.Success);
        return created.ReservationId!.Value;
    }

    private async Task<int> ConfirmedAsync(int spotId, DateTime start, DateTime end)
    {
        var id = await DraftAsync(spotId, start, end);
        var clockBefore = _clock.UtcNow;
        _clock.UtcNow = BeforeStart;
        var confirmed = await _service.ConfirmReservationAsync(id, 1);
        _clock.UtcNow = clockBefore;
        Assert.True(confirmed.Success);
        return id;
    }

    private async Task<ParkingSpot> ReadSpotAsync(int spotId)
    {
        await using var read = new ParkingDbContext(new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlite($"Data Source={_dbPath}").Options);
        return await read.ParkingSpots.AsNoTracking().SingleAsync(s => s.Id == spotId);
    }

    private async Task<Reservation> ReadReservationAsync(int reservationId)
    {
        await using var read = new ParkingDbContext(new DbContextOptionsBuilder<ParkingDbContext>()
            .UseSqlite($"Data Source={_dbPath}").Options);
        return await read.Reservations.AsNoTracking().SingleAsync(r => r.Id == reservationId);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}
