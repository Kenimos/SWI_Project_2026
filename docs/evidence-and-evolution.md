# C01 Engineering Spike

Variant: **A — Persistence** (issue #1)

Question / unknown:
Can we store a `Reservation` through EF Core in a real SQLite database, read it back from another `DbContext` and get the same values (including state and times)? Does the whole chain packages → `DbContext` → migrations → `.db` file work, or do we hit a version problem (.NET 8 SDK vs. the global `dotnet-ef` 9.0.9)?

What we did:
- Added a minimal `Reservation` entity (`Id`, `SpotId`, `UserId`, `StartTime`, `EndTime`, `State`) and the `ReservationState` enum (`Draft`, `Confirmed`, `Cancelled`) to `backend/Domain/`.
- Added `ParkingDbContext` (`backend/Data/`); the state is stored as text (`HasConversion<string>()`). Registered it in `Program.cs` via `UseSqlite` with the connection string from `appsettings.json`.
- Generated a migration: `dotnet ef migrations add InitialCreate` (folder `backend/Migrations/`).
- Wrote two xUnit tests (`tests/ParkingReservation.Api.Tests`): each uses a temporary `.db` file, creates the schema via `Database.Migrate()`, stores a reservation in one `DbContext` and reads it in a second, new one.
- Manually ran `dotnet ef database update` against a real `parking.db` and inspected the schema with `sqlite3`.

Observed result:
- `dotnet test tests/ParkingReservation.Api.Tests` → `Passed! Failed: 0, Passed: 2, Skipped: 0, Total: 2`.
- Test 1: the stored reservation (`SpotId=42`, `UserId=7`, `State=Confirmed`, start/end in UTC) is loaded in a new context with the same values and `Id > 0` (assigned by the DB).
- Test 2: changing the state `Draft → Confirmed` and calling `SaveChanges()` is really persisted in the DB.
- `dotnet ef database update` succeeded (the global `dotnet-ef` 9.0.9 works with the EF Core 8.0.10 packages); the table `Reservations` (`Id` INTEGER PK AUTOINCREMENT, `SpotId`, `UserId`, `StartTime` TEXT, `EndTime` TEXT, `State` TEXT) and `__EFMigrationsHistory` were created.
- SQLite stores `DateTime` as TEXT; the tests keep times in UTC so the values come back exactly.

Decision / what changes because of the result:
- Persistence through EF Core + SQLite works; we stay with this stack (ADR-001 holds).
- The schema is managed only through EF migrations (`dotnet ef migrations add ...` / `database update`); `parking.db` is not committed, `Migrations/` is.
- Times are always stored and compared in UTC.
- The reservation state is stored as text for readability in the DB.
- *(state at the time of the C01 spike; foreign keys, `User`, `ParkingSpot` and the overlap check were added later, see ADR-003)* `SpotId` and `UserId` are plain numbers without foreign keys for now; the `ParkingSpot` and `User` entities will be added once the team agrees on the domain. The reservation overlap check (common rule) is **not** verified by this spike — it remains for later iterations (related to the selected future pressure Q).

## Evidence C02: specification → running application

*Added on 8 Dec 2026 to complete item 15 of the C02 assignment, which had been missing. The examples were executed on the historical C02 baseline itself, not on today's code.*

**Accepted baseline:** Specification Baseline v0.2 (`docs/specification.md`, approved by the team on 25 Oct 2026; v0.1 approved on 11 Oct 2026). Application commit **`45351cd`** (merge of C02 Part B), which is also the baseline the C06 assessment used.

**Demonstrated core operations:** OP-01 Create, OP-02 Check Availability, OP-03 Confirm, OP-04 Cancel and OP-05 Approve/Reject, through the HTTP API.

**Executed verification examples** (8 Dec 2026 09:15 UTC, `git worktree` of `45351cd`, .NET SDK 8.0.204, isolated SQLite created by that commit's migrations; seed: spot 1 `Standard`, spot 2 `Standard` with `RequiresApproval = 1`, spot 3 `EvCharging`; the baseline had no user table, an id > 0 counted as authorized). The final state was read back directly from SQLite.

| Operation | Positive example → observed | Negative / boundary example → observed |
|---|---|---|
| OP-01 Create | spot 1 [10:00, 11:00) → `201 Draft` | `start == end` → `400 invalid_interval`; EV spot with `vehicleIsElectric:false` → `400 spot_requires_eligibility` (BR-04) |
| OP-03 Confirm | R1 → `200 Confirmed`; R3 [11:00, 12:00) touching R1 → `200 Confirmed` (BR-01) | R2 [10:30, 11:30) overlapping R1 → `409 overlap`, R2 stays `Draft` (BR-02) |
| OP-02 Availability | [09:00, 10:00) → `available: true` | [10:30, 11:30) → `available: false`; reversed interval → `400 invalid_interval` |
| OP-04 Cancel | R1 → `200 Cancelled`; repeated → `200 Cancelled` (idempotent, BR-03) | `userId: 0` → `401 unauthorized` |
| OP-05 Approve/Reject | R4 on the approval spot: Confirm → `PendingApproval`, Approve → `Confirmed` (BR-05) | R5 overlapping R4: Approve → `409 overlap`, then Reject → `Rejected` (REQ-07) |

Readback: `1 Cancelled`, `2 Draft`, `3 Confirmed`, `4 Confirmed`, `5 Rejected`, no two overlapping `Confirmed` rows. Every observed result matches the expected result in the specification.

**Inconsistency found and how it was resolved:** Availability vs. Confirm — REQ-02 originally ignored `IsActive` while OP-03 rejected an inactive spot; resolved on 11 Oct 2026 by making an inactive spot always unavailable (`docs/specification.md`, section 4, commit `c9121dd`). A second inconsistency, Cancel after a concurrent Confirm, was found later by the C06 assessment (F1) and fixed in `eaae325`.

**Impact of the change (approval workflow):** Confirm and Cancel changed, Approve was added, Create and Availability stayed unchanged (`docs/specification.md`, section 5, impact analysis and "Impact of the C02 change").

**Remaining assumptions / unknowns at that baseline:** authorization scope (resolved in v0.2.1), approval window length (still a placeholder), Notification Service failure semantics, fairness among concurrent confirmations.

**Architecture drivers carried into C03:** concurrent confirmation must not violate BR-02 (process-local `SpotLocks`, future pressure Q); lazy expiry of `PENDING_APPROVAL` without a scheduler; Notification Service as a natural integration point for approve/reject/expiry.

**Application commit / tag:** `45351cd` (no tag existed at C02).

## C04 — Quality and Measurement Traceability

The supplied assessment form marks C04 as `N/A`: the provided exercise documents do not contain a corresponding C04 quality-and-measurement assignment. No project quality criterion or measurement target is invented here. This is a source-material limitation, not evidence that an unrequested project artifact was omitted.

## C03 — Architecture Evidence

Baseline: v0.2. The selected scenario is OP-03 Confirm Reservation with BR-01, BR-02, BR-05, and the related OP-04 race behavior.

The AS-IS trace, architecture drivers, alternatives, ADR-006, structural/runtime views, ownership, delta, and conformance rule are documented in `docs/architecture-and-decisions.md`. The main unresolved risk is that `SpotLocks` is process-local and therefore not sufficient for multi-instance deployment.

Behaviour evidence: existing C02 tests cover success, overlap, boundary touching, inactive spots, approval, expiry, cancellation, persistence, and same-spot concurrent confirmation. The strict Confirm/Cancel rule now has a focused regression test: a Cancel request that observed `DRAFT` returns `Conflict` when Confirm persisted `CONFIRMED` first.

Architecture conformance check: `bash scripts/check-architecture-conformance.sh` passed. The full .NET 8 test suite passed with 53 tests, 0 failures, and 0 skips, including HTTP integration tests through `WebApplicationFactory<Program>`.

## C05 — Detailed Design Verification Evidence

Selected unit: `ReservationService`, focused on `ConfirmReservationAsync` and `CancelReservationAsync`.

Derived verification includes lifecycle success, invalid state, overlap rejection, half-open interval boundaries, inactive spots, authorization failures, persistence of state changes, approval transitions, expiry, cancellation, and the strict Confirm/Cancel race. The detailed design and contract mapping are in `docs/architecture-and-decisions.md`.

Current verification status (C05, commit `eaae325`): the backend and test project compiled with .NET SDK 8 and the full suite passed with 53 tests, 0 failures, and 0 skips. After the v0.2.1 audit fixes the suite has 66 tests, see *C07 — Internal audit* below.

HTTP integration evidence: `ApiEndpointTests` uses `WebApplicationFactory<Program>` with temporary SQLite and verifies reservation creation, ownership authorization, area availability, and Approver-only area creation.

## Audit disposition

- AUD-10: README CP1 and implementation claims reconciled.
- AUD-11: README Definition of Done and current-status wording reconciled.
- AUD-12: ADR statuses reconciled with the current implementation.
- AUD-13: Evidence and presentation report the verified 53-test result.
- AUD-14: Current-branch evidence is accepted as sufficient; the external assessment form remains an unchanged historical artifact.
- AUD-15: Team approval of Specification Baseline v0.2 recorded in `docs/specification.md`.

## Current branch implementation evidence

The current branch adds persisted `User`/`UserRole`, `ParkingArea`, `ParkingAreaType`, and `ParkingSpotState`. Approvers can create areas and spots, manage `OUT_OF_SERVICE`/`FREE`, and perform reservation check-in/check-out. Drivers create reservations, and only the owning active Driver may confirm or cancel them.

The generated migration is `AddUsersParkingAreasAndSpotState`. No production database update was performed as part of this change.

## C07 — C06 findings disposition

The assessment by another team (Kirnig, Kalus, Gala, Carnevale) is in `docs/REPORT.md`. The assessed baseline was `45351cd`; the fixes are verified on `0f039b6`.

| Finding | Verify | Disposition | Closure evidence |
|---|---|---|---|
| F1: Cancel after a concurrent Confirm cancelled a confirmed reservation (contradiction OP-04 / BR-03) | VERIFIED FINDING (reproduced by inspection on `45351cd`) | ACCEPT. Strict interpretation: a Cancel that observed `DRAFT` and finds `CONFIRMED` after the lock returns `Conflict` | `eaae325`: `ReservationService.CancelReservationAsync`, test in `ReservationConfirmCancelTests.cs` (asserts `Conflict`), 53/53 passed |
| F2: `ParkingSpot` had no `State` although the documentation described the states | VERIFIED FINDING | ACCEPT. Spot state implemented | `eaae325`: `ParkingSpotState`, migration `AddUsersParkingAreasAndSpotState`, `ParkingAreaAndSpotStateTests.cs` |
| F3: C04 Quality & Measurement missing | REJECTED CANDIDATE (by the assessors and the team) | REJECT, no-change | C04 had no separate assignment, Q1–Q3 = N/A |

Open issues from the assessment: none of F1–F3 remains open. The `SpotLocks` risk (single instance only) remains consciously accepted in ADR-006.

## C07 — Internal audit of docs ↔ code consistency (27 Nov 2026)

After C06 we went through the whole project ourselves, comparing the specification, README and presentation with the code. Suspicious cases were verified through the running API (`dotnet run`, isolated SQLite) and by reading the state directly from the DB. Audited version `8a5b312` (tag `c08-before`). In terms of C07 B1 these are **defects/issues** (demonstrated nonconformity), not risks.

| ID | Claim (source) | Observed on `8a5b312` | Disposition | Closure evidence |
|---|---|---|---|---|
| D-01 | README: an `OUT_OF_SERVICE` spot "is never offered as available" | out-of-service → OP-02 `{"available":true}`, Confirm `Confirmed` 200, spot state overwritten to `Reserved`, restore then `invalid_state` | ACCEPT, fixed (BR-06) | `Out_of_service_spot_is_unavailable_and_cannot_be_confirmed` |
| D-02 | REQ-02: one availability rule | area availability ignored `IsActive` (a spot with `IsActive=0` reported as available), OP-02 ignored `OutOfService` | ACCEPT, fixed (one method `IsSpotAvailableAsync`) | `Spot_and_area_availability_agree_and_area_reports_reserved` |
| D-03 | README: the spot state matches the reservation | two `CONFIRMED` reservations on one spot, cancelling the first → spot `Free` → check-in of the second `invalid_state` 409 | ACCEPT, fixed (BR-07, `CheckedInAt`) | `Cancelling_one_reservation_keeps_check_in_of_another_possible` |
| D-04 | OP-02 v0.2: `PENDING_APPROVAL` does not block | pending set the spot to `Reserved`, Reject did not release it → out-of-service `invalid_state` | ACCEPT, fixed | `Pending_and_rejected_reservations_do_not_lock_spot` |
| D-05 | README: check-in = arrival for a confirmed reservation | check-in succeeded years before `start`; the following Cancel returned `invalid_state` (not in the spec); after check-out the reservation still blocked the window | ACCEPT, fixed (window `[start, end)`, state `Completed`) | `Check_in_only_inside_reservation_window` (4 boundaries), `Check_out_completes_reservation_and_releases_rest_of_window`, `Check_in_before_start_returns_outside_reservation_window` (HTTP) |
| D-06 | Spec: operations for spot management and check-in/out | implemented in `eaae325` without a specification; the authorization TBDs did not match the code | ACCEPT, added: spec v0.2.1 (section 0, BR-06, BR-07, OP-06, OP-07) | `docs/specification.md` section 6 |
| D-07 | Spec section 0: all times are UTC | a time with an offset (`+01:00`) was stored as local time | ACCEPT, fixed (`ToUtc`) | `Create_normalizes_local_time_to_utc` |
| D-08 | ADR-006 conformance rule | the script checked only `backend/Services` and its regex also matched `==` | ACCEPT, fixed | script exit 0 on a clean tree, exit 1 with a planted assignment |
| D-09 | README/presentation/evidence | the README described non-existent attributes (`location`, `spots`, composite ID), the presentation claimed "Physical state … verified", spec section 5 carried a "Draft" header, and the C01 spike paragraph was out of place in the evidence | ACCEPT, fixed | PR `fix/spot-state-audit` |
| D-10 | README: API | enums were accepted in JSON only as numbers; `dotnet ef` ignored `ConnectionStrings__DefaultConnection` | ACCEPT, fixed (`JsonStringEnumConverter`, design-time factory) | `Enum_values_are_accepted_as_strings` |

Migration `SpotStateSingleSourceAndCheckIn`:
- converts `IsActive=0` to `OutOfService`;
- changes `Reserved` to `Free`;
- adds `CheckedInAt` to a valid check-in;
- returns `Occupied` without a valid check-in to `Free`.

This is verified by `Migration_backfills_spot_state_and_check_in`, which migrates from the previous schema version with data.

Result after the fix: `dotnet test` **66 passed, 0 failed, 0 skipped**, the conformance script passed.

Consciously left open:
- a no-show still blocks the spot until `end`, which CR-01 addresses (C08);
- taking a spot out of service does not cancel its future `CONFIRMED` reservations (OP-06 assumption, related to the missing Notification Service);
- `RequiresApproval` cannot be set through the API;
- overstay is not modelled.

## C07 — Risk assessment

The scores use the C07 scale: likelihood (L) and impact (I) are each 1–3; priority is L × I (1–2 LOW, 3–4 MEDIUM, 6–9 HIGH). These are project-specific uncertainties, not the defects/findings listed above. Expected residual scores depend on the stated treatment; actual residual remains `NOT VERIFIED` until its effectiveness is evidenced. Owners and due dates were first recorded as "Project team" / TBD; on 8 Dec 2026 they were assigned to named members with the date of the team's final review before submission (2026-12-12), as C07 requires a concrete owner and date. The acceptance owner is Robin Tokarský as the release owner.

| ID / category and cause → uncertain event → consequence | Initial L × I / priority | Response, treatment, owner and acceptance | Expected residual | Actual residual | Trigger / contingency |
|---|---|---|---|---|---|
| **RISK-01 — Technical / quality.** `SpotLocks` is process-local → the application is run in multiple instances and separate locks allow concurrent confirmations to race → BR-02 may be violated and two drivers may be promised the same spot. ADR-004 records the single-instance limitation. | L=2, I=3 → **HIGH (6)**. Multiple instances are not part of the current baseline, but the lock does not coordinate them. | **MITIGATE:** keep this release to one application instance; before multi-instance operation, use a database-authoritative consistency boundary and verify it across instances. Treatment owner: Robin Tokarský (owner of ADR-006). Acceptance owner: Robin Tokarský. Due: 2026-12-12. | L=1, I=3 → **MEDIUM (3)**, conditional on enforcing single-instance operation. | **NOT VERIFIED** for deployment topology or cross-instance behavior. | Trigger: a second application instance is introduced or deployment scaling is requested. Contingency: block multi-instance rollout until the shared consistency boundary and concurrent integration test pass. |
| **RISK-02 — Scope / requirements.** The 15-minute `NoShowGraceMinutes` default is still to be confirmed with the parking manager → the operational grace period differs from the configured value → a spot may be released too early or remain blocked too long, requiring a policy change. The open decision is recorded in the specification and CR-01. | L=2, I=2 → **MEDIUM (4)**. The value is explicitly unresolved and affects spot allocation, but is configurable. | **MITIGATE:** obtain and record the parking manager's decision, then verify the agreed boundary and no-show behavior. Treatment owner: Jan Ječmínek (author of CR-01); decision dependency: parking manager. Acceptance owner: Robin Tokarský. Due: 2026-12-12. | L=1, I=2 → **LOW (2)** after a decision and verification. | **NOT VERIFIED**; the policy decision and operational validation are outstanding. | Trigger: the parking manager rejects the default, or pilot feedback shows premature/late release. Contingency: change the configured value only after documenting the decision and rerunning the boundary checks. |
| **RISK-03 — Security / privacy.** The API accepts caller-supplied `userId` / `approverUserId` and has no authentication → the service is exposed beyond a trusted local setting → a caller may act as another user or approver. The specification places external identity out of scope; no external deployment is evidenced. | L=1, I=3 → **MEDIUM (3)**. Likelihood is low only for the documented local/trusted use; impact would be high if exposed. | **AVOID:** keep the application restricted to a trusted local environment; do not expose it for real parking operations without an authentication decision and implementation. Treatment owner: Marek Šikula. Acceptance owner: Robin Tokarský. Due: 2026-12-12. | L=1, I=3 → **MEDIUM (3)** while exposure remains restricted; reassess if scope changes. | **NOT VERIFIED**; the deployment boundary has not been independently checked. | Trigger: binding to a public interface, external hosting, or use with real users. Contingency: disable external access until identity and authorization are addressed. |
| **RISK-04 — Release / operation.** The project pins direct package versions but has no NuGet lock file → a later restore resolves different transitive dependencies → a clean build or runtime behavior may differ from the recorded release evidence. The absence of a lock file is recorded in the C09 release record. | L=2, I=2 → **MEDIUM (4)**. Transitive resolution can vary across restores; a change could affect reproducibility without necessarily affecting the source code. | **MITIGATE:** enable and commit NuGet package locking, then verify restore/build/test from the locked dependency graph. Treatment owner: Robin Tokarský (release owner). Acceptance owner: Robin Tokarský. Due: 2026-12-12. | L=1, I=2 → **LOW (2)** after lock-file adoption and clean verification. | **NOT VERIFIED**; no lock file or locked restore evidence exists. | Trigger: a clean restore changes resolved transitive versions or fails. Contingency: restore from the last verified dependency set and investigate the change before release. |

The C09 clean-checkout attempt is recorded below. Build, tests, migrations and the API smoke examples passed after supplying .NET 8 and `dotnet-ef` 8.0.34; the README-only reproducibility gate remains blocked because README section 7 does not specify the required `dotnet-ef` version.

## C08 — Before baseline and test cases

> **The valid before baseline for CR-01 is tag `c08-before-v0.2.1`** (after the internal audit fixes); the TC re-run is below in *C08 — Re-run on `c08-before-v0.2.1`*. The following record from tag `c08-before` is the historical first run.

**Historical before baseline:** tag `c08-before` (code identical to `0f039b6`, spec Baseline v0.2 BR-01/BR-02/BR-03, ADR-004/ADR-006), schema `20261025151543_AddUsersParkingAreasAndSpotState`, runtime .NET SDK 8 (EF Core 8.0.10). The test DB was an isolated SQLite file created with `dotnet ef database update --connection "Data Source=<tmp>/tc.db"`, the application ran as `dotnet run --no-build --urls http://localhost:5299` with `ConnectionStrings__DefaultConnection` pointing to that file. No secrets. Seed: `Users(1, Driver)`, `Users(9, Approver)`, `ParkingAreas(1)`, `ParkingSpots(1, Standard, IsActive=1, RequiresApproval=0, Free)`. Before each TC the DB was restored from an empty post-migration copy. Executed 27 Nov 2026 ~16:23 UTC by Jan Ječmínek.

The authoritative state is read directly from SQLite (`sqlite3`), not only from the HTTP response. BR-02 control query:
`SELECT count(*) FROM Reservations a JOIN Reservations b ON a.Id<b.Id AND a.SpotId=b.SpotId AND a.State='Confirmed' AND b.State='Confirmed' AND a.StartTime<b.EndTime AND b.StartTime<a.EndTime;`

### C08 / TC-C08-01 — adjacent reservations can both be confirmed

Test basis: BR-01 (`[start, end)`), BR-02, OP-03 @ v0.2. Risk: N/A.

| # | Action / input | Expected BEFORE execution | Actual AFTER execution | Evidence |
|---|---|---|---|---|
| 1 | Reset DB, seed; Create + Confirm B1 [10:00, 11:00), Create B2 [11:00, 12:00) (2030-01-01, UTC) | B1 `Confirmed`, B2 `Draft` | `{"id":1,"state":"Confirmed"}`, `{"id":2,"state":"Draft"}` | curl output |
| 2 | Readback from the DB | `1 Confirmed 10–11`, `2 Draft 11–12` | `1\|1\|10:00\|11:00\|Confirmed`, `2\|1\|11:00\|12:00\|Draft` | sqlite3 |
| 3 | `POST /reservations/2/confirm {"userId":1}` | success | `{"id":2,"state":"Confirmed"}` HTTP 200 | curl |
| 4 | Readback from the DB + BR-02 query | both `Confirmed`, 0 overlaps | both `Confirmed`, `confirmed_overlaps = 0` | sqlite3 |
| 5 | Repeatability | reset from the empty DB copy | done (same empty copy used for TC-02) | — |

Result: **PASS**.

### C08 / TC-C08-02 — an overlapping confirmation is rejected

Test basis: BR-02, OP-03 failure outcome `overlap` @ v0.2. Risk: double booking (pressure Q).

| # | Action / input | Expected BEFORE execution | Actual AFTER execution | Evidence |
|---|---|---|---|---|
| 1 | Reset DB, seed; Create + Confirm B1 [10:00, 11:00), Create B2 [10:30, 11:30) | B1 `Confirmed`, B2 `Draft` | `Confirmed`, `Draft` | curl |
| 2 | Readback from the DB | they overlap in time, only B1 is confirmed | `1 Confirmed 10:00–11:00`, `2 Draft 10:30–11:30` | sqlite3 |
| 3 | `POST /reservations/2/confirm {"userId":1}` | rejected as `overlap` (409) | `{"error":"overlap"}` HTTP 409 | curl |
| 4 | Readback after the attempt | B1 unchanged, B2 **not** `Confirmed`, 0 overlaps | B1 `Confirmed`, B2 `Draft`, `confirmed_overlaps = 0` | sqlite3 |
| 5 | Repeatability | reset from the empty copy | done | — |

Result: **PASS**. Limitation: the test runs a single request; concurrent Confirms are covered by the concurrency unit test in `ReservationConfirmCancelTests.cs`.

### C08 / TC-C08-03 — probe of the current no-show behavior (motivation for CR-01)

Test basis: behavior of baseline v0.2, not a new requirement. It shows the limitation described in CR-01.

Setup: written directly to the DB, because a reservation with `start` in the past cannot be confirmed through the API: B1 `Confirmed` [2026-11-27 14:00, 20:00) without check-in, spot `Reserved`. Run at 16:23:51 UTC, i.e. 2 h 23 min after `start`.

| # | Action | Observed |
|---|---|---|
| 1 | `GET /parking-spots/1/availability?start=17:00&end=18:00` | `{"available":false}`: spot blocked |
| 2 | Driver `POST /reservations/1/cancel` | `{"error":"too_late"}` HTTP 409 (BR-03) |
| 3 | Approver `POST /reservations/1/check-in` | `{"id":1,"state":"Occupied"}` HTTP 200: check-in has no time limit |
| 4 | Readback | `Confirmed`, spot `Occupied` |

Conclusion: a no-show cannot be resolved in the system at all; the spot stays blocked until `end`. This is the starting point for CR-01 (`docs/intent-and-change.md`).

**Note for C09 (reproducibility):** `ParkingDbContextFactory` (design-time) had `Data Source=parking.db` hard-coded, so `dotnet ef database update` ignored `ConnectionStrings__DefaultConnection` and another DB needed `--connection`. The README examples with a manual `INSERT INTO ParkingSpots` did not work on this baseline: `AreaId`/`State` and the users were missing. Fixed in the README in tag `c08-before` and verified by running the whole procedure on a clean DB.

## C08 — Re-run on `c08-before-v0.2.1`

Why again: the internal audit (D-01 to D-10) changed the spot-state and check-in code, so CR-01 is analysed against the fixed version. Procedure and oracle are the same as above. The seed has no `IsActive` column, which the migration removed. Schema `20261127163915_SpotStateSingleSourceAndCheckIn`; the test DB was created with `ConnectionStrings__DefaultConnection=... dotnet ef database update` (without `--connection`, which also verified fix D-10). Executed 27 Nov 2026 16:44 UTC by Jan Ječmínek, code of branch `fix/spot-state-audit`.

| TC | Expected (unchanged from the first run) | Actual | Result |
|---|---|---|---|
| TC-C08-01 | B2 [11:00, 12:00) is confirmed, both `Confirmed`, 0 overlaps | `{"id":2,"state":"Confirmed"}` 200; readback both `Confirmed`, spot `Free` (Reserved is no longer stored), `confirmed_overlaps = 0` | **PASS** |
| TC-C08-02 | B2 [10:30, 11:30) rejected, B2 stays `Draft`, 0 overlaps | `{"error":"overlap"}` 409; readback B1 `Confirmed`, B2 `Draft`, `confirmed_overlaps = 0` | **PASS** |

**TC-C08-03 (no-show probe) on v0.2.1:** B1 `Confirmed` [14:00, 19:00) without check-in, run at 16:44 UTC.
- Availability [17:00, 18:00) returns `{"available":false}`.
- The driver's Cancel returns `too_late` 409.
- Check-in ~2 h 44 min after the start succeeds (`Occupied`, `CheckedInAt` stored).

The CR-01 limitation therefore persists on the fixed baseline: the system cannot detect a no-show; check-in is allowed during the whole window `[start, end)`.

**Audit probes on the fixed version** (same steps as during the audit):
- D-01: out-of-service leads to OP-02 `available:false`, Confirm `spot_inactive` 409 and restore 200.
- D-05: check-in in 2026 for a reservation in 2030 returns `outside_reservation_window` 409.
- D-04: Reject followed by out-of-service returns 200.
- D-02: the area reports `Free/true`, `Reserved/false` and `OutOfService/false`.

---

## C09 — CR-01 implementation and verification (29 Nov 2026)

Implemented from the CR-01 Change Card accepted on 29 Nov 2026, option A: items 1 to 4 of its *smallest change* list. No migration was needed — `Reservation.CheckedInAt` and the enum-as-text mapping already arrived with v0.2.1, so `NO_SHOW` is only a new value of an existing TEXT column.

### Gap in the impact analysis, found during implementation

AC-05 of the card states that the existing tests keep their results. Two of them do not. Both changes follow from the change itself rather than from a defect in it, but the *Tests/integration/risks* dimension of the card should have listed them.

| Test | What AC-05 assumed | What BR-08 actually does | Decision |
|---|---|---|---|
| `Check_in_only_inside_reservation_window`, data point +59 min | a check-in anywhere in `[start, end)` succeeds | the successful part of the window shrank to `[start, start + G)` | the data point moved to +14 min; everything from `start + G` on is covered by TC-C09-02 and TC-C09-03. The boundaries at -1 and +60 min are unchanged |
| `Availability_overlapping_confirmed_reservation_is_unavailable` | a `CONFIRMED` fixture always blocks | the fixture set `FakeClock` to the real `DateTime.UtcNow` while its reservation is dated 2026-10-01, so under BR-08 that fixture is a no-show and stops blocking | the clock is fixed at 2026-10-01 09:00, which keeps the OP-02 verification example of the specification intact and removes the dependency on the wall clock |

The second one is a latent test defect older than CR-01: a real clock combined with fixtures dated in the past was harmless only while availability ignored the current time. Trigger recorded for the future: every new time-dependent rule makes such fixtures unreliable, so new tests fix the clock explicitly. This is also why the no-show grace period is a required constructor parameter of `ReservationService` — each test has to state the value it verifies instead of inheriting a hidden default.

### C09 — Integration, CI and Release Record

Structure follows the template of the C09 assignment.

**C08 Change Card and reviewed ACCEPT/NO_CHANGE/REJECT rationale:** CR-01 in [intent-and-change.md](intent-and-change.md), card status ACCEPTED, option A (lazy detection in the blocking predicate). Reviewed and accepted by Robin Tokarský on 29 Nov 2026, sign-off commit `2c10a69`. Rationale: option A meets every acceptance condition with the smallest change inside the existing owner of the decision and reuses the lazy-expiry pattern already proven for REQ-08.

**Before and after commit/tag:** before `eee5953`, tag `c08-before-v0.2.1`. After: **`14bf633`**, the merge of `feature/c09-no-show` into `main`, tagged **`v0.3.0`**. Implementation commit `73d5361`; branch head at the time of the local verification run `998a1c8`, whose tree differs from `73d5361` only by the CI workflow file.

**Affected claims/new AC and unchanged regression basis:** new rule BR-08 and revised REQ-11 (specification Baseline v0.3, section 7). AC-01 to AC-04 of the card are implemented as TC-C09-01 to TC-C09-04. Unchanged regression basis: AC-05 of the card, TC-C08-01, TC-C08-02 and the 66-test suite of v0.2.1 — with the two documented exceptions in *Gap in the impact analysis* above.

**Changed code/data/config/ADR and justified N/A:**

| Dimension | What changed, or why N/A |
|---|---|
| Business rule / state | BR-08 added; new terminal reservation state `NO_SHOW` |
| Application code | `ReservationState`, `ParkingSpotOperationError`, `ReservationService` (blocking predicate and check-in), `Program.cs` (configuration and error mapping) |
| Interface | `POST /reservations/{id}/check-in` gains the outcome `no_show` with status 409. No signature change. The availability endpoints change semantics only |
| Configuration | new key `Reservations:NoShowGraceMinutes`, in minutes, default 15 |
| Data / schema / migration | **N/A** — `NO_SHOW` is a new value of the existing `Reservations.State` TEXT column and `CheckedInAt` already arrived with v0.2.1, so there is no migration and no data backfill |
| ADR | **N/A** — the decision owner stays `ReservationService` (ADR-006) and the occupancy model stays as in ADR-007; the change needed no new architectural decision |
| Notification Service | **N/A** — no write path to it exists; the boundary is only defined |

**Peer review: reviewer, challenged assumption, disposition:** the Change Card was peer-reviewed in C08 by Robin Tokarský — challenged assumption: the card treated the no-show deadline and check-in as independent, although a check-in refused with `spot_unavailable` still runs into the deadline; disposition ACCEPT with that limitation recorded and given a trigger. **The C09 diff was peer-reviewed after the merge by Jan Ječmínek on 29 Nov 2026: APPROVE**, see *C09 — Peer review of the diff* below.

**Executed checks.** One run of the whole suite, 29 Nov 2026, by Robin Tokarský. Code of commit `998a1c8` on `feature/c09-no-show` (implementation `73d5361`; the documentation commit that carries this record came afterwards and changes no code). Environment: WSL2 Ubuntu on Windows, .NET SDK 8.0.425, SQLite. Commands and exit codes: `dotnet test tests/ParkingReservation.Api.Tests` → `Passed! Failed: 0, Passed: 74, Skipped: 0`, exit code 0; `bash scripts/check-architecture-conformance.sh` → `Architecture conformance passed`, exit code 0. Zero failures in that run is what makes every single verdict below a PASS. Expected values were fixed in the Change Card before the implementation and were not derived from the code.

| Test ID | Independent accepted oracle | Exact command / data | Expected | Actual | Verdict | Evidence |
|---|---|---|---|---|---|---|
| TC-C09-01 (AC-01) | card AC-01 | suite run above; `NoShowTests.Check_in_just_before_grace_elapses_succeeds`; B1 `CONFIRMED` [10:00, 12:00), spot `FREE`, clock 10:14:59 | check-in succeeds, spot `OCCUPIED`, reservation stays `CONFIRMED`, `CheckedInAt` = 10:14:59 | all assertions held | **PASS** | 74 passed / 0 failed, exit 0 |
| TC-C09-02 (AC-03) | card AC-03, boundary `>=` as in REQ-08 | `NoShowTests.Check_in_at_or_after_grace_is_refused_and_stores_no_show(0, 0)`; same fixture, clock 10:15:00 | refused with `no_show`; read back through a new `DbContext` the reservation is `NO_SHOW`, spot `FREE`, `CheckedInAt` null | all assertions held | **PASS** | as above |
| TC-C09-03 (AC-02) | card AC-02 | `NoShowTests.Check_in_at_or_after_grace_is_refused_and_stores_no_show(0, 1)`; same fixture, clock 10:15:01 | refused with `no_show`, reservation `NO_SHOW`, spot `FREE` | all assertions held | **PASS** | as above |
| TC-C09-04 (AC-04) | card AC-04 | `NoShowTests.No_show_stops_blocking_and_the_rest_of_the_window_can_be_confirmed`; B1 `CONFIRMED` [10:00, 12:00) without check-in, B2 `DRAFT` [11:00, 12:00), clock 10:20 | availability for [11:00, 12:00) is `true`, B2 confirms, B1 never blocking together with B2 | all assertions held; B1 remains stored as `CONFIRMED`, which option A accepts | **PASS** | as above |
| TC-C09-05 (AC-05) | card AC-05 | `NoShowTests.Checked_in_reservation_keeps_blocking_the_rest_of_its_window`; B1 checked in at 10:05, B2 `DRAFT` [11:00, 12:00), clock 10:20 | Confirm of B2 rejected with `overlap`, B2 stays `DRAFT` | all assertions held | **PASS** | as above |
| C08 regression TC-C08-01 | C08 oracle: adjacent intervals can both be confirmed, 0 overlapping `CONFIRMED` | automated equivalent `ReservationConfirmCancelTests.Confirm_succeeds_when_intervals_only_touch_at_boundary` in the same run | boundary-touching intervals both confirm | unchanged result | **PASS** | as above. The original manual curl and SQL probe of C08 was not re-run; the automated equivalent covers the same oracle |
| C08 regression TC-C08-02 | C08 oracle: an overlapping confirmation is rejected and B2 stays `DRAFT` | automated equivalent `ReservationConfirmCancelTests.Confirm_rejected_when_overlaps_existing_confirmed_reservation` in the same run | `overlap`, B2 stays `DRAFT` | unchanged result | **PASS** | as above, same note |
| Full regression suite | the accepted behavior of v0.2.1 | `dotnet test tests/ParkingReservation.Api.Tests` | no failure; 66 tests before the change, 8 added | 74 passed, 0 failed, exit 0 | **PASS** | as above |
| ADR-006 conformance | lifecycle state is assigned only in `ReservationService` | `bash scripts/check-architecture-conformance.sh` | exit 0 | `Architecture conformance passed`, exit 0 | **PASS** | as above |
| CI run of the three checks above | the same checks, on a runner instead of a laptop | `.github/workflows/ci.yml`, triggered by pull request #6 | build, the whole suite and the conformance script all green on a Linux runner | four runs, all **Success**: #1 on `f2371cc`, #2 on `a98e41a` and #3 on `9367605` from the pull request, and #4 on the merge commit `14bf633` on `main` through the `push` trigger | **PASS** | [run #1](https://github.com/Kenimos/SWI_Project_2026/actions/runs/46281696734), [run #2](https://github.com/Kenimos/SWI_Project_2026/actions/runs/46284419542), [all runs](https://github.com/Kenimos/SWI_Project_2026/actions/workflows/ci.yml). The repository is public, so the step logs are visible to any signed-in GitHub user (correction of 8 Dec 2026: an earlier version of this record said only members could see them) |
| Independent clean checkout | README section 7 followed in a fresh local worktree at `v0.3.0` | Marek Šikula, 5 Dec 2026 | build, tests, migrations and API smoke examples pass using .NET SDK 8.0.428 and `dotnet-ef` 8.0.34 | build succeeded (0 warnings/errors); 74/74 tests passed; all migrations applied; README endpoint examples returned the documented results, with the noted check-in/check-out outcomes | **BLOCKED** | The tagged README was unpinned. The current branch now documents `dotnet-ef` 8.x, but `v0.3.0` is unchanged; reproduce a future candidate containing the correction. |

**Actual integration boundary and committed-state check:** every test runs against a real SQLite database file in the temp directory, created by `Database.Migrate()` — not an in-memory provider and not a mocked repository. For every stateful claim the committed state is read back through a **separate** `ParkingDbContext` (`ReadReservationAsync`, `ReadSpotAsync`), so a verdict never rests on the tracked in-memory entity. `ApiEndpointTests` additionally crosses the HTTP boundary through `WebApplicationFactory<Program>` against its own database file, which is where the `no_show` 409 mapping is exercised end to end.

**Dependency lock, runtime, DB schema, nonsecret config:** runtime .NET 8 (`net8.0`); the verification run used SDK 8.0.425. Dependencies are pinned to exact versions in the two project files: EntityFrameworkCore.Sqlite and .Design 8.0.10, AspNetCore.OpenApi 8.0.4, Swashbuckle.AspNetCore 6.4.0, xunit 2.5.3, NET.Test.Sdk 17.8.0, AspNetCore.Mvc.Testing 8.0.4, coverlet.collector 6.0.0. **There is no NuGet lock file**, so a later restore can still resolve different transitive versions — committing `packages.lock.json` with `RestorePackagesWithLockFile` would close that gap; recorded as a residual risk, not fixed in this release. Schema: unchanged, newest migration `20261127163915_SpotStateSingleSourceAndCheckIn`. Nonsecret configuration: `ConnectionStrings:DefaultConnection`, `Reservations:ApprovalWindowHours`, `Reservations:NoShowGraceMinutes`. The project uses no secrets and no authentication, so no secret variables are part of this evidence.

**Independent clean-checkout attempt, environment and exact commands (5 Dec 2026):** Ubuntu 24.04, x64; the host initially had only SDK 10.0.403 and .NET 9/10 runtimes, and `dotnet ef --version` failed because the tool was absent. The tag `v0.3.0` was available locally at `14bf633`. To avoid cloning/fetching, a detached worktree was created outside the repository: `git -C /workspaces/codespaces-blank/project/SWI_Project_2026 worktree add --detach /tmp/SWI_Project_2026_v0.3.0_clean v0.3.0`. With approval, the SDK was installed under `/tmp/dotnet8` using `curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh` and `bash /tmp/dotnet-install.sh --channel 8.0 --install-dir /tmp/dotnet8`. Global `dotnet-ef` 8.0.34 was installed with `DOTNET_ROOT=/tmp/dotnet8 PATH=/tmp/dotnet8:/home/codespace/.dotnet/tools:$PATH /tmp/dotnet8/dotnet tool install --global dotnet-ef --version '8.*'`; the README's unpinned tool-install command was not used. Subsequent .NET commands used `DOTNET_ROOT=/tmp/dotnet8` and `PATH=/tmp/dotnet8:/home/codespace/.dotnet/tools:$PATH`. From the worktree, `cd backend && dotnet restore` succeeded. An initial `dotnet restore` from the repository root failed with `MSB1003` because there is no project/solution file there; the README specifies `backend/`, so the documented working-directory command succeeded. `dotnet build backend` succeeded with 0 warnings and 0 errors; `dotnet test tests/ParkingReservation.Api.Tests` passed 74/74. `cd backend && dotnet ef database update` applied all five migrations. `cd backend && dotnet run --urls http://localhost:5299` started the API; the host logged `Failed to determine the https port for redirect`. The README's fixed-port Swagger request returned HTTP 301 and following its redirect returned HTTP 200 at `/swagger/index.html`.

The README examples then produced: driver/approver seed completed; area `1` and spot `1` (`Free`) created; reservation `1` created as `Draft`, availability returned `true`, confirmation returned `Confirmed`, and cancellation returned `Cancelled`; approval-required spot `2` created and its reservation transitioned `Draft` → `PendingApproval` → `Confirmed`; spot `1` transitioned to `OutOfService` and back to `Free`; check-in of the future 2030 reservation returned `outside_reservation_window`, and the subsequent check-out returned `invalid_state` because that reservation had not been checked in. The application was stopped after the smoke run. No project-source files were changed by the worktree reproduction.

**Reproducibility disposition:** the executed application checks passed, but the C09 clean-checkout gate is **BLOCKED**, not PASS: the README at tag `v0.3.0` has an unpinned global-tool install instruction, while this successful run required `dotnet-ef` 8.0.34. The assignment requires an undocumented setup requirement to be treated as FAIL/BLOCKED and corrected in the README, rather than claimed as reproducible.

**README follow-up after the tagged run:** the current branch now pins `dotnet-ef` to 8.x in README section 7 (`dotnet tool install --global dotnet-ef --version '8.*'`), matching the project's EF Core 8 packages. This change is not present in the immutable `v0.3.0` tag and does not change that tag's **BLOCKED** result. A future release candidate containing the documentation correction must be identified and independently reproduced before its release gate can pass.

**CI job or local automated script and actual log:** `.github/workflows/ci.yml` runs on pull request and on push to `main`: checkout, `actions/setup-dotnet` 8.0.x, `dotnet build backend`, `dotnet test tests/ParkingReservation.Api.Tests --verbosity normal`, `bash scripts/check-architecture-conformance.sh`.

First run: **Success**, triggered by pull request #6 on commit `f2371cc`, 34 s total, job `build-and-test` 31 s — [run #1](https://github.com/Kenimos/SWI_Project_2026/actions/runs/46281696734). All runs of this workflow: <https://github.com/Kenimos/SWI_Project_2026/actions/workflows/ci.yml>. The automation is therefore proven, not merely written; the same three checks were also executed locally, with the commands and exit codes recorded above.

Run #1 also produced one annotation, which is recorded here because the workflow is part of this release: `actions/checkout@v4` and `actions/setup-dotnet@v4` target Node.js 20, which GitHub has deprecated, and the runner was forcing them onto Node.js 24. Nothing failed, but the warning belonged to a workflow written in this release, so both actions were raised to their current majors, `checkout@v7` and `setup-dotnet@v6`, after checking in the GitHub API that both tags exist rather than assuming it. Run #2 confirms the raise: **Success** in 38 s and **no annotations at all**, so the deprecation warning is gone.

One incident during this work is worth recording, because it is the mirror image of the assignment's warning that green CI proves only the checks that actually ran. After the C11 validation plan was pushed to `main`, it edited the same README block as this branch, so pull request #6 became `mergeable: false` / `mergeable_state: dirty`. GitHub then could not build the merge ref for the `pull_request` event: it created a check suite for the new head commit and left it `queued` indefinitely, with no workflow run ever appearing. For twenty minutes this was indistinguishable from a slow queue, and nothing in the pull request said "conflict" where CI status is displayed. The lesson for this project: **a missing run does not announce itself**, so before trusting the absence of a red check, confirm that a run exists for the exact head commit. `main` was merged into the branch and the conflict resolved by keeping both README lines, after which run #2 started within seconds.

**Independent reproducer, exact steps and outcome:** attempted by Marek Šikula on 5 Dec 2026; see the environment, commands and observed results above. The functional checks passed only after installing `dotnet-ef` 8.0.34, a required version not specified by the README at tag `v0.3.0`, so that tag's clean-checkout result is **BLOCKED** under the assignment's README-only criterion. The current branch's README now documents the 8.x tool; the release owner must decide whether to prepare a new candidate and repeat the reproduction against it.

**Artifact identity/file/hash/tag and migration assumptions:** `backend/bin/Debug/net8.0/ParkingReservation.Api.dll`, built by `dotnet build backend`; the artifact of the release is the one built from `14bf633`, the merge commit tagged `v0.3.0`, which the CI run #4 on `main` also built and tested. No build-time version stamping is configured, so the assembly carries the default `1.0.0.0` and the artifact is identified by its source commit, not by its own version — residual risk. Migration assumptions: none new; a database already at `20261127163915_SpotStateSingleSourceAndCheckIn` is compatible as it stands, and a fresh database is created by `dotnet ef database update`.

**Rollback/recovery limitation, residual risks:**

1. Rollback is not symmetric. The previous release cannot read a `NO_SHOW` value of `Reservations.State`, so rolling the application back requires rewriting those rows to `CONFIRMED` first. The schema needs no rollback. **This recovery path has not been tested.**
2. Option A updates the stored state lazily, so a reservation can be stored as `CONFIRMED` and not be blocking. Availability stays correct because the predicate decides it, but a report written against the stored state would be wrong. The trigger for reconsidering option B is in the card.
3. A check-in refused with `spot_unavailable`, because the previous driver of the spot never checked out, still runs into the no-show deadline — overstay is deliberately not modelled (ADR-007). Recorded with a trigger in the card and pinned by the test `Known_limitation_check_in_blocked_by_an_overstay_still_becomes_a_no_show`.
4. `G = 15 min` is an agreed default, not an agreed business rule; the value is still to be confirmed with the parking manager.
5. No dependency lock file and no artifact version stamping, as described above. The CI workflow pins its actions by major version only, so a future patch of `checkout` or `setup-dotnet` is picked up without review — the usual trade-off against pinning by commit SHA.
6. `SpotLocks` remains single-process (ADR-006), so none of this holds across multiple application instances. Unchanged by this release and documented, not newly introduced.
7. *(added by the C09 peer review)* CR-01 assumes that the Approver records a check-in for every vehicle that arrives. A forgotten check-in turns the reservation into a no-show at `start + G` while the car is on the spot, and the spot can then be confirmed for someone else. Accepted as an operational assumption for v0.3. Owner: Jan Ječmínek. Trigger: a report of two vehicles assigned to one spot, or check-in being done after the fact.

**Release decision READY/CONDITIONAL/HOLD, owner, rationale:**

**CONDITIONAL.** Owner: Robin Tokarský, 29 Nov 2026.

Rationale: every accepted acceptance condition and the whole regression basis were executed against a real database boundary with committed-state verification, and all of them passed; CI has run and passed twice on the pull request; the schema and the interface are backward compatible and no deployment step is needed. The decision is not READY because the C09 clean-checkout gate has not passed:

1. ~~the C09 diff has not been peer-reviewed~~ — **satisfied.** Reviewed by Jan Ječmínek on 29 Nov 2026, disposition APPROVE (see *C09 — Peer review of the diff*);
2. ~~the CI workflow has never run~~ — **satisfied.** Runs #1 and #2 both passed, the second one after the action versions were raised (see above). Later runs of the same unchanged workflow are repetitions of this evidence, not new evidence;
3. the independent clean-checkout attempt on 5 Dec 2026 passed build, tests, migrations and API smoke checks only after installing `dotnet-ef` 8.0.34, which is not specified in README section 7; it is **BLOCKED** under the README-only criterion.

The tag `v0.3.0` is applied to the merge commit `14bf633`, so that part of the gate is closed. The C09 release decision remains recorded as **CONDITIONAL** by its owner, Robin Tokarský. This attempt meets the release record's stated HOLD trigger (the clean checkout needed an undocumented tool-version constraint); the release owner must confirm or revise the release disposition after the README correction and repeat run. No release decision is changed by this evidence update.

### C09 — Peer review of the diff

Reviewer: **Jan Ječmínek**, 29 Nov 2026. Scope: the merged diff `eee5953..14bf633` (implementation `73d5361`, tests, spec Baseline v0.3, README, CI workflow, release record). The review was done after the merge, because pull request #6 was merged before the review; the release decision stayed CONDITIONAL until now, so nothing was released on an unreviewed diff. The tag `v0.3.0` was likewise applied before this review: a tag identifies a release *candidate*, not a released version. What releases anything is the decision below, and it is still CONDITIONAL.

Method: the diff was read against AC-01 to AC-05 of the Change Card, the failure paths of OP-07 and the two changed existing tests. On `14bf633` the suite and the conformance script were re-run locally (macOS, .NET SDK 8): `dotnet test tests/ParkingReservation.Api.Tests` → 74 passed, 0 failed; `bash scripts/check-architecture-conformance.sh` → passed.

| # | Checked | Result |
|---|---|---|
| 1 | Blocking predicate | `r.StartTime > now - G` is the same as `now < start + G`. At exactly `start + G` the reservation no longer blocks, which matches the `>=` of the check-in guard and of REQ-08. Correct |
| 2 | Concurrency | Check-in, Confirm and Approve on the same spot take the same `SpotLocks` lock, so no-show detection and an overlapping Confirm cannot interleave. Correct for the single-instance baseline (ADR-006) |
| 3 | Order of checks in check-in | the window check comes before the no-show check, as the v0.3 OP-07 addendum specifies. Correct |
| 4 | Changed test `Check_in_only_inside_reservation_window` | accepted. The narrowing of the successful check-in to `[start, start + G)` was already in the Impact Matrix of the card (Spec/BR/state row). The sentence in AC-05 that the existing tests do not change was an overstatement by the card's author; an erratum was added under the AC table of the card |
| 5 | Changed test `Availability_overlapping_confirmed_reservation_is_unavailable` | accepted. A latent defect of the test (wall clock with a fixture dated in the past), only revealed by BR-08 |
| 6 | Stored state after the window | a reservation whose first check-in attempt comes at or after `end`, or never comes, stays stored as `CONFIRMED`. No change: covered by residual risk 2 and by the option A decision |
| 7 | **Challenged assumption** | CR-01 assumes that every arriving vehicle is checked in by the Approver. If a check-in is forgotten, the spot is released while the car is on it. Disposition: accepted for v0.3 as an operational assumption, recorded as residual risk 7 with an owner and a trigger |
| 8 | Residual risk 3 (overstay → no-show) | **decision: a follow-up change (CR-02) after C09**, not a guard inside C09. C09 stays the smallest approved change; the limitation keeps its test and its trigger in the card |

**Disposition: APPROVE.** Item 1 of the release gate is satisfied. The release decision itself stays with its owner (Robin Tokarský); the only missing evidence for READY is the independent clean checkout (item 3).

## Review of PR #4 — findings R-01 to R-06 and disposition (29 Nov 2026)

Robin Tokarský reviewed and merged PR #4 (merge `eee5953`) with six findings, none blocking. Disposition by Jan Ječmínek, the author of the audit fixes. The fixes land on `main` after `v0.3.0`: the `v0.3.0` artifact is unchanged and the fixes go into the next release.

| ID | Finding | Verified | Disposition | Closure evidence |
|---|---|---|---|---|
| R-01 | The `ParkingSpot.IsActive` setter wrote `State` in `Domain/ParkingSpot.cs`, which the conformance script could not see (its regex required `x.State =`). The setter also switched `Occupied` straight to `OutOfService`, which OP-06/REQ-10 forbid | VERIFIED (only tests used the setter) | ACCEPT, fixed: `IsActive` is read-only, tests set `State` directly, and the script also detects a bare `State =` assignment in entity code (`Contracts/` excluded: result DTO initializers) | script exit 0 on the clean tree, exit 1 with the old setter planted back; full suite passes |
| R-02 | The OP-02 addendum contradicted itself ("for the interval" vs. "OCCUPIED as stored"): a future interval on an occupied spot returned `state: Occupied`, `available: true` | VERIFIED | ACCEPT, fixed: one method `GetSpotStateForIntervalAsync` decides both the reported state and availability (`available` = state is `FREE`); spec wording corrected with verification examples | `Area_reports_occupied_only_for_an_interval_containing_now` (3 cases; on the old code 2 of them fail: `Occupied` instead of `Reserved` and `Free`) |
| R-03 | The backfill of migration `SpotStateSingleSourceAndCheckIn` compares against `strftime('now')`, so its result depends on when it runs | VERIFIED | ACCEPT as a known limitation, no code change: the migration is released in `v0.3.0` and already applied on the members' databases, and changing an applied migration would make databases diverge. Only rows with an `Occupied` spot at migration time are affected (development data) | this record, ADR-007 status |
| R-04 | `Down()` of the same migration is lossy | VERIFIED | ACCEPT as a known limitation: `Down()` restores `IsActive` from `OutOfService`, but `Reserved` cannot come back (it is no longer stored) and `Completed`/`NoShow` values stay, which older code cannot read. Rolling the schema back below this migration needs a manual data rewrite and **has not been tested** | this record, ADR-007 status |
| R-05 | Defect counts did not match: spec §6 said five, the evidence lists D-01 to D-10 | VERIFIED | ACCEPT, fixed: spec §6 now says ten defects, five behavior defects in the code (D-01 to D-05) and five in specification, time handling, tooling and documentation (D-06 to D-10) | `docs/specification.md` section 6 |
| R-06 | Section 3d stood before 3c in the specification | VERIFIED | ACCEPT, fixed: 3c (Cancel) now comes before 3d (Confirm/Approve); names unchanged, so existing references stay valid | `docs/specification.md` section 3 |

Verification after the fixes: `dotnet test tests/ParkingReservation.Api.Tests` → **77 passed, 0 failed** (3 new cases for R-02); conformance script passed.

## C10 — Operational logging

The API uses `ILogger<ReservationService>` for reservation outcomes and an application middleware for provider-level database failures. Each process start emits an Information-level startup message. A reservation confirmed or submitted for approval emits Information; a confirmation rejected for overlap emits Warning. Database query failures and database write failures emit Error and are rethrown, preserving the failing request outcome. Database failure entries include the HTTP method and exception type only; they exclude request paths and exception details. Reservation outcome logs include reservation and spot IDs, but not user IDs or request bodies.

**Isolated verification:** the confirmation and overlap tests assert the corresponding levels/messages. The successful confirmation test reads the persisted state through a separate `ParkingDbContext`; existing tests use unique disposable SQLite files under the system temp directory. The database-failure middleware tests inject direct and EF-wrapped provider exceptions, assert Error logging, and verify that the original exception is rethrown without logging the request path or exception message. The startup test creates two independent API test hosts and verifies that each emits the startup log.

**Verification run (PR #8):** `dotnet test tests/ParkingReservation.Api.Tests --no-restore` → **80 passed, 0 failed**; `bash scripts/check-architecture-conformance.sh` → **Architecture conformance passed**. These tests simulate the database failure with injected exceptions and the restart with two test hosts. The real operational trials are recorded below.

### C10 — Four operational situations, executed on the running application (8 Dec 2026)

Executed by Jan Ječmínek. Tested commit **`d4121ed`** (branch `final/submission-prep`; logging changes from the PR #8 review, see below). macOS 26.6.2, .NET SDK 8.0.204. The application was run as the built binary `backend/bin/Debug/net8.0/ParkingReservation.Api --urls http://localhost:5299` in the `Production` environment against an isolated SQLite file created by `dotnet ef database update`; seed: Driver 1, Approver 9, area 1, spot 1 `Standard`. Expected results were written down before each run. Correctness was checked by reading the SQLite file directly, not from the logs. BR-02 control query: `SELECT count(*) FROM Reservations a JOIN Reservations b ON a.Id<b.Id AND a.SpotId=b.SpotId AND a.State='Confirmed' AND b.State='Confirmed' AND a.StartTime<b.EndTime AND b.StartTime<a.EndTime`.

| Situation | Expected and actual outcome | How correctness was verified | What the logs show / is a log needed? |
|---|---|---|---|
| Successful confirmation | Expected: R1 [2030-01-01 10:00, 11:00) created and confirmed. Actual: `201 Draft`, then `200 Confirmed`. **PASS** | SQLite: R1 `Confirmed`, 0 overlapping confirmed rows | `09:14:07.973Z info: ReservationService Reservation 1 confirmed for spot 1.` Not required for correctness (the response and the DB are the proof); kept at Information as a cheap audit trail of allocations. |
| Conflict rejected | Expected: R2 [10:30, 11:30) rejected, R2 stays `Draft`. Actual: `409 {"error":"overlap"}`. **PASS** | SQLite: R1 `Confirmed`, R2 `Draft`, 0 overlapping confirmed rows | `09:14:07.995Z warn: ReservationService Reservation confirmation rejected due to an overlap for reservation 2 on spot 1.` A business rejection is not a technical error; the response alone is sufficient for the client. We keep one Warning line because repeated overlaps on one spot are the observable signal of RISK-01 (concurrency) and of contention at peak times (pressure Q). |
| Technical failure and recovery | Expected: with the database unavailable, a write fails with 500, nothing is written, and the log says when, which operation and what kind of failure; after restoring the configuration the data is intact and operations work. Actual: application started with `ConnectionStrings__DefaultConnection="Data Source=<tmp>/missing-dir/c10.db"` (the directory does not exist); `POST /reservations` → `500`; after restart with the valid path, availability of R1's window → `false`, R3 created and confirmed → `200 Confirmed`. **PASS** | SQLite after the failure: unchanged (R1 `Confirmed`, R2 `Draft`); after recovery R3 `Confirmed`, 0 overlapping confirmed rows | `09:14:09.556Z fail: DatabaseFailureLoggingMiddleware Database failure during POST CreateReservation (SqliteException).`, preceded by EF Core `An error occurred using the connection to database 'main' on server '<tmp>/missing-dir/c10.db'` and `SQLite Error 14: 'unable to open database file'`, followed by Kestrel's `An unhandled exception was thrown by the application`. The log answers when (timestamp), where (operation `CreateReservation`, component `DatabaseFailureLoggingMiddleware`) and what (`SqliteException`, error 14). The readiness probe `GET CheckAvailability` failed the same way at `09:14:09.520Z`. |
| Application restart | Expected: after a SIGTERM and a new start, R1 and R3 are still `Confirmed` and a further operation works; stop and start are visible. Actual: availability of R1's window after restart → `false`; R4 created and confirmed → `200 Confirmed`. **PASS** | SQLite: R1, R3, R4 `Confirmed`, R2 `Draft`, 0 overlapping confirmed rows | `09:14:11.258Z info: Microsoft.Hosting.Lifetime Application is shutting down...` then `09:14:11.952Z info: ParkingReservation.Api Parking reservation API started.` and `Now listening on: http://localhost:5299`. |

Why an invalid configuration and not a removed file: `Microsoft.Data.Sqlite` keeps pooled connections with the file open, so renaming or deleting `c10.db` under a running process does not make it unavailable to that process. The C10 assignment allows an invalid test configuration when the database cannot be disconnected safely.

**Which events are worth logging, what did the logs actually establish and what required a different verification method?** Worth logging: technical failures (Error, with time, operation and exception type, without request ids or bodies), process start and stop, and contention signals (overlap Warning). Not worth logging: each SQL command (EF Core command logs were reduced to Warning, because at Information they flooded the log with one line per query) and the content of requests. The logs established when the failure happened, in which operation and of which kind, and that the process stopped and started. They did **not** establish whether anything was written or whether the confirmed reservations survived — that was verified only by reading the SQLite file directly. One observation for the future: with an invalid connection string the application still starts and reports nothing until the first request; a startup database check would surface the failure earlier (not implemented, recorded as a limitation).

### Review of PR #8 (C09–C11 completion, logging)

Reviewer: **Jan Ječmínek**, 8 Dec 2026. PR #8 was merged by its author on 6 Dec 2026 without a review; this review was done afterwards on `9d13daa`. Method: the diff `4aad6b3..9d13daa` was read against the C10 assignment and the C09 release record; the suite and the conformance script were re-run locally (80 passed, 0 failed; passed).

| # | Checked | Result | Disposition |
|---|---|---|---|
| 1 | `ILogger` in `ReservationService`, Confirm overlap Warning, confirmation Information | correct, no user ids or request bodies logged | keep |
| 2 | `DatabaseFailureLoggingMiddleware` logs and rethrows | correct; the failing request still fails | keep |
| 3 | Time in the log | the default console formatter printed **no timestamp**, which C10 requires for diagnosing a failure | **fixed** in `2f57ca6`: UTC timestamp via `Logging:Console` in `appsettings.json` |
| 4 | Operation in the failure log | only the HTTP method (`POST`) was logged, which does not identify the failed operation | **fixed** in `2f57ca6`: endpoint name (e.g. `CreateReservation`), still no ids from the path; test `Database_failure_log_names_the_operation_without_the_concrete_path` |
| 5 | Consistency of overlap logging | Approve rejected an overlap without the Warning that Confirm writes | **fixed** in `2f57ca6` |
| 6 | Log noise | EF Core logged every SQL command at Information | **fixed** in `d4121ed`: `Microsoft.EntityFrameworkCore.Database.Command` at Warning |
| 7 | C10 evidence | database failure and restart only simulated in tests, no table of the four situations | **completed**: real trials in the table above |
| 8 | C09 clean checkout record and README `dotnet-ef --version '8.*'` | correct and honestly recorded as BLOCKED for `v0.3.0` | keep; a new candidate has to be tagged and reproduced |
| 9 | C07 risk register | complete in content; owners "Project team", due dates TBD | **completed**: named owners and dates (see C07 — Risk assessment) |

**Disposition: APPROVE** with the fixes above. After them: `dotnet test` → **81 passed, 0 failed**; conformance script passed.

