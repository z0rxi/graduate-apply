# Database changes

The workflow adds tables and columns to the existing database. **No table, column or row is deleted, renamed or changed in type.** The columns the portal used before the workflow (`Applications.Stage`, `Decision`, `DecidedAt`, `Staff.Role`) are kept and stay up to date.

The schema is now managed with **Entity Framework Core migrations**, with one set per database provider:

| Migration | SQLite (`Data/Migrations/Sqlite`) | SQL Server (`Data/Migrations/SqlServer`) | What it does |
|---|---|---|---|
| InitialCreate | `20261213134247` | `20261213134254` | The schema as it was before the workflow. It is the baseline (see below). |
| Workflow | `20261213135145` | `20261213135154` | Adds 26 tables, 28 columns and their indexes. Creates admission cycle 1. |
| WorkflowData | `20261213135415` | `20261213135423` | Maps existing applications, documents, history and staff accounts to the workflow (SQL `UPDATE` and `INSERT` only) |
| ConditionEvidenceLink | `20261213142916` | `20261213142922` | Links a condition's evidence to its document (index and foreign key) |

## Before upgrading: back up

**Back up the database and the `uploads` folder before the first start of the new version.** The upgrade runs automatically when the application starts. It adds to the data without removing any, but a backup is the way back if anything goes wrong while it runs.

- **SQLite**: stop the application and copy `App_Data/graduate-apply.db` (and any `-wal` and `-shm` files next to it).
- **SQL Server**: take a full backup.

**Why this matters for SQLite in particular.** SQLite cannot add a foreign key to an existing table, so EF Core rebuilds `Applications` to add the two new keys (to `Cycles` and `WorkflowVersions`). It copies the rows to a new table, drops the old one and renames the new one. EF runs the rebuild outside the main migration transaction:

1. commit;
2. `PRAGMA foreign_keys = 0`;
3. drop and rename in their own transaction;
4. `PRAGMA foreign_keys = 1`.

The upgrade is therefore **not one atomic step on SQLite**. If the process is killed in the middle, restore the backup and start again. On SQL Server, adding a foreign key is an `ALTER TABLE`, and each migration runs in a single transaction.

## How an existing database is upgraded

`Data/DatabaseMigrator.cs` runs at every start, before the application takes requests.

1. **Baseline.**
   - The databases created before this change were made with `EnsureCreated`, so they have no `__EFMigrationsHistory` table. Their schema matches InitialCreate exactly.
   - The migrator detects such a database: it has an `Applicants` table and no history table. It records InitialCreate as already applied, without running it. Nothing else is touched.
   - If a database has the workflow tables but no history, the migrator stops with an error and changes nothing. Restore a backup in that case.
2. **Migrations.** The pending migrations run: Workflow, WorkflowData and ConditionEvidenceLink.
3. **Data upgrade (`UpgradeAsync`).** This step is safe to run again; once done, later starts find nothing to do. It:
   - copies the first cycle's deadline, oldest language-test date and reference prefix from the existing `Admissions` settings, once;
   - creates a seat intake (15 seats, routed to the program's college) for every program in every cycle that lacks one;
   - creates the default workflow configuration and the notification templates, if missing. Existing wording is never overwritten.
   - for applications submitted before the workflow, sets the department, pins the default workflow version, and sets the status date;
   - for decisions made before the workflow:
     - writes a decision record with the internal justification "Recorded before the admissions workflow was introduced.";
     - gives each accepted application an offer to answer, expiring `OfferExpiryDays` after the upgrade;
   - rebuilds the search text without Civil IDs, so that only staff allowed to see Civil IDs can search by one.

A database created fresh gets all migrations and then the same data step.

### The cycle-1 ordering fix

Every existing application is placed in admission cycle 1 (`Applications.CycleId` defaults to 1). The row for cycle 1 must therefore exist before the foreign key from `Applications` to `Cycles` is added: the SQLite rebuild copies the rows with foreign keys enforced. The upgrade test found this. The first version created the cycle in WorkflowData, after the key, and the upgrade of a real pre-workflow database failed.

The Workflow migration now inserts cycle 1 just before adding the key. The values come from the defaults in `appsettings.json`; `UpgradeAsync` then copies any customised values once. A test (`UpgradeTests`) builds a database as the old version did, fills it, and upgrades it.

## How existing data is mapped

**Application status** (WorkflowData):

| Before | Status |
|---|---|
| Not submitted (`SubmittedAt` is null) | Draft |
| `Decision = accepted` | Accepted |
| `Decision = rejected` | Rejected |
| `Stage = 0` | Submitted |
| `Stage = 1` | UnderVerification |
| `Stage = 2` | AcademicReview |
| `Stage = 3` or later, no decision | CommitteeReview |

- `StatusChangedAt` = the decision date, or else the submission date.
- **Documents** of submitted applications become PendingReview. Drafts keep the default, Uploaded.
- **History rows.** `submitted`, `stage` and `decision` events become visible to the applicant, as they were before on Track Order. `submitted` events are marked as made by the applicant.
- **Staff roles:**

| `Staff.Role` before | Role grants added |
|---|---|
| `Admin` | SystemAdministrator, AdmissionSupervisor |
| `Reviewer` (anything else) | AdmissionOfficer |

`Admin` is deliberately **not** given the Admissions Committee role. Decisions need an explicit grant.

**Verified on a copy of the real development database.** The dry run used a copy, not the database itself. It had 38 applications, 233 documents and 73 history rows before the upgrade and the same counts after it. Nothing was lost.

## New tables

```mermaid
erDiagram
  Applicants ||--o{ Applications : "submits"
  Cycles ||--o{ Applications : "contains"
  Cycles ||--o{ Intakes : "seats per program"
  WorkflowDefinitions ||--o{ WorkflowVersions : "versions"
  WorkflowVersions ||--o{ Applications : "pinned to"
  Applications ||--o{ Documents : "has (all versions)"
  Documents ||--o{ DocumentReviews : "reviewed"
  Applications ||--o{ Events : "history"
  Applications ||--o{ Assignments : "officer / reviewers"
  Staff ||--o{ Assignments : "assigned"
  Staff ||--o{ RoleGrants : "holds"
  Staff ||--o{ Conflicts : "declared"
  Applicants ||--o{ Conflicts : "with"
  Applications ||--o{ Corrections : "requests"
  Corrections ||--o{ CorrectionItems : "items"
  Corrections ||--o{ Documents : "replacements"
  Applications ||--o{ Evaluations : "academic"
  Evaluations ||--o{ EvaluationScores : "per criterion"
  Applications ||--o{ Reviews : "department"
  Applications ||--o{ Interviews : "schedules"
  Interviews ||--o{ InterviewParticipants : "panel"
  Applications ||--o{ Decisions : "committee"
  Decisions ||--o| Offers : "issues"
  Applications ||--o{ Conditions : "conditions"
  Documents |o--o{ Conditions : "evidence"
  Applications ||--o| Waitlist : "ranked"
  Applications ||--o| Enrollments : "enrolled"
  Applications ||--o{ Comments : "notes and messages"
  Applications ||--o{ Notifications : "outbox"
```

| Table | Purpose | Main columns |
|---|---|---|
| `RoleGrants` | A staff member's roles, each optionally limited | `StaffUserId`, `Role`, `Department`, `Program`, `GrantedAt` |
| `Cycles` | Admission cycles | `Name`, `AcademicYear`, `Semester`, `OpensOn`, `Deadline`, `LanguageTestMinDate`, `ReferencePrefix`, `Status` |
| `Intakes` | Seats and routing per program and cycle | `CycleId`, `Program`, `Department`, `Capacity` (null = no limit), `IsOpen`, `Version` (concurrency token) |
| `Assignments` | Officer and reviewer assignments, past and present | `ApplicationId`, `StaffUserId`, `Kind`, `AssignedAt`, `AssignedById`, `Reason`, `CompletedAt`, `EndedAt`, `EndReason` |
| `Conflicts` | Declared conflicts of interest | `StaffUserId`, `ApplicantId`, `Reason` |
| `DocumentReviews` | Every review of every document version | `DocumentId`, `Decision`, `Reason` (applicant sees), `InternalNote`, `ReviewedById` |
| `Corrections`, `CorrectionItems` | Correction requests and the fields and documents they unlock | `Deadline`, `Instructions`, `InternalNote`, `Status`, `ReturnToStatus`; per item `Kind`, `Key`, `Resolved`, `PreviousValue`, `NewValue` |
| `Evaluations`, `EvaluationScores` | Academic evaluations and their scores per criterion | `ReviewerId`, `Recommendation`, `Comments`, `WeightedScore`; per score `CriterionKey`, `Score`, `MaxScore`, `Weight` |
| `Reviews` | Department recommendations | `ReviewerId`, `Recommendation`, `Comments`, `IsCurrent` |
| `Interviews`, `InterviewParticipants` | Interviews and their panels | `StartsAt`, `DurationMinutes`, `TimeZone`, `Mode`, `Location`, `MeetingUrl`, `Status`, `ApplicantConfirmedAt`, `Attended`, `Version`; per participant `Score`, `Recommendation`, `Comments` |
| `Decisions` | Committee decisions. Superseded ones are kept. | `Outcome`, `InternalJustification`, `ApplicantMessage`, `DecidedById`, `IsCurrent`, `SupersededAt` |
| `Offers` | Offers and the applicant's answer | `DecisionId`, `IsConditional`, `IssuedAt`, `ExpiresAt`, `Status`, `RespondedAt` |
| `Conditions` | Admission and enrollment conditions | `Kind`, `Title`, `Deadline`, `IsMandatory`, `Status`, `EvidenceDocumentId`, `EvidenceNote`, `VerifierId`, `ReviewerComments` (internal), `ApplicantFeedback` |
| `Waitlist` | Waitlist ranking per program and cycle | `CycleId`, `Program`, `Rank`, `Score`, `Status` |
| `Enrollments` | Enrollment. One per application (unique), and the student ID is unique. | `StudentId`, `EnrolledById`, `EnrolledAt` |
| `Comments` | Internal notes, department and committee comments, messages, correction instructions | `Kind`, `AuthorStaffId` or `AuthorApplicantId`, `Body` |
| `Workflows`, `WorkflowVersions` | Workflow configurations; each change is a new, immutable version | `Program` (null = default), `CurrentVersionId`; per version `Number`, `SettingsJson`, `Note` |
| `Notifications` | The outbox: email and in-app | `Audience`, `Event`, `Channel`, `Status`, `Attempts`, `NextAttemptAt`, `LastError`, `ReadAt`, `DedupKey` (unique, so a reminder is sent only once) |
| `NotificationTemplates` | Arabic and English wording per event | `Event`, `SubjectAr`, `SubjectEn`, `BodyAr`, `BodyEn`, `SendEmail`, `SendInApp`, `IsActive` |
| `AuditLogs` | Administrative changes | `At`, `ActorStaffId`, `Action`, `EntityType`, `EntityId`, `DataJson` |
| `IdempotencyRecords` | Stored answers to `Idempotency-Key` requests (kept 2 days) | `Scope`, `Key` (unique together), `RequestHash`, `StatusCode`, `ResponseJson` |
| `Settings` | One-time upgrade markers | `Key`, `Value` |

## New columns on existing tables

All new columns are nullable or have a default, so existing rows stay valid.

| Table | Columns |
|---|---|
| `Applications` | `Status` (default `Draft`), `StatusChangedAt`, `Version` (concurrency token), `CycleId` (default 1), `Department`, `WorkflowVersionId` |
| `Documents` | `Status` (default `Uploaded`), `Version` (default 1), `IsCurrent` (default true), `SupersededAt`, `CorrectionRequestId`, `ReviewReason`, `ReviewedAt`, `ReviewedById` |
| `Events` | `FromStatus`, `ToStatus`, `Reason`, `PublicNote`, `DataJson`, `ActorType` (default `Staff`), `Visibility` (default `Internal`) |
| `Staff` | `Email`, `CivilId`, `MaxWorkload`, `IsAvailable` (default true), `UnavailableUntil`, `LastAssignedAt`, `AssignmentSequence` |

## Index changes

| Index | Before | After | Why |
|---|---|---|---|
| Applications by applicant | `ApplicantId`, unique | `ApplicantId, CycleId`, unique | One application per applicant **per cycle**, so an applicant can apply again in a later cycle |
| Application number | `Number`, unique | `CycleId, Number`, unique | Numbers start again in each cycle, as the reference prefix does |

These are the only two indexes dropped. Each is replaced in the same migration by an index with the same rule within a cycle. Since every existing application is in cycle 1, no existing row can violate the new indexes. About 50 new indexes support the workflow queries; for example, `Applications (Status, StatusChangedAt)` serves the overdue list.

## History is append-only

`Events` rows are written by the workflow service and never updated or deleted by the application. Superseded decisions, document versions and recommendations are kept with `IsCurrent = false`. A test checks that the history only grows and matches the status changes.

## Generating migrations later

Use the design-time factories for each provider:

```bash
cd src/Aasu.GraduateApply
dotnet ef migrations add <Name> --context SqliteAppDbContext    --output-dir Data/Migrations/Sqlite
dotnet ef migrations add <Name> --context SqlServerAppDbContext --output-dir Data/Migrations/SqlServer
dotnet ef migrations has-pending-model-changes --context SqliteAppDbContext
dotnet ef migrations has-pending-model-changes --context SqlServerAppDbContext
```

To produce a SQL script for a DBA to review, for example on SQL Server:

```bash
dotnet ef migrations script 20261213134254_InitialCreate --context SqlServerAppDbContext --idempotent -o upgrade.sql
```

## Rolling back

Restore the backup taken before the upgrade. The migrations have `Down` methods, generated by EF, but running them would drop the workflow tables and the history recorded since the upgrade. They are not a substitute for the backup.
