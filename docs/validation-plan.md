# C11 — Validation plan

> Preparation only. **No actual results belong in this document until C12** — every result field is `NOT RUN`.
> Methods C and D are prepared by Robin Tokarský; methods A and B by Marek Šikula. Section 0 is shared by all four.

Product version this plan is written against: tag `v0.3.0` (Specification Baseline v0.3, BR-01 to BR-08, OP-01 to OP-07).
Plan version: `C11-prep-1` (preparation only; re-check the product baseline and record the exact build/commit before C12).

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

*Owner: Marek Šikula.*

**Validation question:** Can a proxy Driver and a proxy Approver complete two realistic goals using only the ordinary documentation and Swagger, and can we distinguish what they believe happened from the persisted product state?

**Participants and procedure:** Run each task as a separate session with a fresh migrated database and the shared seed. Recruit a proxy for the stated role; if the same person performs both tasks, reset the database and brief the role again between tasks. The observer may repeat the task card but must not name endpoints, request fields, or the expected state. If the participant is stuck, allow one neutral prompt (“What would you try next?”), record it, and give no procedural hint. Stop when the participant declares the goal complete or asks to stop.

### Participant cards — A

**A1 — Driver**

> You will visit this car park in an electric car from **[T0 + 60 minutes]** to **[T0 + 120 minutes]**. Find a suitable place to park and arrange things so you can rely on it for that visit.

Fill in the actual date and UTC times from session start `T0` before handing over the card. Do not tell the participant which spot to choose, which operation to use, or what state to look for.

**A2 — Approver**

> Spot 3 has a fault and must not be used while maintenance is arranged. Update the parking information and find out what parking options remain for **[T0 + 60 minutes]** to **[T0 + 120 minutes]**.

Use the shared fresh seed with Spot 3 free and no reservations. The card states the operational goal but does not name the state-changing endpoint or the expected API response.

### Private protocol — A

| Item | A1 — Driver | A2 — Approver |
|---|---|---|
| Starting conditions | Fresh migrated database; shared seed; all spots free; active Driver; EV-charging spot available. | Fresh migrated database; shared seed; all spots free; active Approver; Spot 3 is the maintenance target. |
| Predeclared task success | The participant identifies an EV-charging spot, creates the reservation for the stated interval, gets it to `CONFIRMED`, and can explain from the ordinary interface why they believe it is held. | The participant makes Spot 3 unavailable and identifies the remaining options for the stated interval using the ordinary interface. |
| Independent product-state readback | Query the reservation row for the participant's reservation ID and verify `UserId`, EV spot, UTC interval and `Confirmed`; make a fresh availability request for that spot/window and verify `available: false`. | Query Spot 3 and verify `OutOfService`; make a fresh area-availability request for the interval and verify Spot 3 is not available while the remaining spot states/availability match the response. |
| Evidence to capture | Participant's declared completion and belief about whether the spot is held; ordered actions; errors; assistance; elapsed time; reservation ID; database and availability readback. | Participant's declared completion and belief about whether Spot 3 can be used; ordered actions; errors; assistance; elapsed time; database and area-availability readback. |
| Result | `NOT RUN` | `NOT RUN` |

Use the observation form below separately for each task. Record action timestamps relative to task start (elapsed seconds), the participant's own words where they state an expectation, visible errors, and every observer intervention. Measure time from the first product action to the participant's declaration of completion; it is descriptive, not a speed score. Keep task completion, participant belief, and technical readback as separate fields. A participant who says “done” is not counted as technically successful unless the independent readback satisfies the criteria above.

| Task | Elapsed time | Actions in order | Errors / recovery | Assistance given | Participant's stated expectation / completion belief | Actual-state readback |
|---|---|---|---|---|---|---|
| A1 | executed 8 Dec 2026, see *C12 — Executed validation*: ~7 min, gave up | opened parking areas/spots operations without understanding them → `GET /parking-spots/{spotId}/availability` for 10:00–11:00 → `available: true` → stopped | could not find out which spot is for an electric car; no recovery | none recorded | "I can park there in that time, but I cannot find out whether it is an EV spot"; did **not** claim the spot was secured | 0 reservations in the database → aligned with the belief |
| A2 | `NOT RUN` | `NOT RUN` | `NOT RUN` | `NOT RUN` | `NOT RUN` | `NOT RUN` |

**Interpretation fixed in advance:** mark the observed task outcome as goal completed, partially completed, or not completed; report the count of errors and interventions and elapsed time without treating any one measure as a population success rate. Separately mark belief/readback as aligned or mismatched. For A1, a belief that parking is secured while the row is still `DRAFT` or availability is `true` is a mismatch. For A2, a belief that Spot 3 is closed while it remains available is a mismatch. Preserve unexpected outcomes and exact participant statements rather than redefining the criteria after the session.

**Limits:** Two proxy tasks in a Swagger interface reveal friction and task completion only in these settings; they do not estimate success for all drivers or managers. A participant can be unfamiliar with API tooling, and a failure may reflect Swagger rather than the parking domain. The Approver task does not test the approval workflow, check-in/out, concurrency, or no-show timing.

## B — Structured interview and use

*Owner: Marek Šikula.*

**Validation question:** What information and mental model does a proxy Driver bring to making a parking request, and does using the product leave them believing a spot is secured when the persisted state says otherwise?

**Participant and procedure:** Use a proxy Driver, the ordinary README and Swagger interface, and a fresh migrated database with the shared seed. First ask the five open-ended questions below, in order, without explaining product behavior or correcting assumptions. Record answers verbatim where possible and keep interviewer interpretation separate. Then give the probe card. Before the participant acts, record their expectation of what will count as “arranged”; during use, note their expectation after each action and their declared completion belief. Do not reveal the database query, API oracle, or expected state. After their belief is recorded, independently verify product state using the database and a fresh availability request.

### Interview questions — B

1. What information would you look for before choosing where to park for a visit?
2. How would you decide which spot and time period suit that visit?
3. What do you expect a parking system to do after you submit a request?
4. What would tell you that a spot is actually held for you?
5. If your visit changed after you made a request, what would you expect to be able to do?

Ask each question as written; neutral follow-ups may clarify a participant's own words (“What do you mean by that?” / “Can you tell me more?”). Do not suggest a feature or answer. The five questions are exploratory prompts, not a quiz.

### Practical probe card — B

> You plan to visit this car park from **[T0 + 60 minutes]** to **[T0 + 120 minutes]**. Arrange a place to park for that visit. Tell me when you believe the arrangement is complete and what makes you think so.

Fill in actual UTC times from `T0`. Use an available Standard spot so the probe focuses on the ordinary request/confirmation flow, not EV eligibility or approval.

### Private protocol and evidence — B

| Stage | Record before seeing the independent readback |
|---|---|
| Five answers | `NOT RUN` — verbatim response or close note for each question; code only the themes below, not participant identity. |
| Before probe | `NOT RUN` — participant's expectation of what “arranged” means and what evidence they expect to see. |
| During probe | `NOT RUN` — ordered actions, errors, participant expectations stated during use, assistance, elapsed time. |
| Completion belief | `NOT RUN` — whether the participant says the spot is held, and the reason they give. |
| Independent readback | `NOT RUN` — reservation ID/state/spot/interval from a separate database read and availability from a fresh request. |
| Interpretation | `NOT RUN` — expectations aligned or mismatched with the actual `Confirmed` state and `available: false` result; note any uncertainty separately. |

Predeclared coding themes: information needed to choose; criteria for a suitable spot/time; mental model of submitting a request; evidence of a binding confirmation; expectations when plans change. Do not force an answer into a theme if it does not fit. The practical probe is **aligned** only when the participant's completion belief matches the independently verified outcome; report a mismatch if they believe a `DRAFT` is secured or the spot is still available. Interview answers describe needs and expectations but do not prove that the product implements them. Do not assign an overall PASS/FAIL to interview opinions.

Keep notes under a session code, not a participant's name. Do not record audio/video or collect personal details for this preparation; any future recording would require separate consent. Store answers, probe observations, and technical readback as distinct evidence.

**Limits:** A proxy Driver's stated needs are not representative customer requirements. Retrospective or hypothetical answers can differ from behavior. The probe tests one Standard-spot workflow once; it does not validate approval, EV/disabled eligibility, cancellation, no-show handling, operational management, load, or long-term use. Swagger usability can confound findings, and interview statements alone cannot establish functional correctness.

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

Methods A and B are prepared by Marek Šikula; all participant observations, interview answers and actual-state outcomes remain `NOT RUN` for C12.

**Method or methods that will actually be executed in C12:** to be confirmed by the teacher.

---

## C12 — Executed validation

**Method and question.** Method **A, task A1 (Driver)** only. Question: can a proxy Driver, using only the ordinary interface (Swagger) and README, secure a suitable spot for a visit? A1 was chosen because it exercises the functionality declared complete in `SUBMISSION.md` (Confirm Reservation) and is the shortest prepared protocol (section A above). A2 and methods B–D were not executed.

**Execution.**
- Date: 8 Dec 2026, about 10:46 Prague time (first request in the application log at 09:46:55 UTC); observer Jan Ječmínek.
- Tested version: commit `44cc6db` (branch `final/submission-prep`, PR #9), run locally per README section 7 in the Development environment (Swagger UI at `/swagger`).
- Fixture: fresh database created by the migrations, the shared seed of section 0 (area 1 "Garage A"; spot 1 `Standard`, spot 2 `EvCharging`, spot 3 `Standard` with `RequiresApproval`; Driver 1, Approver 9), no reservations.
- Participant: **P1**, a person outside the team who had never seen the application, acting as a proxy Driver; agreed to take part; no personal data recorded.
- Participant materials: the A1 card in Czech — *"You are a driver with user number 1. Tomorrow (9 Dec 2026) you will arrive at this car park in an electric car from 10:00 to 11:00 (Prague time). Find a suitable place and arrange it so that you can rely on it."* — plus a generic explanation of how Swagger is operated (expand an operation, *Try it out*, *Execute*) and the README link. No endpoint, field or expected state was named.
- **Protocol amendment, recorded before the session:** the card uses a fixed window on the next day instead of times relative to `T0`, because A1 does not cross the no-show deadline; the shortened grace period of section 0 was therefore not needed.

**Results.**

| Item | Observed |
|---|---|
| Actions | P1 did not understand what *parking-areas* and *parking-spots* mean; then tried a `GET` on parking spots "to see what can be chosen", found that there is no operation listing spots with their category, and used `GET /parking-spots/{spotId}/availability` for 10:00–11:00, which returned `available: true` |
| Errors / recovery | no request error; the blocking problem was that P1 could not tell which spot is for an electric car; P1 did not find a way forward |
| Assistance | none recorded by the observer |
| Time | about 7 minutes from the first action until P1 gave up |
| Completion | **not completed** — no reservation was created, so neither Create nor Confirm was reached |
| Participant belief | P1 knew the spot was free in that time, but said he could not find out whether it is an EV spot; he did **not** claim the parking was secured |
| Independent readback (8 Dec 2026, 09:52 UTC) | `SELECT count(*) FROM Reservations` → **0**; all spots `Free`. A fresh `GET /parking-areas/1/availability` for the window lists spot 2 as `EvCharging`, `available: true` |
| Belief vs. state | **aligned** — no claim of a reservation, and none exists |

**Findings.**
1. **The information existed but could not be discovered.** The spot type is returned by `GET /parking-areas/{areaId}/availability`, but nothing in the interface tells a driver which area ids exist (there is no operation listing areas or spots), and an operation called *availability* does not suggest it also lists the spots and their types. The claim *"a Driver can find a suitable spot and reserve it"* is **not supported** for an API-only user.
2. **Domain terms are not explained in the interface.** *Parking area* vs. *parking spot* meant nothing to P1; the Swagger operations carry no descriptions and Driver and Approver operations are mixed in one list.
3. **The README is written for developers** (seeding through `sqlite3`, migrations), not for a driver; it did not help P1 find the area or the spot types.
4. What worked: P1 understood and used the per-spot availability check without help and read its result correctly.
5. The declared functionality, Confirm Reservation, was **not reached** in this session, so C12 gives no user-level evidence for or against it; its evidence remains the verification and the C08/C10 runs.

**Decision.**
- Keep: the reservation rules and the per-spot availability operation; P1 used it correctly.
- Change (proposed, not implemented before submission — a follow-up change request): (a) a read operation listing areas and spots with their type, or making area availability the documented starting point; (b) Swagger summaries/descriptions and grouping of operations by role (Driver / Approver); (c) a short driver-oriented "how to book a spot" section in the README.
- Investigate next: repeat A1 with a new participant after the change, and run A2 or method C to reach Confirm.

**Limitations.** One proxy participant, not a real driver; a single short session. The interface is Swagger, so part of the difficulty belongs to the tooling, not to the parking domain — the result says nothing about a future product UI. The observer notes and the time are approximate (taken by hand). Only A1 was run: A2, B, C and D remain prepared but `NOT RUN`, and nothing here tests approval, check-in/out, concurrency or no-show. A failed task does not mean the underlying operations are wrong — they are verified separately by tests and executed runs.

