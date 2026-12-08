# Architecture and Decisions

## ADR-001: Backend stack

**Decision:** The backend is built on ASP.NET Core Web API (.NET 8), with Entity Framework Core and SQLite as the database.

**Why:**
- .NET 8 is the LTS SDK currently installed in the team's environment (.NET 9 is not available yet).
- EF Core + SQLite allows a quick start without managing an external database server, while the EF Core abstraction stays the same when moving to another SQL engine later (e.g. PostgreSQL).
- Swagger/OpenAPI is part of the default template and makes manual endpoint testing easy without a frontend layer.

**Status:** Historical C01 decision. The current implementation uses the selected stack and now contains the reservation, user, parking-area, and spot models.

## ADR-002: Frontend

**Decision:** The frontend is not addressed yet; the `frontend/` folder is prepared as a placeholder.

**Why:** the team has not agreed on a technology/framework yet; the C01 priority is the backend domain and data model.

**Status:** open — to be completed once a decision is made.

## ADR-003: Reservation persistence (result of spike A)

**Decision:** The DB schema is managed through EF Core migrations; the reservation state is stored as text; times are in UTC; the `parking.db` file is not committed.

**Why:** spike A (see [evidence-and-evolution.md](evidence-and-evolution.md)) verified that storing and reloading a `Reservation` through EF Core + SQLite works, including migrations. Text in the `State` column is easier to read when inspecting the DB manually than an enum number.

**Status:** Partially superseded. Reservation/spot persistence, a `ParkingSpot` foreign key, user persistence, and overlap checks are implemented. Parking-area scope and production authorization are now represented by the current implementation, while external identity remains out of scope.

## ADR-004: Confirm/Cancel concurrency (OP-03, OP-04)

**Decision:** `ReservationService` serializes Confirm and Cancel through `SpotLocks` — an in-memory `SemaphoreSlim` per `ParkingSpot.Id`. "Current time" goes through `IClock` (not `DateTime.UtcNow` directly), so tests can control time deterministically.

**Why:** REQ-04 and BR-03 require that at most one of concurrent requests for the same spot wins. For C02 a lock within one process is sufficient — verified by a test with two truly parallel `Task`s.

**Status:** Implemented for the single-instance baseline. It functions only inside one application instance/database; multi-instance deployment still needs a database-authoritative strategy. The current branch additionally rejects a stale Cancel after Confirm has persisted first.

## ADR-005: Approval workflow (OP-05, v0.2)

**Decision:** `ParkingSpot.RequiresApproval` (bool) decides whether Confirm (OP-03) leads directly to `CONFIRMED` or to `PENDING_APPROVAL`. Expiry of the approval window (REQ-08) is handled lazily — checked on every subsequent access to the reservation (Approve/Reject/Cancel), not by a timer/background job. The window length is configurable (`Reservations:ApprovalWindowHours` in `appsettings.json`), 24 h by default.

**Why:** The C02 assignment explicitly does not want architectural optimization at this stage ("do not solve the ideal architecture yet"). Lazy evaluation is the simplest way to demonstrate the observable behavior (REQ-08) without building a scheduler subsystem.

**Status:** Implemented as a lazy access-time policy with a 24-hour configuration placeholder. A production timer/scheduler and final business duration remain open decisions.

## ADR-006: Authoritative reservation allocation (C03)

*Template form added on 8 Dec 2026; the decision itself was taken in C03 and is quoted unchanged in "C03 — Architecture Evidence" below.*

**Context:** BR-02 forbids two overlapping `CONFIRMED` reservations of one spot, and REQ-04 requires that of concurrent conflicting confirmations at most one wins. Future pressure Q (C01) expects bursts of concurrent attempts on a few spots. The AS-IS code made the decision in `ReservationService` under a per-spot in-memory lock (`SpotLocks`, ADR-004).

**Decision:** `ReservationService` stays the single owner of every lifecycle transition, and `SpotLocks` stays the consistency boundary for the current single-instance deployment.

**Alternatives considered:** A — application-process serialization (chosen); B — database-authoritative allocation (transaction + constraint strategy, locks only an optimization). The walkthrough of one scenario through both is in "C03 completion — E3" below.

**Consequences:** simple, verified by tests (concurrent confirmation, Confirm/Cancel race); the conformance script enforces the single owner. The invariant does **not** hold across several application instances (RISK-01).

**Reconsider when:** a second application instance, horizontal scaling or a shared database with other writers is planned; then option B with a cross-instance concurrency test becomes the precondition.

## ADR-007: Parking spot state and occupancy (v0.2.1)

**Decision:** `ParkingSpot.State` stores only the operational and physical state (`Free`, `Occupied`, `OutOfService`). `IsActive` is not a separate column but a derived property `State != OutOfService` (BR-06). `Reserved` is not stored: availability and the reported state for an interval are computed from `CONFIRMED` reservations by one method, `IsSpotAvailableAsync`, for both OP-02 and the area. Occupancy is bound to a specific reservation through `Reservation.CheckedInAt` (BR-07). Check-out moves the reservation to `Completed`. Check-in/out and spot operability changes run under the same `SpotLocks` lock as Confirm.

**Why:** the internal audit of 27 Nov 2026 showed that a global spot state set by Confirm contradicts a time-bound allocation. Cancelling one reservation released the spot for another one too, and a pending request locked the spot forever. Two independent "active" flags (`IsActive` vs. `OutOfService`) also meant that an out-of-service spot could be reserved. The alternative "derive Occupied purely from reservations as well" was rejected: physical presence is a fact entered by the manager, not something derived from time.

**Status:** Implemented (PR `fix/spot-state-audit`), migration `SpotStateSingleSourceAndCheckIn` with backfill, tests `SpotStateConsistencyTests`. Limitation: overstay after `end` is not modelled. Known limitations of the migration (PR #4 review, R-03 and R-04): its backfill depends on the time it runs (`strftime('now')`), and `Down()` cannot restore `Reserved` or make `Completed`/`NoShow` readable for older code; rollback below it needs a manual data rewrite and has not been tested. After the review `IsActive` is read-only, so operability changes only through OP-06 in `ReservationService` (R-01), and the state reported for an interval comes from the same method as availability (R-02).

## C03 — Architecture Evidence

### Part A — AS-IS Confirm Reservation

Baseline: v0.2. Scenario: OP-03 Confirm Reservation. Rules: BR-01, BR-02, BR-05. Requirements: REQ-03 and REQ-04.

| Scenario step | Current implementation | Evidence |
|---|---|---|
| Accept confirmation request | Minimal API endpoint binds `ConfirmReservationRequest` and calls the service | `backend/Program.cs`, `MapPost("/reservations/{id:int}/confirm")` |
| Load reservation | `ReservationService` loads by id before acquiring the spot lock | `ReservationService.ConfirmReservationAsync` |
| Serialize decision | `SpotLocks` provides one `SemaphoreSlim` per `ParkingSpot.Id`; the entity is reloaded after the lock | `backend/Services/SpotLocks.cs`, `ReservationService.ConfirmReservationAsync` |
| Validate state, time, and spot activity | Service checks `Draft`, server clock, and `ParkingSpot.IsActive` | `ReservationService.ConfirmReservationAsync`, `IClock` |
| Apply approval branch | `RequiresApproval` changes `Draft` to `PendingApproval`; overlap is deferred | `ReservationService.ConfirmReservationAsync` |
| Enforce BR-02 | Non-approval confirmation queries overlapping `Confirmed` reservations using `[start,end)` predicates | `ReservationService.ConfirmReservationAsync` |
| Persist result | Service changes `Reservation.State` and calls `SaveChangesAsync` | `ReservationService.ConfirmReservationAsync`, `ParkingDbContext` |

Important failure branch: an overlap is detected inside the spot lock, the service returns `ConfirmReservationError.Overlap`, and the reservation remains `Draft`. This is covered by `Confirm_rejected_when_overlaps_existing_confirmed_reservation`.

State is persisted in `Reservations.State` as text through EF Core. `ReservationService` owns the lifecycle decision; `ParkingDbContext` owns persistence mapping. `SpotLocks` is the current concurrency boundary, but it protects only one process.

```mermaid
flowchart LR
	API[Reservation API\nProgram.cs] -->|confirm(id, userId)| Service[ReservationService\nstate, time, approval, overlap]
	Service -->|acquire/release| Locks[SpotLocks\nper-spot SemaphoreSlim]
	Service -->|load/save Reservation| DB[(SQLite\nParkingDbContext)]
	Service -->|read UTC time| Clock[IClock]
```

Architecture question: how should the confirmation decision and BR-02 enforcement remain authoritative when more than one application instance handles requests?

### Drivers, responsibilities, and alternatives

| Source | Driver | Architectural question |
|---|---|---|
| BR-02, REQ-04, Part A | Concurrent confirmations must not create overlapping confirmed reservations | Where is the authoritative allocation decision made? |
| ADR-004, future pressure Q | In-memory locks do not coordinate multiple application instances | What persistence or distributed boundary protects the invariant at scale? |
| BR-05, REQ-08 | Approval state survives the initiating request and may expire later | Who owns pending approval and expiration? |
| Notification boundary, specification TBD | Notification failure semantics are undecided | Is notification best effort, transactional, or retried independently? |

**Decision question:** Where should the authoritative confirmation/approval decision be enforced under concurrency?

**Alternative A — application-process serialization:** retain `SpotLocks` and one deployable. It is simple and matches the current C02 evidence, but it is correct only within one process.

**Alternative B — database-authoritative allocation:** move final conflict protection into a database transaction/constraint strategy, with application locks treated as an optimization. This coordinates multiple instances but requires provider-specific interval and failure handling.

| Driver | Alternative A | Alternative B |
|---|---|---|
| Single-instance correctness | Directly verified by current tests | Also possible, with more machinery |
| Multi-instance correctness | Not sufficient | Can be authoritative across instances |
| Operational complexity | Low | Higher migration and transaction complexity |
| Approval and notification evolution | Remains in one service | Can later separate workers without moving the invariant |

**ADR-006 — Authoritative reservation allocation:** retain `ReservationService` as lifecycle owner and keep `SpotLocks` for the current single-instance baseline. Reopen this decision before multi-instance deployment or when Q becomes an actual operating requirement; then introduce a database-authoritative concurrency mechanism.

Accepted consequence: the current implementation is not a multi-instance solution. This is documented rather than hidden as a quality claim.

### TO-BE views and ownership

For the current scope, the accepted TO-BE remains one Reservation Application process containing Reservation Management, Approval Workflow, Persistence, and Notification Integration boundaries. `ReservationService` owns lifecycle transitions; `SpotLocks` owns process-local serialization; `ParkingDbContext` owns persistence mapping; Notification Integration is reserved for future external delivery.

```mermaid
flowchart TB
	User[User / Approver] --> API[Reservation API]
	subgraph App[Reservation Application]
		API --> RM[Reservation Management\nowns lifecycle and BR-02 decision]
		RM --> AW[Approval Workflow\nowns pending approval transitions]
		RM --> P[Persistence\nEF Core mapping]
		RM --> NI[Notification Integration\nexternal boundary]
	end
	P --> DB[(SQLite)]
	NI --> NS[Notification Service]
```

Runtime mapping: all four logical elements currently run in the ASP.NET Core process; SQLite is the persistence runtime; Notification Service is not integrated in the current code. The design sequence is the Part A call path, with an alternative branch for overlap rejection.

### AS-IS → TO-BE delta

| Area | AS-IS | TO-BE | Action |
|---|---|---|---|
| Reservation lifecycle | `ReservationService` owns transitions | Same owner, explicit in evidence | KEEP |
| Confirm/Cancel race | Process-local lock plus state-aware conflict rejection | Same single-instance rule | KEEP |
| Multi-instance allocation | Not protected across processes | Database-authoritative mechanism required before scaling | VERIFY |
| Approval expiry | Lazy check on access | Same C02 behavior; scheduler remains future work | KEEP |
| Notification Service | Boundary documented, no integration | Isolated integration element when implemented | VERIFY |

### Architecture conformance rule

Rule: only `ReservationService` may assign `Reservation.State` or `ParkingSpot.State` during application operations (OP-01–OP-07). The repeatable check is `bash scripts/check-architecture-conformance.sh`. Since v0.2.1 it scans all of `backend/` except migrations and build output and matches member assignments (`x.State = ...`), not comparisons. A planted assignment outside the service makes it fail with exit code 1 (verified manually). Direct state setup appears only in tests and migrations.

## C05 — Detailed Design

Selected unit: `ReservationService`, focused on `ConfirmReservationAsync` and `CancelReservationAsync`.

Detailed responsibilities:

1. Validate request identity and reservation existence.
2. Serialize same-spot lifecycle decisions.
3. Reload state after lock acquisition.
4. Enforce state, time, activity, approval, and interval rules.
5. Persist exactly one accepted transition and return a typed result.

| Responsibility | Owner | State/data | Contract boundary |
|---|---|---|---|
| Lifecycle decision | `ReservationService` | `Reservation.State` | typed result records |
| Current time | `IClock` | UTC instant | `UtcNow` |
| Same-spot serialization | `SpotLocks` | per-spot semaphore | `Get(spotId)` |
| Persistence | `ParkingDbContext` | Reservations/ParkingSpots | EF Core DbContext |

**Confirm contract:** preconditions are an existing `Draft`, authorized positive user id, `now < start`, active spot, and no overlap unless approval is required. Success is `Confirmed` or `PendingApproval`; failures leave the reservation unchanged. The side effect is one persisted state transition.

**Cancel contract:** an independently initiated cancel may move `Draft`, `Confirmed`, or `PendingApproval` to `Cancelled` before start; an already cancelled reservation is idempotent. If the request observed `Draft` and Confirm has persisted `Confirmed` before the locked reload, Cancel returns `Conflict` and does not perform a second transition.

### DD-derived verification

| DD decision | Test evidence | Level |
|---|---|---|
| `Draft` confirms on an active spot | `Confirm_draft_on_active_spot_without_overlap_succeeds` | component |
| BR-02 rejects overlap | `Confirm_rejected_when_overlaps_existing_confirmed_reservation` | component |
| BR-01 permits touching boundaries | `Confirm_succeeds_when_intervals_only_touch_at_boundary` | component |
| inactive spots cannot confirm | `Confirm_rejected_on_inactive_spot` | component |
| stale Cancel cannot follow a winning Confirm | `Cancel_rejected_when_confirm_persisted_after_cancel_read` | component |
| state changes persist through EF Core | `Reservation_state_change_is_persisted` | integration |

```mermaid
sequenceDiagram
	actor User
	participant API as Reservation API
	participant S as ReservationService
	participant L as SpotLocks
	participant DB as ParkingDbContext
	User->>API: POST confirm/cancel
	API->>S: typed operation
	S->>L: acquire spot lock
	S->>DB: reload reservation and evaluate rule
	alt valid and no conflict
		S->>DB: change state and SaveChanges
		S-->>API: success result
	else overlap or Confirm won race
		S-->>API: typed conflict/failure
	end
	S->>L: release lock
```

## C03/C05 completion — views required by the assignments (added 8 Dec 2026)

*These views were required by the C03 and C05 assignments but were missing (finding of the team's pre-submission check of 8 Dec 2026). They describe the **current** design at commit `d4121ed` (Specification Baseline v0.3); the historical AS-IS of C03 stays in "Part A" above. Letters refer to the steps of the C03 assignment.*

### C1 — Domain class model

```mermaid
classDiagram
    class ParkingArea {
        Id
        Name
        Address
        Type : ParkingAreaType
        OpeningHours
        PricingPolicy
    }
    class ParkingSpot {
        Id
        Type : ParkingSpotType
        State : ParkingSpotState
        RequiresApproval : bool
        IsActive : bool (derived)
    }
    class Reservation {
        Id
        StartTime
        EndTime
        State : ReservationState
        PendingApprovalSince
        CheckedInAt
    }
    class User {
        Id
        Role : UserRole
        IsActive : bool
    }
    ParkingArea "1" --> "*" ParkingSpot : contains
    ParkingSpot "1" --> "*" Reservation : is reserved by
    User "1" --> "*" Reservation : creates (Driver)
```

`ParkingSpotState`: `Free`, `Occupied`, `OutOfService` stored; `Reserved` only derived (BR-07). `ReservationState`: `Draft`, `PendingApproval`, `Confirmed`, `Cancelled`, `Rejected`, `Expired`, `Completed`, `NoShow`.

### G1 — System context

```mermaid
flowchart LR
    Driver((Driver)) -->|create, check availability, confirm, cancel| System[Parking Reservation System<br/>HTTP API]
    Approver((Approver / parking manager)) -->|approve/reject, manage areas and spots, check-in/out| System
    System -->|EF Core| DB[(SQLite database file)]
    System -.->|not integrated, boundary only| NS[Notification Service]
    CI[GitHub Actions CI] -.->|build, test, conformance| System
```

### G3 — Ownership of the state transitions

| Transition (statechart 3b / spot diagram, spec section 6) | Owner (method) | Guard, decided in the owner | Serialization |
|---|---|---|---|
| `[none] → DRAFT` | `ReservationService.CreateReservationAsync` | active Driver, `start < end`, spot exists, BR-04 | none needed (no allocation) |
| `DRAFT → CONFIRMED` / `→ PENDING_APPROVAL` | `ConfirmReservationAsync` | owner Driver, `now < start`, spot active, BR-05, BR-02 via `HasBlockingOverlapAsync` | `SpotLocks` of the spot |
| `PENDING_APPROVAL → CONFIRMED / REJECTED / EXPIRED` | `ApproveReservationAsync`, `RejectReservationAsync` | active Approver, REQ-06/07/08 | `SpotLocks` |
| `DRAFT / CONFIRMED / PENDING_APPROVAL → CANCELLED` | `CancelReservationAsync` | owner Driver, `now < start`, stale-read conflict (F1) | `SpotLocks` |
| `CONFIRMED → NO_SHOW` | `CheckInAsync` (lazy, BR-08) | `now ≥ start + G`, not checked in | `SpotLocks` |
| `CONFIRMED → COMPLETED`, spot `OCCUPIED → FREE` | `CheckOutAsync` | checked in, spot `Occupied` | `SpotLocks` |
| spot `FREE → OCCUPIED` | `CheckInAsync` | `start ≤ now < start + G`, spot `Free` | `SpotLocks` |
| spot `FREE ⇄ OUT_OF_SERVICE` | `SetSpotOutOfServiceAsync`, `RestoreSpotAsync` | active Approver, source state (REQ-10) | `SpotLocks` |

No other class assigns `State`; `scripts/check-architecture-conformance.sh` enforces it in CI.

### G4 — Runtime and deployment

```mermaid
flowchart TB
    subgraph Host["One host (developer machine / CI runner)"]
        subgraph Proc["ASP.NET Core process (Kestrel, .NET 8)"]
            MW[DatabaseFailureLoggingMiddleware] --> EP[Minimal API endpoints<br/>Program.cs]
            EP --> RS[ReservationService<br/>scoped per request]
            RS --> SL[SpotLocks<br/>static, in-memory]
            RS --> CK[IClock = SystemClock]
            RS --> CTX[ParkingDbContext<br/>scoped]
        end
        CTX --> F[(parking.db<br/>SQLite file)]
        LOG[Console log, UTC timestamps]
        Proc --> LOG
    end
```

One process and one database file. `SpotLocks` lives in that process's memory, which is why ADR-006 holds only for a single instance.

### E3 — One significant scenario through both alternatives

Scenario: two Drivers confirm overlapping reservations R1 and R2 of spot S at the same moment.

| Step | Alternative A — process lock (chosen) | Alternative B — database-authoritative |
|---|---|---|
| 1 | both requests reach `ConfirmReservationAsync` | both requests reach the service |
| 2 | the first takes `SpotLocks[S]`, the second waits | both open a transaction |
| 3 | first: reload, no overlap, `CONFIRMED`, commit, release | both check overlap; the database constraint/serializable transaction lets only one commit |
| 4 | second: reload, `HasBlockingOverlapAsync` finds R1, `409 overlap`, R2 stays `DRAFT` | the loser gets a constraint violation, mapped to `409 overlap` |
| Two instances | **fails**: each instance has its own lock, both may commit | holds: the database decides |
| Cost | none beyond the lock; verified by `ReservationConfirmCancelTests` concurrency test | provider-specific interval constraint or serializable isolation, retry and error mapping |

### H1 — Design sequence: Confirm Reservation

```mermaid
sequenceDiagram
    actor Driver
    participant API as Endpoint ConfirmReservation
    participant S as ReservationService
    participant L as SpotLocks
    participant C as IClock
    participant DB as ParkingDbContext
    Driver->>API: POST /reservations/{id}/confirm {userId}
    API->>S: ConfirmReservationAsync(id, userId)
    S->>DB: find reservation, IsReservationOwnerDriverAsync
    alt not found / not owner
        S-->>API: NotFound / Unauthorized
    else
        S->>L: Get(spotId).WaitAsync()
        S->>DB: reload reservation (state after the lock)
        S->>C: UtcNow
        alt state ≠ DRAFT / now ≥ start / spot inactive
            S-->>API: InvalidState / TooLate / SpotInactive
        else spot.RequiresApproval
            S->>DB: state = PENDING_APPROVAL, SaveChanges
            S-->>API: Ok(PendingApproval)
        else HasBlockingOverlapAsync (BR-02, BR-08)
            S-->>API: Overlap (log Warning)
        else
            S->>DB: state = CONFIRMED, SaveChanges
            S-->>API: Ok(Confirmed) (log Information)
        end
        S->>L: Release()
    end
    API-->>Driver: 200 / 401 / 404 / 409
```

### H2 — Design class diagram

```mermaid
classDiagram
    class Program {
        <<minimal API endpoints>>
        +MapPost /reservations ...
    }
    class ReservationService {
        -ParkingDbContext db
        -IClock clock
        -TimeSpan approvalWindow
        -TimeSpan noShowGrace
        -ILogger logger
        +CreateReservationAsync()
        +CheckAvailabilityAsync()
        +ConfirmReservationAsync()
        +CancelReservationAsync()
        +ApproveReservationAsync()
        +RejectReservationAsync()
        +CheckInAsync()
        +CheckOutAsync()
        +CheckAreaAvailabilityAsync()
        -HasBlockingOverlapAsync()
        -GetSpotStateForIntervalAsync()
    }
    class IClock {
        <<interface>>
        +UtcNow
    }
    class SystemClock
    class SpotLocks {
        <<static>>
        +Get(spotId) SemaphoreSlim
    }
    class ParkingDbContext
    class DatabaseFailureLoggingMiddleware
    Program --> ReservationService : calls
    ReservationService --> IClock
    SystemClock ..|> IClock
    ReservationService --> SpotLocks
    ReservationService --> ParkingDbContext
    Program ..> DatabaseFailureLoggingMiddleware : registers
```

### I — Cross-view check

| Pair of views | Consistent? | Note |
|---|---|---|
| Statechart 3b ↔ G3 ownership | yes | every transition of 3b and of the spot diagram has exactly one owner method |
| G3 ↔ code | yes | conformance script passes; no `State` assignment outside `ReservationService` |
| H1 sequence ↔ activity 3d ↔ code | yes | same order of checks as `ConfirmReservationAsync`; 3d has no BR-08 note, because BR-08 changes only the predicate, not the flow |
| G4 runtime ↔ ADR-006 | yes | single process, in-memory lock; the limit is the same in both |
| C1 domain model ↔ spec | yes | `RESERVED` shown as derived, matching BR-07 |
| G1 context ↔ Project Frame | partly | Notification Service is a boundary only, not integrated (known limitation) |

### C05 completion — focused unit view, algorithm and DD ↔ code

Focused view of the unit (`ReservationService`, Confirm/Cancel): the collaborators are exactly those of H2 — `SpotLocks`, `IClock`, `ParkingDbContext`; results are typed records `ConfirmReservationResult` / `CancelReservationResult` with error enums `ConfirmReservationError {NotFound, Unauthorized, InvalidState, TooLate, SpotInactive, Overlap}` and `CancelReservationError {NotFound, Unauthorized, TooLate, Conflict, InvalidState}`.

**Algorithm — blocking predicate** (`HasBlockingOverlapAsync`, BR-01, BR-02, BR-08):

```text
blocks(r, [start, end)) :=
    r.SpotId = spot
    and r.State = CONFIRMED
    and (r.CheckedInAt is set  or  r.StartTime > now - G)   -- BR-08: not a no-show yet
    and r.StartTime < end and start < r.EndTime              -- BR-01 half-open overlap
```

**Decision table — Confirm** (first matching row wins; checks after the lock use the reloaded state):

| Reservation exists | Caller is owner Driver | State | now < start | Spot active | RequiresApproval | Blocking overlap | Result |
|---|---|---|---|---|---|---|---|
| no | – | – | – | – | – | – | `NotFound` |
| yes | no | – | – | – | – | – | `Unauthorized` |
| yes | yes | ≠ DRAFT | – | – | – | – | `InvalidState` |
| yes | yes | DRAFT | no | – | – | – | `TooLate` |
| yes | yes | DRAFT | yes | no | – | – | `SpotInactive` |
| yes | yes | DRAFT | yes | yes | yes | – | `PENDING_APPROVAL` |
| yes | yes | DRAFT | yes | yes | no | yes | `Overlap` |
| yes | yes | DRAFT | yes | yes | no | no | `CONFIRMED` |

**DD decisions left to the code:** exact HTTP status codes and error strings (`Program.cs`), logging wording, the EF query shape of the predicate (rewritten as `StartTime > now - G` to avoid date arithmetic in SQL).

**DD ↔ code consistency:**

| DD element | Code | Consistent |
|---|---|---|
| Owner check before the lock, state checks after reload | `ConfirmReservationAsync`, `CancelReservationAsync` | YES |
| Per-spot serialization | `SpotLocks.Get(spotId)` in Confirm, Cancel, Approve, Reject, check-in/out, OUT_OF_SERVICE | YES |
| Blocking predicate as above | `HasBlockingOverlapAsync` | YES |
| Stale Cancel after Confirm → `Conflict` | `stateBeforeLock` comparison in `CancelReservationAsync` | YES |
| Typed results, no exceptions for business outcomes | `ReservationResults.cs` | YES |
| Lock across instances | not designed (ADR-006) | PARTLY — documented limit |

**Test level rationale:** `Confirm_rejected_when_overlaps_existing_confirmed_reservation` is a component test (service + real SQLite file), because the rule lives in the query against persisted rows and a mock would not exercise it. `Reservation_state_change_is_persisted` is an integration test (two separate `DbContext` instances), because its claim is about what is committed, not about the in-memory entity.

