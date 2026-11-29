# C11 — Validation plan

> Preparation only. **No actual results belong in this document until C12** — every result field is `NOT RUN`.
> Methods C and D are prepared by Robin Tokarský; methods A and B by Marek Šikula. Section 0 is shared by all four.

Product version this plan is written against: tag `v0.3.0` (Specification Baseline v0.3, BR-01 to BR-08, OP-01 to OP-07).

---

## 0. Shared context

| Item | Our value |
|---|---|
| Team / repository | Jan Ječmínek, Marek Šikula, Robin Tokarský — `github.com/Kenimos/SWI_Project_2026` |
| Version / commit | tag `v0.3.0`; the plan is re-checked if the baseline moves |
| Target role and the product's real purpose | **Driver** reserves a specific parking spot for a time window and wants certainty that it is held for them. **Approver** (parking manager) maintains areas and spots, decides requests on spots that require approval, and records arrivals and departures. The purpose of the product is to allocate scarce spots without two drivers being promised the same one. |
| Actual product contract (what really exists) | Create persists `DRAFT` and does **not** check conflicts; only Confirm (or Approve, on a spot with `RequiresApproval`) yields `CONFIRMED`; Cancel is allowed only before `start`; check-in binds physical occupancy to one reservation inside `[start, start + G)`; check-out yields `COMPLETED`; from `start + G` without check-in the reservation is a no-show and stops blocking the spot (BR-08). |
| Supported interface and ordinary documentation | HTTP API with Swagger UI at `/swagger`, plus README section 7 as the ordinary user documentation. There is **no frontend** — `frontend/` is an empty placeholder — so an API-only team uses its documented interface, which the C11 assignment permits. The participant gets the Swagger page and the README, nothing else. |
| Environment, fixture data, access and reset | Local run per README section 7: .NET 8, `dotnet ef database update`, `dotnet run`. Each session starts from a database file created fresh by migrations, so a reset means deleting `parking.db` and running the migration again. Seed per session: one `ParkingArea`, three `ParkingSpot` (one `Standard`, one `EvCharging`, one with `RequiresApproval = true`), one Driver user and one Approver user. The application has no authentication; a caller states `userId` / `approverUserId` in the request body. |
| Three fixture facts that constrain any session | (1) `RequiresApproval` cannot be set through the API — `CreateParkingSpotRequest` carries only the approver and the spot type — so a spot that requires approval has to be seeded directly in the database. (2) The running application uses the real server clock (`SystemClock`); the controllable `FakeClock` exists only in the tests. Anything that has to cross the no-show deadline must therefore either wait in real time or run with a shortened grace period, which is why every session below starts the application with `Reservations__NoShowGraceMinutes=2`. (3) Because of (2), **the clock times printed on the participant cards are placeholders**. They are computed from the session start `T0` and written into the card before it is handed over, so that the no-show deadline really falls inside the session: a booking that starts at `T0 + 5 min` reaches its deadline at `T0 + 7 min`. A card handed over with the literal times below would describe a situation the participant cannot reach. |
| How we verify product state independently | Two independent paths, both separate from what the participant sees: a direct read of the database file (`sqlite3 parking.db "SELECT Id, SpotId, State, StartTime, EndTime, CheckedInAt FROM Reservations"` and the same for `ParkingSpots`), and a fresh `GET` of the availability endpoint in a new request. A participant's statement that something is done is never the oracle; the readback is. |
| Who can be a proxy participant, limits of representativeness | A student from another team (the C06 cross-assessment teams are the realistic pool), briefed as a driver or a parking manager. Limits: they are not a real parking manager, so they carry no real operational expectations about grace periods, peak load or money; one participant cannot represent a population; and because the interface is Swagger rather than a product UI, difficulties we observe may belong to the tooling rather than to the product's logic. Statements by a proxy participant are **not** customer acceptance. |

---

## A — Observed user tasks

*Owner: Marek Šikula. To be filled in for C11.*

## B — Structured interview and use

*Owner: Marek Šikula. To be filled in for C11.*

---

## C — Scenario-based acceptance assessment

**Validation question:** Are the two scenarios that carry the product's purpose — securing a spot, and reusing a spot after a no-show — acceptable for the intended use, and is there evidence that the product really performs them?

C1 is the core workflow, which a proxy participant can judge without knowing our change history. C2 is the change released in v0.3.0 (CR-01 / BR-08), whose acceptance conditions were agreed before implementation, which makes it the one scenario where a participant's objection can still change an open decision — the value of `G` is explicitly unresolved in the Change Card.

| Scenario and user purpose | Acceptance condition fixed in advance | Participant card and the objection we ask for | How we verify the real outcome |
|---|---|---|---|
| **C1 — Secure a parking spot for tomorrow morning.** A driver needs certainty that a specific spot is held for them for a stated window. | A reservation for the intended spot and the intended window exists in state `CONFIRMED`; the participant can tell from the ordinary interface that it is binding rather than a draft; availability for that spot and window afterwards reports `available: false`. A reservation left in `DRAFT` does **not** satisfy this condition. | Card: *"You drive to the office tomorrow and want parking spot 1 held for you from 08:00 to 10:00. Make sure it is really held, then check that nobody else can take it."* Objections we ask for: would you call this result done; is any condition or piece of information missing; which assumption is unclear; was anything about the two-step create-then-confirm sequence surprising? | Executed live. Readback by direct database query on the reservation id the participant ends up with: state `Confirmed`, matching `SpotId`, `StartTime`, `EndTime`. Then a fresh `GET` availability for the same window, expected `available: false`. |
| **C2 — Reuse a spot after a no-show.** *(times on the card are filled in from `T0`: the first booking runs `T0+5min` to `T0+125min`, the waiting driver wants `T0+65min` onwards.)* A parking manager must be able to give away the rest of a window when the driver who booked it never arrives, because at peak time a blocked empty spot is lost capacity. | After `start + G` with no check-in: availability for the remainder of the window reports `available: true`; a second reservation overlapping only that remainder can be confirmed; a check-in attempted after the deadline is refused with `no_show` and the spot is never reported `OCCUPIED`; the first reservation is recorded as `NO_SHOW`. | Card: *"You manage the car park. Spot 1 was booked for 10:00 to 12:00 but the driver has not turned up. Another driver is waiting and wants that spot from 11:00. Sort it out, and then deal with the first driver if they arrive late."* Objections we ask for: is releasing the spot automatically after a short wait the behavior you would want; is two minutes — and in production fifteen — the right wait; who should be allowed to override it; should the late driver be told anything; what would you have expected to happen to the first booking? | Executed live with `Reservations__NoShowGraceMinutes=2`. Readback at three points: before the deadline (first reservation `Confirmed`, spot `Free`), after the deadline (availability for the remainder `true`), and after the second confirmation and the late check-in (second reservation `Confirmed`, first `NoShow`, spot not `Occupied`, no two overlapping `Confirmed` rows for the spot — BR-02 still holds). |

**How the participant judges fitness for use.** After each scenario, and before being shown any readback, they answer in their own words whether the outcome is one they would act on, what they would still need, and what they would do differently. Their verdict per scenario is recorded as accept / object / unresolved assumption, separately from our technical result — the two are never merged into one conclusion.

**Internal evidence to record (empty until C12).**

| Item | C1 | C2 |
|---|---|---|
| Participant verdict (accept / object / unresolved assumption) | `NOT RUN` | `NOT RUN` |
| Participant's own words on the objection | `NOT RUN` | `NOT RUN` |
| Expected outcome, stated before the run | as in the acceptance condition above | as in the acceptance condition above |
| Actual readback | `NOT RUN` | `NOT RUN` |
| Verdict (PASS / FAIL / BLOCKED) | `NOT RUN` | `NOT RUN` |

**What this method cannot show.** It is not formal customer acceptance: a student from another team cannot sign off a requirement. Two scenarios do not cover the system — approval workflow, eligibility rules for EV and disabled spots, out-of-service handling and concurrency are all outside these two cards. An objection to the value of `G` is an input to the open decision in the Change Card, not a decision in itself. And a scenario executed once says nothing about behavior under load or over time.

---

## D — Short realistic pilot

**Validation question:** Can one person run a connected piece of a parking manager's work through the product — including an event that invalidates the current plan — rather than performing one isolated operation at a time?

### Participant card — D

> You look after a small company car park with three spots. It is the start of your shift.
>
> A colleague from the office has told you they need a spot for a visitor arriving late morning, and that two drivers already have something booked for today. Before anything else you want to know where you actually stand: what is taken, what is free.
>
> The visitor's arrival turns out to be fixed for 11:00, and they will need the spot for about an hour. Get that arranged.
>
> Mid-morning, one of the drivers who booked a spot for 10:00 has still not appeared. Another driver is standing in front of you and wants exactly that spot. Deal with it.
>
> Shortly afterwards the driver who never turned up arrives and wants to park in their original spot. Handle that too, and be able to tell them what happened to their booking.
>
> Work only from the ordinary documentation of the system. There is no need to hurry; think aloud where you can.

The card deliberately contains no operation names, no endpoint names and no hint of the no-show rule. If the participant cannot get from "the driver never appeared" to an action, that is a finding, not a fault to be corrected mid-run.

### Internal protocol — D

Starting conditions: fresh database from migrations; seed as in section 0; the application started with `Reservations__NoShowGraceMinutes=2`. Reservation R1 is confirmed for spot 1 from `T0 + 5 min` to `T0 + 125 min`, and R2 is confirmed for spot 2 for an unrelated window, both created by us through the ordinary API before the session — which is possible precisely because `Confirm` requires `now < start` and R1 has not started yet — so the participant walks into a world that already has history. The card's times are written from these values, and R1's no-show deadline falls at `T0 + 7 min`, early enough for the whole story to fit the session. Duration roughly 20 to 25 minutes. The participant has Swagger and README section 7; they do not have this protocol.

| Phase | What we observe | Independent verification |
|---|---|---|
| Orientation | Whether the participant can find out what is taken and what is free without being told which query to use, and whether they interpret the answer as being about an interval rather than about "now". | Our own availability read for the same interval matches what they concluded. |
| Arranging the visitor | Whether they realize a created reservation is not yet binding, and whether they complete it to `CONFIRMED` without help. The two-step create-then-confirm is our main suspected stumbling point. | New reservation exists, state `Confirmed`, spot and interval as intended. |
| The driver who did not arrive | Whether they discover on their own that the spot becomes available again after a wait, what they expect to happen to the original booking, and whether they can give the spot to the waiting driver. Record their exact words about the first booking. | Availability for the remaining window returns `true`; the second driver's reservation reaches `Confirmed`; no two overlapping `Confirmed` rows for the spot. |
| The late driver | Whether they can tell that the late check-in is refused, and whether the refusal is comprehensible enough for them to explain it to the driver. | Check-in refused with `no_show`; R1 is `NoShow`; spot not `Occupied`. |
| Debrief (two questions) | 1. *"Where did you have to guess something that the system did not tell you?"* 2. *"On an ordinary working day, what would be missing here?"* | Their statements are recorded verbatim and kept separate from the verified technical state. |

### Limits of this method

A twenty-minute simulation with a shortened grace period is not production operation. We can see whether the workflow holds together for one person in one sitting; we cannot conclude anything about reliability, capacity, concurrency between several managers, or long-term quality. Specifically out of reach: the real fifteen-minute grace period as experienced in practice, the single-process `SpotLocks` limitation (ADR-006) which only shows up with multiple instances, and the overstay case — a driver who checks in and never checks out — which the product deliberately does not model (ADR-007) and which is recorded as a known limitation of release v0.3.0. Because the interface is Swagger rather than a product UI, usability difficulties we observe may belong to the tooling and must not be reported as defects of the domain logic.

---

## Before C12

- [x] Every method matches the real existing application — interface, operations and rules are the ones in Baseline v0.3.
- [x] Participant cards contain no hidden correct procedure and no oracle.
- [x] Internal expectations are fixed in advance; a claimed completion is always checked by readback.
- [x] The application and seed data can be prepared safely and reset — fresh database from migrations per session.
- [x] Limits of all four methods and of the proxy participant are stated.
- [x] The plan is stored under an identifiable version — tag `v0.3.0`.
- [x] **Actual results are empty (`NOT RUN`).**

Methods A and B still need to be filled in by their owner before this checklist is complete for the whole document.

**Method or methods that will actually be executed in C12:** to be confirmed by the teacher.
