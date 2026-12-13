# The admissions workflow

This document describes how a graduate application moves from submission to enrollment: the statuses, the transitions between them, who moves an application, and what the system does automatically.

The workflow is built into the existing ASP.NET Core back end. The code is in:

| Path | What it holds |
|---|---|
| `src/Aasu.GraduateApply/Domain/Workflow.cs` | Statuses, the transition table, and the other workflow enums |
| `src/Aasu.GraduateApply/Domain/WorkflowSettings.cs` | The configurable settings and their validation |
| `src/Aasu.GraduateApply/Domain/Access.cs` | Roles and permissions |
| `src/Aasu.GraduateApply/Services/Workflow/` | The services. `WorkflowService.*.cs` holds the actions, `WorkflowViews.cs` the read models, `DashboardService.cs` the lists and dashboards, `Notifications.cs` the outbox, and `WorkflowService.Jobs.cs` the scheduled jobs. |
| `src/Aasu.GraduateApply/Endpoints/WorkflowEndpoints.cs` | Workflow API |
| `src/Aasu.GraduateApply/Endpoints/AdministrationEndpoints.cs` | Workflow configuration, cycles, conflicts, templates and audit API |

## 1. Stages

```mermaid
flowchart LR
  A[Creation] --> B[Submission] --> C[Verification] --> D[Academic review] --> E{Interview?}
  E -- optional / required --> F[Interview] --> G[Department review]
  E -- no --> G
  G --> H[Committee] --> I[Decision] --> J[Offer] --> K[Enrollment]
```

| Stage | Who works on it | Statuses |
|---|---|---|
| Creation | Applicant | Draft |
| Submission | Applicant, then the system | Submitted |
| Verification | Admission officer | UnderVerification, ActionRequired, Resubmitted, Verified |
| Academic review | Department head and academic reviewers | AcademicReview |
| Interview (optional) | Department head and interviewers | InterviewRequired, InterviewScheduled, InterviewCompleted |
| Department review | Department head | DepartmentReview |
| Committee | Admissions committee | CommitteeReview, Waitlisted |
| Decision | Admissions committee | Accepted, ConditionallyAccepted, Rejected |
| Offer | Applicant, and the committee for conditions | OfferAccepted, OfferDeclined, OfferExpired |
| Enrollment | Registrar | Enrolled |
| Any time before a final status | Applicant | Withdrawn |

## 2. Statuses

An application's status is stored by name in `Applications.Status`. The default workflow has 21 statuses.

| Status | Arabic label | English label | Group | Final |
|---|---|---|---|---|
| Draft | مسودة | Draft | draft | |
| Submitted | تم التقديم | Submitted | verification | |
| UnderVerification | قيد التدقيق | Under verification | verification | |
| ActionRequired | مطلوب إجراء | Action required | verification | |
| Resubmitted | أعيد التقديم | Resubmitted | verification | |
| Verified | تم التدقيق | Verified | academic | |
| AcademicReview | التقييم الأكاديمي | Academic review | academic | |
| InterviewRequired | مطلوب مقابلة | Interview required | interview | |
| InterviewScheduled | تم تحديد موعد المقابلة | Interview scheduled | interview | |
| InterviewCompleted | اكتملت المقابلة | Interview completed | interview | |
| DepartmentReview | مراجعة القسم | Department review | academic | |
| CommitteeReview | مراجعة لجنة القبول | Committee review | committee | |
| Accepted | مقبول | Accepted | decided | |
| ConditionallyAccepted | مقبول بشروط | Conditionally accepted | decided | |
| Waitlisted | قائمة الانتظار | Waitlisted | decided | |
| Rejected | غير مقبول | Not accepted | decided | yes |
| OfferAccepted | تم قبول العرض | Offer accepted | offer | |
| OfferDeclined | تم رفض العرض | Offer declined | offer | yes |
| OfferExpired | انتهت مهلة العرض | Offer expired | offer | yes |
| Withdrawn | منسحب | Withdrawn | withdrawn | yes |
| Enrolled | مسجّل | Enrolled | enrolled | yes |

Groups are used by the dashboards and by the `status` filter of the staff list. The filter accepts a status name (`CommitteeReview`), a group name (`verification`), or one of the filter values used before the workflow (`new`, `review`, `pending`, `accepted`, `rejected` and others).

**The columns from before the workflow are kept up to date.** `Applications.Stage` (0–4), `Decision` (`accepted`, `rejected` or null) and `DecidedAt` are recalculated from the status on every change (`WorkflowService.Project`). Reports and screens that still read them go on working.

## 3. Transitions

Every status change goes through one method, `WorkflowService.Move`. It does four things:

1. It refuses any move that is not in the transition table for the application's workflow version, with 409 `invalidTransition`.
2. It requires a reason for Return and Exceptional moves.
3. It writes the history row.
4. It increases the application's `Version`, which is how concurrent changes are detected.

There is no endpoint that sets a status directly. Each status change is the result of a named action, such as `verify`, `decision` or `withdraw`.

### Transition kinds

| Kind | Meaning | Reason required |
|---|---|---|
| Normal | A step of the default workflow, taken by a person | No (some actions ask for one anyway) |
| System | Taken by the system when a condition is met | No |
| Return | Back to an earlier stage | **Yes** |
| Exceptional | Outside the normal path | **Yes** |
| Correction | Into and out of a correction requested after verification | Instructions are required |
| Withdrawal | The applicant withdraws, as allowed by the withdrawal policy | Optional |

### The default table (the specification's table)

| From | To | Kind | Triggered by |
|---|---|---|---|
| Draft | Submitted | Normal | Applicant submits |
| Submitted | UnderVerification | Normal | Officer starts verification |
| UnderVerification | ActionRequired | Normal | Officer requests corrections |
| UnderVerification | Verified | Normal | Officer verifies; every current document must be approved or waived |
| ActionRequired | Resubmitted | Normal | Applicant resubmits |
| Resubmitted | UnderVerification | Normal | Officer starts verification again |
| Verified | AcademicReview | Normal | Department head assigns reviewers |
| AcademicReview | InterviewRequired | Normal | All reviewers submitted, and the interview policy is Required. Or the department head recommends an interview. |
| AcademicReview | DepartmentReview | Normal | All reviewers submitted (and at least `MinimumReviewers`), or the department head completes the review |
| InterviewRequired | InterviewScheduled | Normal | Interview scheduled |
| InterviewScheduled | InterviewCompleted | System | The whole panel has submitted its evaluations |
| InterviewCompleted | DepartmentReview | System | Straight after completion; the results go to the department |
| DepartmentReview | AcademicReview | Return | Department head asks for further review |
| DepartmentReview | InterviewRequired | Normal | Department head recommends an interview |
| DepartmentReview | CommitteeReview | Normal | Department head forwards to the committee |
| CommitteeReview | Accepted / ConditionallyAccepted / Waitlisted / Rejected | Normal | Committee decision |
| CommitteeReview | DepartmentReview | Return | Committee sends it back |
| Waitlisted | Accepted / ConditionallyAccepted | Normal | Promotion from the waitlist (needs a free seat) |
| Waitlisted | Rejected | Normal | Committee decision |
| ConditionallyAccepted | Accepted | System | Every mandatory admission condition is satisfied or waived |
| ConditionallyAccepted | OfferDeclined | Normal | Applicant declines |
| ConditionallyAccepted | OfferExpired | System | Offer deadline passed |
| Accepted | OfferAccepted | Normal | Applicant accepts |
| Accepted | OfferDeclined | Normal | Applicant declines |
| Accepted | OfferExpired | System | Offer deadline passed |
| OfferAccepted | Enrolled | Normal | Registrar enrolls; mandatory conditions must be resolved |

### Edges added to the default table

These keep real situations inside the workflow, so that nobody needs a generic status setter.

| From | To | Kind | Why |
|---|---|---|---|
| InterviewScheduled | InterviewRequired | System | The interview was cancelled or the applicant did not attend, so it is scheduled again |
| InterviewRequired | DepartmentReview | Exceptional | Go on without the interview. This edge is removed when the interview policy is Required. |
| ActionRequired | UnderVerification | Exceptional | Withdraw a correction request |
| Accepted, ConditionallyAccepted, Waitlisted, Rejected | CommitteeReview | Exceptional | Reconsider a decision. This is not possible once an offer has been accepted. |
| Each later review stage (see below) | ActionRequired | Correction | A correction requested after verification |
| UnderVerification | each later review stage | Correction | Return to that stage once the correction is verified |
| Each withdrawable status | Withdrawn | Withdrawal | From `WithdrawableStatuses` |

The later review stages are Verified, AcademicReview, InterviewRequired, InterviewScheduled, InterviewCompleted, DepartmentReview and CommitteeReview.

### The diagram

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> Submitted
  Submitted --> UnderVerification
  UnderVerification --> ActionRequired
  UnderVerification --> Verified
  ActionRequired --> Resubmitted
  ActionRequired --> UnderVerification: exceptional
  Resubmitted --> UnderVerification
  Verified --> AcademicReview
  AcademicReview --> InterviewRequired
  AcademicReview --> DepartmentReview
  InterviewRequired --> InterviewScheduled
  InterviewRequired --> DepartmentReview: exceptional
  InterviewScheduled --> InterviewCompleted: system
  InterviewScheduled --> InterviewRequired: system
  InterviewCompleted --> DepartmentReview: system
  DepartmentReview --> AcademicReview: return
  DepartmentReview --> InterviewRequired
  DepartmentReview --> CommitteeReview
  CommitteeReview --> DepartmentReview: return
  CommitteeReview --> Accepted
  CommitteeReview --> ConditionallyAccepted
  CommitteeReview --> Waitlisted
  CommitteeReview --> Rejected
  Waitlisted --> Accepted
  Waitlisted --> ConditionallyAccepted
  Waitlisted --> Rejected
  ConditionallyAccepted --> Accepted: system
  ConditionallyAccepted --> OfferDeclined
  ConditionallyAccepted --> OfferExpired: system
  Accepted --> OfferAccepted
  Accepted --> OfferDeclined
  Accepted --> OfferExpired: system
  OfferAccepted --> Enrolled
  Rejected --> [*]
  OfferDeclined --> [*]
  OfferExpired --> [*]
  Enrolled --> [*]
  Withdrawn --> [*]
```

For readability the diagram leaves out the correction, withdrawal and reconsideration edges listed above.

### Settings that change the table

| Setting | Effect on the table |
|---|---|
| `InterviewPolicy: Disabled` | Removes every edge into or out of the three interview statuses |
| `InterviewPolicy: Required` | Removes InterviewRequired → DepartmentReview. Forwarding to the committee also needs a completed interview. |
| `WaitlistEnabled: false` | Removes Waitlisted |
| `ConditionalAcceptanceEnabled: false` | Removes ConditionallyAccepted |
| `WithdrawableStatuses` | Sets which statuses have a Withdrawal edge |

When a workflow version is saved, its table is checked (`StatusFlow.Problems`). Every status it uses must be reachable from Draft (otherwise `unreachable:<status>`). Every reachable status that is not final must still have a way to a final status (otherwise `noCompletionPath:<status>`).

## 4. What each step does

### Submission

`POST /api/applications/{id}/submit` does all of the following in one transaction:

1. Validates the application with the existing rules (`ApplicationRules`): required fields, required documents and the deadline.
2. Checks that the cycle is open (`cycleNotOpen` before it opens, `deadlinePassed` after its deadline), that the program's intake is open (`programClosed`), and that the applicant has no other submitted application to the same program in the same cycle (`duplicateApplication`). Missing information gives 400 `incomplete`, with the same error list the form uses.
3. Gives the application its number and reference (for example `AASU-PG-2027-0001`) and locks the form.
4. Pins the workflow version: the program's own configuration if it has one, otherwise the default.
5. Routes the application to its department: the department set on the program's intake, or the program's college if none is set.
6. Sets the documents to PendingReview.
7. Assigns an admission officer when automatic assignment is on (see section 5).
8. Queues the "submitted" notifications.

A second submit is refused with `submitted`. With an `Idempotency-Key` header, a network retry gets the first answer back instead (see [API_GUIDE.md](API_GUIDE.md)).

### Verification

1. The officer starts verification. Submitted or Resubmitted becomes UnderVerification.
2. The officer reviews each current document: **approve**, **reject** (with a reason the applicant sees) or **waive**. A review can be changed until verification ends.
3. The officer either:
   - **verifies**: allowed only when every current document is Approved or Waived, if `RequireDocumentApproval` is on. Otherwise the action is blocked with `documentsNotApproved`. The department is told.
   - **requests corrections**: one request lists the fields to correct and the documents to replace, with instructions and a deadline (`CorrectionDeadlineDays` by default). Only those items unlock; everything else stays locked.
4. The applicant corrects the listed fields (`PUT /corrections`), uploads replacement documents (`POST /corrections/documents/{key}`) and resubmits. Resubmitting is refused until every listed item has been answered. The application keeps its reference and returns to the same officer.

**Corrections after verification.** An officer (or a supervisor) can request a correction while the application is in a later stage, for example DepartmentReview. The application goes to ActionRequired, and the stage is recorded on the correction request. After the applicant resubmits and the officer verifies again, the application goes **back to that stage**, not to Verified.

**Every document version is kept.** A replacement document becomes the current version. The earlier version stays in the database and on disk, marked as superseded (`IsCurrent = false`, `SupersededAt`). It also stays linked to the correction request that replaced it.

### Academic review

1. The department head assigns one or more academic reviewers (`assign-reviewers`). Verified becomes AcademicReview. Doing this from DepartmentReview sends the application back for further review and needs a reason.
2. Each reviewer submits one evaluation: a score for each configured criterion (default criteria: academic 40%, preparation 35%, potential 25%, each scored out of 10), a recommendation and internal comments. The weighted score is shown on a 0–100 scale.
3. **Blind review.** A reviewer sees only their own evaluation until they have submitted it. After that they also see the others' evaluations, but only when `ReviewersSeeOthersAfterSubmit` is on. The department head, the committee and supervisors see every evaluation.
4. When every assigned reviewer has submitted, and at least `MinimumReviewers` have, the application moves on automatically. It goes to InterviewRequired when the interview policy is Required, and to DepartmentReview otherwise. The department head can also close the review by hand (`complete-academic-review`) once the reviews are in.

**Scores never decide anything.** They are information for the department and the committee. No status change is triggered by a score.

### Interview (optional)

- **Policy.** `InterviewPolicy` is Disabled, Optional or Required. Each program can have its own workflow configuration with its own policy.
- **Scheduling.** Someone with `interviews.schedule` (the department head or a supervisor) schedules the interview from InterviewRequired:
  - time, length, time zone and mode (InPerson or Online), with a location or meeting URL;
  - a panel of interviewers, each holding the Interviewer role for the program, with no conflict of interest, and not booked on another interview at an overlapping time.
- **After scheduling.**
  - The applicant confirms the interview.
  - Staff can change the details (PATCH), reschedule (with a reason), cancel, and record attendance.
  - A no-show or a cancellation returns the application to InterviewRequired, so the interview can be scheduled again.
- **Completion.** Each panel member submits a score, a recommendation and comments. When the whole panel has submitted, the interview is Completed and the application goes to DepartmentReview with the results.

### Department review and the committee

- The department head records a recommendation:
  - RecommendAcceptance, RecommendConditionalAcceptance or RecommendRejection are recorded for the committee.
  - RecommendInterview sends the application to InterviewRequired.
  - RequestFurtherReview sends it back to AcademicReview.
- **Forwarding to the committee** needs a recommendation of acceptance, conditional acceptance or rejection (when `RequireDepartmentRecommendation` is on). When interviews are Required, it also needs a completed interview.
- **The committee decides:** Accepted, ConditionallyAccepted (with at least one condition), Waitlisted or Rejected.
  - An **internal justification** is required. It is never shown to the applicant.
  - The **message to the applicant** is optional and is kept separately.
  - Each decision is stored in `Decisions`. A reconsidered decision marks the earlier one as superseded; it is never overwritten.

### Offers, conditions and enrollment

- **Offers.** Accepted and ConditionallyAccepted create an **offer** that expires after `OfferExpiryDays`. The applicant accepts or declines it. An unanswered offer expires through the scheduled job, which frees the seat.
- **Conditional acceptance.**
  - **Admission conditions** are set by the committee with the decision. Each has a title, an optional description, an optional deadline, whether it is mandatory, and optionally the staff member who verifies it.
  - The applicant sends evidence: a file, a note, or both. The verifier (registrar, officer, supervisor or committee) approves or rejects it. Rejected evidence can be sent again. The committee or a supervisor can also waive a condition.
  - When every mandatory admission condition is satisfied or waived, ConditionallyAccepted becomes Accepted automatically. If the applicant had already accepted the offer, it then becomes OfferAccepted.
  - The applicant may accept the offer while conditions are still pending, if `AllowOfferAcceptanceWithPendingConditions` is on. The status stays ConditionallyAccepted and the acceptance is recorded until the conditions are met.
  - **Enrollment conditions** can be added after a final acceptance. They do not change the admission, but they block enrollment while they are unresolved.
- **Enrollment.** The registrar enrolls from OfferAccepted, with a student ID. Enrollment is refused with `conditionsPending` while any mandatory condition is unresolved. An application is enrolled only once; a repeat is refused or, with the same Idempotency-Key, answered from the first request.

### Waitlist and capacity

- Each program has an **intake** per cycle with a capacity (15 seats by default), which can be changed or set to no limit.
- Seats are taken by Accepted, ConditionallyAccepted, OfferAccepted and Enrolled applications.
- When `EnforceCapacity` is on, accepting or promoting needs a free seat (`noSeats` otherwise). The intake row has a version that acts as a concurrency token, so two decisions racing for the last seat cannot both succeed. **The program cannot be overbooked.**
- A Waitlisted application is ranked within its program, by evaluation score or by decision date (`WaitlistRanking`). The committee can move it to another rank, with a reason; the history is kept in the timeline.
- **Promotion is always a human decision.** When a seat frees up (an offer declined or expired, or a withdrawal) and someone is on that program's waitlist, the committee is told that a seat is available. Nobody is promoted automatically. Promoting anyone other than the first on the list needs a justification.

### Withdrawal

The applicant can withdraw from any status in `WithdrawableStatuses`. By default that is every status after submission up to and including OfferAccepted. Withdrawal closes whatever is still open: a pending offer, active interviews, the waitlist entry, an open correction request and current assignments. A freed seat is reported to the committee when someone is on the waitlist.

### Returns and exceptional moves

`POST /api/applications/{id}/return` with `{ "toStatus": "...", "reason": "..." }`. Only Return and Exceptional edges of the application's table are possible here, and each needs a reason. Who may use each edge:

| Edge | Who |
|---|---|
| CommitteeReview → DepartmentReview | Admissions committee |
| DepartmentReview → AcademicReview | Department head, or a supervisor (override) |
| InterviewRequired → DepartmentReview | Department head, or a supervisor (override) |
| ActionRequired → UnderVerification | The assigned officer, or a supervisor (override) |
| A decision → CommitteeReview | Admissions committee, and only before an offer has been accepted |

## 5. Assignment

**Automatic assignment** happens at submission when `AutoAssignment` is on.

- **Eligible officers** are active, hold the Admission Officer role for the application's department and program, are available (`IsAvailable`, and not before `UnavailableUntil`), are below their maximum workload (`MaxWorkload`, or the workflow's `DefaultMaxWorkload`), and have no conflict of interest with the applicant.
- The officer with the **fewest open applications** gets it. Open means applications in Submitted, UnderVerification, ActionRequired or Resubmitted.
- **Ties** go to whoever was assigned least recently, then to the lowest staff id. Equal officers therefore take turns.
- The pick is claimed with an atomic update, so two submissions at the same moment cannot both take an officer's last free slot.
- If **no officer is eligible**, the application waits in the unassigned queue (`GET /api/admissions/applications/unassigned`) and supervisors are told.

**Manual assignment and reassignment** (`assign`, `reassign`) are done by the Admission Supervisor.

- Assigning someone who is unavailable or at their maximum workload counts as an **override**. It needs `"override": true` and a reason.
- Reassigning keeps every review, comment and history row with the application.

**Conflicts of interest.** A staff member is never eligible for, and cannot see, an application when any of these is true:

- their Civil ID is the applicant's Civil ID, so they are reviewing **their own application**;
- their email address is the applicant's email address;
- a conflict was recorded for them and this applicant (`/api/admin/conflicts`).

This applies to officers, reviewers and interview panels, and to lists, search, dashboards and exports.

## 6. History and timelines

- **Append-only history.** Every action writes an `Events` row, including actions that do not change the status, such as document reviews, comments and offer responses. A row records who acted (applicant, staff or system), from and to status, the reason, a note for the applicant, structured data and a visibility. Rows are never updated or deleted.
- **Applicant timeline** (`GET /api/applications/{id}/timeline`). Only rows marked Applicant are shown, with the public note and never the internal reason. The actor is shown only as `applicant`, `admissions` or `system`, never as a staff member's name.
- **Internal timeline.** Staff see every row in the workflow view (`GET /api/applications/{id}/workflow`). `GET /audit-history` adds the audit-log records about the application. It is for staff who can open the application and hold `audit.view` or `applications.view.all`.
- **The audit log** (`AuditLogs`) records administrative changes: staff accounts, role grants, workflow versions, cycles, intakes, conflicts and templates.

## 7. Comments and messages

| Kind | Who writes | Who reads |
|---|---|---|
| InternalNote | Any staff with `comments.internal` | Staff who can open the application |
| DepartmentComment | `comments.department` | Holders of `comments.department` |
| CommitteeComment | `comments.committee` | Holders of `comments.committee` |
| ApplicantMessage | Staff with `messages.applicant`, or the applicant | The applicant and staff |
| CorrectionInstruction | Only with a correction request | The applicant and staff |

**Internal notes never reach the applicant.** Applicant endpoints return only explicit record types (`ApplicantStatusDto` and the others in `Services/Workflow/WorkflowViews.cs`), never entities. A nested object therefore cannot carry an internal note, a justification, a reviewer comment, a score or a staff name. A test checks every applicant response for these values.

## 8. Notifications

- **Outbox.** Notifications are queued in the `Notifications` table, in the same save as the change that caused them. Nothing is sent inside the request.
- **Delivery.** A background service sends queued emails every minute (`Workflow:JobIntervalSeconds`).
  - A failed delivery is retried after 1, 5, 15 and 60 minutes, then marked Failed.
  - A system administrator can retry it by hand (`POST /api/admin/notification-deliveries/{id}/retry`).
- **A failed notification never undoes a completed transition.** The status change has already been saved by the time anything is sent.
- **In-app notifications** are listed at `GET /api/notifications` (applicants) and `GET /api/admin/inbox` (staff).
- **Templates.** Each event has Arabic and English subject and body templates. A system administrator can edit them, and switch email or in-app delivery on and off per event. Placeholders: `{{reference}}`, `{{name}}`, `{{program}}`, `{{status}}`, `{{deadline}}`, `{{date}}`, `{{message}}`, `{{instructions}}`, `{{studentId}}`.
- **Events:** submitted, assigned, reassigned, unassigned, correctionsRequested, correctionReminder, correctionExpired, resubmitted, verified, reviewerAssigned, readyForDepartment, interviewScheduled, interviewChanged, interviewCancelled, forwardedToCommittee, decision, conditionalAcceptance, conditionAdded, conditionReviewed, conditionDeadline, conditionEvidence, conditionsMet, offerReminder, offerExpired, offerResponse, seatAvailable, enrolled, withdrawn, reviewOverdue, message, applicantMessage.
- **No real emails outside production.**
  - `Email:Mode` is `Log` by default, which writes emails to the server log.
  - The automated tests replace the email sender with an in-memory one and turn the background service off.
  - Real email is sent only with `Email:Mode=Smtp`.

## 9. Scheduled jobs

These run every minute in the background service. They can also be run on demand with `POST /api/admin/jobs/run` (system administrator). Each application is handled and saved on its own, so one failure does not hold up the others. Every job is safe to run again.

| Job | What it does |
|---|---|
| Offer reminders and expiry | Sends one reminder `ReminderDaysBefore` days before expiry. When the offer expires, the application becomes OfferExpired, the seat is freed and the committee is told. |
| Correction reminders and expiry | Sends one reminder before the deadline. When the deadline passes, the request is marked Expired and the officer (or, with no officer, the supervisors) is told. **The application stays where it is**, so that a person decides what happens next. |
| Condition deadlines | Sends a reminder before the deadline. A condition not met by its deadline expires, and the committee and registrar are told. Evidence already sent and waiting for review is left alone. An expired mandatory condition keeps the admission conditional and blocks enrollment until the committee acts. |
| Overdue alerts | When a stage held by staff has waited longer than `ReviewDeadlineDays`, whoever holds it and the supervisors are told **once per stage**. |
| Email delivery | Sends queued emails, with the retries described in section 8 |
| Clean-up | Removes stored Idempotency-Key answers older than 2 days |

Turn the background service off with `Workflow:BackgroundJobs=false`. It is off in the test environment, where the tests run the jobs directly.

## 10. Configuration and versions

The workflow settings are stored as JSON in **workflow versions**.

- There is a default workflow, and a program can have its own.
- Saving a change creates a **new version**. Earlier versions are never modified.
- A submitted application keeps the version it was submitted under. A system administrator can move applications to the latest version (`POST /api/workflows/{id}/migrate`) with a reason. Applications whose current status the new version no longer allows stay where they are and are listed in the answer.
- `POST /api/workflows/validate` checks settings without saving them. `GET /api/workflows/defaults` returns the default settings.

| Setting | Default | Allowed |
|---|---|---|
| `AutoAssignment` | true | |
| `DefaultMaxWorkload` | 30 | 1–500 |
| `MinimumReviewers` | 1 | 0–10 |
| `InterviewPolicy` | Optional | Disabled, Optional, Required |
| `RequireDepartmentRecommendation` | true | |
| `RequireDocumentApproval` | true | |
| `CorrectionDeadlineDays` | 7 | 1–90 |
| `OfferExpiryDays` | 14 | 1–120 |
| `ReviewDeadlineDays` | 7 | 1–90 |
| `ReminderDaysBefore` | 2 | Fewer than both the correction and the offer deadline |
| `EnforceCapacity` | true | |
| `WaitlistEnabled` | true | |
| `WaitlistRanking` | Score | Score, DecisionDate |
| `ConditionalAcceptanceEnabled` | true | |
| `AllowOfferAcceptanceWithPendingConditions` | true | |
| `ReviewersSeeOthersAfterSubmit` | true | |
| `WithdrawableStatuses` | Every status from Submitted to OfferAccepted | Not Draft, not a final status |
| `Criteria` | academic 40, preparation 35, potential 25 (each scored out of 10) | 1–20 criteria (required when reviewers are required). Key matches `^[a-zA-Z][a-zA-Z0-9_-]{0,39}$`. Weight above 0 and up to 100. Maximum score 1–100. |

**Cycles and intakes.**

- Admission cycles have a name, academic year, semester, opening date and deadline.
- Each cycle has one intake per program, holding capacity, open or closed, and department.
- Submissions are refused when the cycle or the program's intake is closed.
- Cycle 1 is created from the existing `Admissions:Deadline` setting the first time the upgraded application starts.

## 11. Assumptions

The specification left these policy points open. Each was made configurable where practical.

| Point | What the system does | Where to change it |
|---|---|---|
| Withdrawal | Allowed from submission up to and including OfferAccepted; not after enrollment | `WithdrawableStatuses` |
| Interviews | Optional by default | `InterviewPolicy`, per program |
| Correction deadline passes | The request expires and a person decides; the application is not rejected automatically | Fixed: no automatic rejection |
| Offer accepted with pending conditions | Allowed; enrollment waits for the conditions | `AllowOfferAcceptanceWithPendingConditions` |
| Reviewers seeing other evaluations | Only after submitting their own | `ReviewersSeeOthersAfterSubmit` |
| Waitlist order | By evaluation score | `WaitlistRanking` |
| Seats | 15 per program per cycle, enforced | Intakes and `EnforceCapacity` |
| Promotion from the waitlist | Always a committee decision; the system only reports a free seat | Fixed |
| Department of an application | The program's college, unless the intake names a department | `PUT /api/admin/intakes/{id}` |
| System administrators | No admission permissions unless they are also given an admissions role | Roles (see [ROLES_AND_PERMISSIONS.md](ROLES_AND_PERMISSIONS.md)) |
