# Final project submission / Závěrečné odevzdání

> **DRAFT (8 Dec 2026).** Items marked **TODO** must be filled or confirmed by the team before the ZIP is made: exercise group, student IDs, the final tag, the C07 status report and our C06 assessment of another team.

## 1. Identification / Identifikace

- Project / reservation domain: Parking Reservation System — reservation of parking spots in parking areas (`README.md` §1, `docs/intent-and-change.md` Project Frame)
- Team / exercise group: Jan Ječmínek, Marek Šikula, Robin Tokarský — exercise group **TODO**
- Members (name, student ID): Jan Ječmínek **TODO**; Marek Šikula **TODO**; Robin Tokarský **TODO**
- Repository URL: https://github.com/Kenimos/SWI_Project_2026 (public)
- Final submitted commit/tag (note any differences from ZIP): **TODO** — planned tag `v0.4.0` on `main` after the pre-submission PR is merged; the ZIP is made with `git archive` from that tag, so it contains no `bin/`, `obj/` or `parking.db`. Historical baselines: `45351cd` (C02 v0.2, C06 assessed), `c08-before`, `c08-before-v0.2.1` (C08), `v0.3.0` = `14bf633` (C09 release candidate)
- Build, run, test instructions (path and section): `README.md` §7 (Requirements, Run, Database and migrations, Configuration, Build / test)
- Test data/configuration instructions: `README.md` §7 "Trying the endpoints" (seed users via `sqlite3`, area and spot via the API) and "Configuration" (`Reservations:NoShowGraceMinutes`, `ApprovalWindowHours`); tests create their own temporary SQLite databases

## 2. Product status / Stav produktu

| Function / rule | Specified | Designed | Implemented | Verified | Evidence or known gap |
|---|---|---|---|---|---|
| Create Reservation | YES | YES | YES | YES | `docs/specification.md` OP-01; `ReservationService.CreateReservationAsync`; `ReservationServiceTests`; executed examples in `docs/evidence-and-evolution.md` "Evidence C02" |
| Check Availability | YES | YES | YES | YES | OP-02 + addenda v0.2.1/v0.3; `CheckAvailabilityAsync`, `GetSpotStateForIntervalAsync`; `ReservationServiceTests`, `SpotStateConsistencyTests`, `NoShowTests` |
| Confirm Reservation | YES | YES | YES | YES | OP-03; ADR-004/ADR-006; `ConfirmReservationAsync`; `ReservationConfirmCancelTests` incl. concurrency; TC-C08-01/02 |
| Cancel Reservation | YES | YES | YES | YES | OP-04; `CancelReservationAsync`; `ReservationConfirmCancelTests` (idempotency, too late, stale Cancel → `Conflict`, C06 F1) |
| Approval workflow (C02 v0.2) | YES | YES | YES | YES | OP-05, BR-05, ADR-005; `Approve/RejectReservationAsync`; `ReservationApproveRejectTests`. Gap: `RequiresApproval` can be set only in the database |
| Relevant business rules / invariant | YES | YES | YES | YES | BR-01–BR-08 (`docs/specification.md` §1, §6, §7); BR-02 also checked by the SQL query in every C08/C10 run |
| Spot management, check-in/out, no-show (OP-06, OP-07, BR-08) | YES | YES | YES | YES | spec §6–§7, ADR-007, CR-01; `SpotStateConsistencyTests`, `NoShowTests` |

## 3. Declared completed functionality / Deklarovaná dokončená funkcionalita

- Selected functionality: **Confirm Reservation (OP-03)** — the C03/C05/C07 thread.
- User goal, scope and success outcome: a Driver turns their `DRAFT` reservation into a binding allocation of the spot for `[start, end)`. Success = `CONFIRMED` persisted and no other `CONFIRMED` reservation of the spot overlapping it (BR-02); on a spot requiring approval the outcome is `PENDING_APPROVAL` (BR-05).
- Relevant main and alternative/failure scenario IDs: OP-03 main scenario; failures not found, unauthorized, invalid state, too late, spot inactive, overlap, concurrent conflicting confirmations (REQ-04), Confirm/Cancel race (BR-03); REQ-03, REQ-04; BR-01, BR-02, BR-05, BR-08.

| Existing artifact / claim | Exact path + locator (section, ID, diagram, class, method, test) |
|---|---|
| Requirements, scenarios and acceptance conditions | `docs/specification.md` §2 OP-03 (REQ-03, REQ-04, acceptance check) and §5 OP-03 addendum v0.2 |
| Use case, activity and state views; business rules/invariants | `docs/specification.md` §3a use case, §3b state diagram, §3d activity diagram Confirm/Approve; §1 BR-01, BR-02, BR-05, BR-08 |
| Architecture (ownership, interfaces, static/runtime view), relevant ADR | `docs/architecture-and-decisions.md` ADR-004, ADR-006; "C03 — Architecture Evidence" (Part A AS-IS, drivers, TO-BE); "C03/C05 completion" G1 context, G3 ownership, G4 runtime, E3 walkthrough |
| Design sequence and class diagram | `docs/architecture-and-decisions.md` "C03/C05 completion" H1 (sequence Confirm) and H2 (design class diagram) |
| Detailed design (unit, contract, significant logic and branches) | `docs/architecture-and-decisions.md` "C05 — Detailed Design" (contracts) and "C05 completion" (blocking predicate, decision table, DD ↔ code) |
| Actual implementation and persistent state handling | `backend/Services/ReservationService.cs` `ConfirmReservationAsync`, `HasBlockingOverlapAsync`; `backend/Services/SpotLocks.cs`; `backend/Data/ParkingDbContext.cs` (state stored as text) |
| Verification cases (positive + relevant negative/boundary) | `tests/ParkingReservation.Api.Tests/ReservationConfirmCancelTests.cs` (success, overlap, touching boundary, inactive spot, too late, concurrent confirmations, stale Cancel); `NoShowTests.cs` (TC-C09-04/05) |
| Executed test results / oracle / tested version | CI runs at https://github.com/Kenimos/SWI_Project_2026/actions/workflows/ci.yml; `docs/evidence-and-evolution.md` TC-C08-01/02 (expected before run, SQLite readback), C09 release record (74/74 on `998a1c8`), C10 table (on `d4121ed`); final run on the submitted tag: **TODO** |
| Related findings, changes and relevant operational/validation evidence | C06 F1 (`docs/REPORT.md`, disposition in evidence); internal audit D-01–D-10; CR-01 (`docs/intent-and-change.md`); C10 situations 1–2 (confirmation and rejected conflict); C12 (method A1): P1 did not reach Confirm — the spot type was not discoverable through the API, see `docs/validation-plan.md` "C12" |

- Known limitations / unverified claims within this scope: BR-02 under concurrency holds only for one application instance (ADR-006, RISK-01); a forgotten check-in releases a spot that is physically taken (residual risk 7); no authentication — the caller states `userId` (RISK-03).

## 4. Index of existing deliverables / Index existujících výstupů

| Assignment | Existing artifact locations, version / evidence / gap |
|---|---|
| C01 — Project Frame, review, engineering spike, walking skeleton | `docs/intent-and-change.md` (Project Frame, future pressure Q); `docs/evidence-and-evolution.md` "C01 Engineering Spike" (issue #1, PR #2 approved); `README.md` §5 walking skeleton, §9 DoD |
| C02 — Specification v0.1/v0.2, approval change, behavior verification | `docs/specification.md` §0–§5 (v0.1 approved 11 Oct, v0.2 approved 25 Oct 2026); `docs/evidence-and-evolution.md` "Evidence C02" (examples executed on `45351cd`) |
| C03–C04 — AS-IS, architecture, decisions, design, implementation/conformance | `docs/architecture-and-decisions.md` ADR-001–ADR-007, "C03 — Architecture Evidence", "C03/C05 completion" (views added 8 Dec 2026); `scripts/check-architecture-conformance.sh` (in CI). C04: N/A, `docs/evidence-and-evolution.md` "C04" |
| C05 — Detailed design, derived tests, execution and DD/code consistency | `docs/architecture-and-decisions.md` "C05 — Detailed Design", "DD-derived verification", "C05 completion"; `docs/evidence-and-evolution.md` "C05" |
| C06 — Assessment of another team, received findings and owner disposition | received: `docs/REPORT.md` (assessed `45351cd`) with owner disposition; `docs/evidence-and-evolution.md` "C07 — C06 findings disposition". **TODO / gap:** our assessment of the other team is not in the repository |
| C07/C08 (CP1) — A Technical Review, B Risks, C Six-slide Status Report | B: `docs/evidence-and-evolution.md` "C07 — Risk assessment" (RISK-01–04). A: internal audit and review records ("C07 — Internal audit", "Review of PR #4", "C09 — Peer review", "Review of PR #8"). **TODO / gap:** C — the six-slide status report presented at CP1 is not in the repository |
| C08 — Controlled Change, baseline tests, impact/options and decision | `docs/intent-and-change.md` "C08 / CR-01" (AC, impact matrix, options, ACCEPT, reviewer); `docs/evidence-and-evolution.md` TC-C08-01–03 and re-run on `c08-before-v0.2.1` |
| C09 — Change outcome, review, integration/regression, build/CI, clean checkout, release | `docs/evidence-and-evolution.md` "C09" (TC-C09-01–05, peer review, release record v0.3.0, clean checkout BLOCKED); `.github/workflows/ci.yml`; PR #6, #7. **TODO:** clean checkout of the final tag |
| C10 — Four operational situations, observed outcomes and logs | `docs/evidence-and-evolution.md` "C10 — Four operational situations" (executed 8 Dec 2026 on `d4121ed`) and "Review of PR #8"; `README.md` §7 "Operational logging" |
| C11 — All four validation plans A–D | `docs/validation-plan.md` (A, B Marek; C, D Robin) |
| C12 — Executed validation, findings and conclusion | `docs/validation-plan.md` "C12 — Executed validation": method A, task A1, participant P1 outside the team, 8 Dec 2026, commit `44cc6db`; outcome **not completed** (P1 could not discover which spot is for an EV), readback 0 reservations; findings, decision and limits recorded |

## 5. Final engineering conclusion / Závěrečné technické zhodnocení

- What can actually be delivered and demonstrated? The HTTP API with all four core operations, the approval workflow, spot management, check-in/out and the no-show rule, run locally per `README.md` §7. Evidence: the test suite (81 tests on `d4121ed`, green CI), executed examples with database readback (Evidence C02, TC-C08, C10) and the review records.
- Most important engineering decision and its trade-off: ADR-006 — `ReservationService` as the single owner of every transition with a per-spot in-process lock; simple and verified, but not valid across instances (RISK-01). Second: CR-01 option A — lazy no-show detection without a background worker; a stored state may lag behind (residual risk 2).
- What is still incomplete, failed, blocked or not verified? C12 showed that a driver using only Swagger could not discover which spot suits an electric car, so the user goal was not reached (follow-up change proposed, not implemented); the C07 status report and our C06 assessment are missing from the repository; the clean checkout of `v0.3.0` is BLOCKED and the final tag has not been reproduced yet; no frontend (ADR-002); no authentication (RISK-03); no NuGet lock file (RISK-04); Notification Service not integrated; `RequiresApproval` only via the database.
- Release decision (READY / CONDITIONAL / HOLD): **TODO — release owner Robin Tokarský.** Current record: `v0.3.0` CONDITIONAL (`docs/evidence-and-evolution.md`, C09 release record); the final tag becomes READY only after an independent clean checkout of it passes.
