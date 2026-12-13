# Implementation report: the admissions workflow

## 1. Summary

The graduate admissions back end now has a configurable, permission-based workflow that takes an application from submission to enrollment:

- verification with per-document review and targeted corrections;
- independent academic evaluation, optional interviews and the department's recommendation;
- committee decisions, offers, conditional acceptance, a capacity-safe waitlist, and enrollment.

The workflow is built into the existing ASP.NET Core application. It uses the same database (SQLite or SQL Server through EF Core), the same authentication, and the same form, document and validation rules. **It has no payment or financial functionality.**

Both portals use it:

- **Staff portal.** It now drives every step through the workflow API.
- **Applicant portal.** Track Order shows the workflow status and lets the applicant answer corrections, confirm interviews, respond to offers, send condition evidence, exchange messages and withdraw.

**Results:**

| Check | Outcome |
|---|---|
| Automated tests | **99 test cases pass**: the 44 earlier tests, updated where the behaviour intentionally changed, plus new workflow tests |
| Database upgrade | Dry run on a copy of the development database, with nothing lost |
| Browser walkthrough | Both portals, in both languages, with no JavaScript errors |

## 2. What was there before

- Minimal-API endpoints in `Endpoints/`:
  - the applicant API: `/api/auth`, `/api/me`, `/api/application`;
  - the staff API: `/api/admin`.
- EF Core entities in `Data/Entities.cs`. The schema was created with `EnsureCreated`, without migrations.
- Staff had one of two roles, `Admin` or `Reviewer`. An application had a 0–4 `Stage` and an `accepted`/`rejected` `Decision`, which any staff member could set freely.
- The form rules (`Domain/ApplicationRules.cs`), the document catalogue (`Domain/Catalog.cs`), upload checks, email (Log or SMTP), the Excel export, and demo data.

**Kept as they were:** the form, its fields and documents, the submission rules, the upload checks, sign-up and sign-in, the cookies and CSRF header, the rate limits, the export, and the existing endpoints. The exceptions are the two endpoints that set the stage and the decision directly, which a workflow cannot allow.

## 3. Architecture

| Layer | What was added |
|---|---|
| Domain (`Domain/`) | `Workflow.cs`: 21 statuses, the transition table and its kinds, the other workflow enums. `WorkflowSettings.cs`: the configurable policy and its validation. `Access.cs`: roles and the permission matrix. |
| Data (`Data/`) | `WorkflowEntities.cs` (26 tables), new columns in `Entities.cs`, migrations per provider, and `DatabaseMigrator.cs` (baseline, migrations, data upgrade) |
| Services (`Services/Workflow/`) | `WorkflowService` (partial classes by stage), `AccessService` (scope, assignment, conflicts), `WorkflowViews` (read models, filtered by caller), `DashboardService`, `WorkflowConfigService` (versioned configuration), `NotificationService` and `NotificationDispatcher` (outbox), and a background service for the scheduled jobs |
| API (`Endpoints/`) | `WorkflowEndpoints.cs` (applicant and staff actions, dashboards), `AdministrationEndpoints.cs` (configuration, cycles, conflicts, templates, outbox, audit), `WorkflowFilters.cs` (error mapping, `If-Match`, `Idempotency-Key`, permission filter) |

**Design rules followed throughout**

- **One place changes status.** `WorkflowService.Move` checks the table for the application's pinned workflow version, requires reasons where needed, writes the history row, increases the version, and keeps the old Stage and Decision columns in step. There is no generic status setter.
- **One rule set for buttons and endpoints.** `StaffCheck` and `ApplicantCheck` decide both what `available-actions` returns and what each endpoint accepts.
- **One save per action.** Each action loads, checks, changes and saves once. The change, its history and its queued notifications therefore commit together or not at all.
- **Explicit applicant shapes.** Applicant responses are explicit records (`ApplicantStatusDto` and the others), never entities, so internal fields cannot leak through nested objects.

## 4. Statuses and transitions

All 21 statuses from the specification, and its transition table, are implemented. Seven edges were added for real situations; each needs a reason where it is exceptional:

- schedule a cancelled or missed interview again;
- go on without an interview, when interviews are optional;
- withdraw a correction request;
- reconsider a decision before the offer is accepted.

Also implemented:

- **Corrections after verification** return the application to the stage it was in.
- **Withdrawal** follows a configurable list of statuses.
- **Switching off interviews, the waitlist or conditional acceptance** removes their statuses from the table.
- **Every table is checked** for unreachable statuses and dead ends before it can be saved.

Details are in [WORKFLOW.md](WORKFLOW.md).

## 5. Roles and permissions

- **Eight staff roles** from the specification, plus the applicant.
- **Thirty-three permissions**, checked by every endpoint. Roles are never checked by name, except for the existing staff-accounts policy.
- **Several roles per person**, each optionally limited to a department or program.
- **System administrators have no admission permissions**; a test checks this.
- **Existing accounts** were mapped: `Admin` → SystemAdministrator + AdmissionSupervisor, and `Reviewer` → AdmissionOfficer.

See [ROLES_AND_PERMISSIONS.md](ROLES_AND_PERMISSIONS.md).

## 6. Assignment

- **Automatic assignment at submission.**
  - Eligible officers: holding the role for the application's department and program, available, under their workload limit, and without a conflict of interest.
  - The lightest workload wins. Ties go to whoever was assigned least recently.
  - The pick is claimed atomically, so parallel submissions cannot overfill an officer.
- **No eligible officer** puts the application in an unassigned queue and alerts supervisors.
- **Manual assignment and reassignment** are done by supervisors. An override past availability or the workload limit needs a reason.
- **Conflicts of interest.** A matching Civil ID, a matching email or a declared conflict prevents a staff member from seeing or handling an application. This applies to officers, reviewers and interview panels, and **prevents employees from reviewing their own applications**.

## 7. Documents and corrections

- **Each document has a status:** Uploaded, PendingReview, Approved, Rejected, Waived and others. Each review is recorded, with an applicant-facing reason and an internal note.
- **Verification waits** until every current document is approved or waived; this is configurable.
- **A correction request** lists exactly which fields and documents unlock, with instructions and a deadline. Everything else stays locked.
- **Every document version is kept:** a replacement becomes current and the earlier version is marked superseded.
- **Correction deadlines.** Expired requests are not acted on automatically: officers are told and a person decides.

## 8. Evaluations, interviews, decisions, offers, waitlist and enrollment

- **Evaluations.** Criteria are configurable (default: academic 40%, preparation 35%, potential 25%) and give a weighted score out of 100.
  - **Blind review:** reviewers see others' evaluations only after submitting their own, and only if configured.
  - **Scores never decide anything.**
- **Interviews.**
  - The policy is per program: disabled, optional or required.
  - Scheduling with time zone and mode. Panels are checked for conflicts of interest and double booking.
  - Applicant confirmation, rescheduling, cancellation, attendance, and per-interviewer evaluations.
- **Decisions.**
  - The committee only. A required internal justification is kept apart from the optional applicant message.
  - Superseded decisions are kept.
- **Offers** have an expiry, one reminder, and a job that expires them.
- **Conditional acceptance.**
  - Conditions are mandatory or optional, with deadlines and a designated verifier.
  - The applicant sends evidence; staff verify or waive it.
  - The acceptance becomes final automatically when the mandatory conditions are met.
  - Enrollment conditions block enrollment only.
- **Capacity and waitlist.**
  - Seats per program and cycle are enforced with a concurrency token, so the program is **never overbooked**.
  - The waitlist is ranked by score or decision date, and ranks can be adjusted with a reason.
  - **Promotion is always a committee action**; the system only reports a free seat.
- **Enrollment.** The registrar enrolls once, with a unique student ID, and only when mandatory conditions are resolved.

## 9. History, comments and notifications

- **History.**
  - An append-only history of every action, with actor, statuses, reason, public note and visibility.
  - The applicant timeline shows only applicant-visible rows and no staff names.
  - An audit log records administrative changes.
- **Comments.** Internal notes, department and committee comments, applicant messages and correction instructions, each readable only by those allowed. **Internal notes never appear in any applicant response**; a test searches every applicant response for them.
- **Notifications.**
  - **An outbox** written in the same transaction as the change. Delivery happens afterwards, with retries after 1, 5, 15 and 60 minutes, so **a notification failure never loses a completed transition**; a test proves it.
  - **Content:** 31 events, Arabic and English templates editable by administrators, email and in-app channels, and once-only reminders.
  - **No real emails during development or tests:** development writes emails to the log, and the tests capture them in memory.

## 10. Configuration

- Workflow settings live in **immutable versions**: a default, plus optional per-program workflows.
- Submitted applications **keep their version** until an administrator migrates them, with a reason. Applications the new version cannot hold are reported, not moved.
- Configuration is validated before saving: ranges, criteria and the transition table.
- Admission **cycles** and per-program **intakes** (capacity, open or closed, department) are managed through the API.

## 11. Database and migrations

- **EF Core migrations** for SQLite and SQL Server, with **no destructive changes**:
  - 26 new tables and 28 new columns, all nullable or with defaults;
  - two unique indexes widened to "per cycle";
  - SQL that maps existing data.
- **Existing databases** made with `EnsureCreated` are recorded at the baseline migration, then upgraded in place at startup.
- **The data upgrade step** is safe to run again.
- **Back up before the first start.** On SQLite, the rebuild of `Applications` is not a single transaction.

Details, the mapping tables and the ER diagram are in [DATABASE_CHANGES.md](DATABASE_CHANGES.md).

**A defect found and fixed.** The upgrade test showed that the first version created admission cycle 1 after the foreign key to it was added. The SQLite table rebuild then failed on existing applications. The cycle is now created first.

## 12. API

- **Applicant:** 9 reads and 11 commands.
- **Staff:** about 40 endpoints.
- **Administration:** about 20 endpoints.

All commands support `If-Match` (409 `staleVersion`) and `Idempotency-Key` (safe retries; 422 on reuse with a different body). Errors use three stable shapes with codes, never internal details. See [API_GUIDE.md](API_GUIDE.md).

## 13. Security

- **Every rule is enforced on the server.** Permissions, scope, assignment, conflicts and status are checked by each endpoint, whatever the client shows.
- **Hidden existence.** An application a caller may not see is reported as 404.
- **Civil IDs** are shown, exported and searchable only for roles allowed to see them. They were removed from the general search text.
- **Concurrency.** Version checks on applications, intakes and interviews; atomic officer claims; a unique-index-backed idempotency store.
- **Authentication is unchanged:** the same cookies, CSRF header, rate limits and lockout. Staff sessions end at once when roles change.
- **Text from users** is stored as text and rendered as text in both portals.

## 14. Front-end integration

- **Staff portal (`admin.js`, `admin.css`):**
  - permission-based menus;
  - workflow status filters and pills;
  - a workflow panel with a dialog for every action;
  - document reviews, evaluations, interviews, decisions, conditions, corrections and comments;
  - the internal timeline;
  - multi-role staff accounts.
- **Applicant portal (`graduate-apply.js`, `graduate-apply.css`):** a Track Order card for corrections, interviews, the offer, conditions, messages and withdrawal.
- **Both** send `If-Match` and `Idempotency-Key`, and use the server's available actions.

See [FRONTEND_INTEGRATION.md](FRONTEND_INTEGRATION.md).

## 15. Tests

There are 99 test cases (`dotnet test`, about 30 seconds) covering:

- the transition table and settings;
- the full path to enrollment, corrections, blind review and interviews;
- offers, conditions, the waitlist and capacity;
- withdrawal and refused transitions;
- applicant isolation and leak checks;
- concurrency and idempotency, and history integrity;
- assignment fairness and conflicts;
- jobs, reminders and expiry, overdue alerts and failed emails;
- configuration versioning, dashboards by role, and the in-place database upgrade;
- all the earlier behaviour.

See [TESTING_GUIDE.md](TESTING_GUIDE.md).

## 16. Assumptions, limitations and next steps

**Assumptions.** Where the specification left a policy open, it was made configurable and documented in [WORKFLOW.md](WORKFLOW.md#11-assumptions):

- withdrawal is allowed up to an accepted offer;
- interviews are optional;
- an expired correction is decided by a person;
- an offer can be accepted while conditions are pending;
- the waitlist is ranked by score;
- there are 15 seats per program;
- a program's department is its college.

**Limitations**

- **Screens.** The staff portal has no screens yet for:
  - the new dashboards (statistics, workloads, overdue);
  - workflow configuration, cycles and intakes;
  - conflicts of interest, notification templates and the outbox;
  - the audit log and the staff inbox.

  These are available through the API ([API_GUIDE.md](API_GUIDE.md#administration-endpoints)) and are the natural next step.
- **Notification channels.** Only email and in-app; there is no SMS channel.
- **Interview no-show.** The path (attendance recorded as absent, then back to Interview Required) is implemented but not covered by an automated test. Cancellation and rescheduling are.
- **More than one server.** The scheduled jobs run inside the web application. With more than one server, set `Workflow:BackgroundJobs=false` on all but one.
- **Document reading.** It is still the demo reader, as before; this is unrelated to the workflow.

**Before the first start on real data**

1. Back up the database and the `uploads` folder.
2. Start the new version once and check the log for the upgrade summary.
3. Review the staff roles: assign department heads, reviewers, interviewers, the committee and the registrar, and limit roles to departments or programs where needed.
4. Check the cycle's dates, and the capacity and department of each program (`/api/admin/cycles`, `/api/admin/intakes`).
5. Review the workflow defaults and the notification wording.
