# AGENTS.md — AASU Graduate Admissions (`Aasu.GraduateApply`)

Instructions for AI coding agents. This file is the single source of truth (`CLAUDE.md` imports it). Paths are relative to this folder, the repository root. Detail lives in `README.md` and `docs/`: read the doc for an area before changing it (§20).

## 1. Overview

Applicant portal and staff portal for graduate (master's) admissions at Abdullah Al Salem University (AASU), academic year 2027/2028. One ASP.NET Core app serves the API and static Arabic (RTL) and English pages.

- **Applicants:** sign-up with a Civil ID scan and an emailed 6-digit code, a 5-step application with uploads, then Track Order (status, corrections, interviews, offer, conditions, messages).
- **Staff:** search, filter, sort and export to Excel. Applications move through a 21-status workflow; each person acts only within their roles.
- **Decided out of scope:** no payment or financial features. Don't add any.

**Not implemented yet (don't present these as existing):**
- Staff screens for dashboards, workflow configuration, cycles and intakes, conflicts, templates, the outbox, the audit log and the staff inbox. These exist only as API endpoints.
- A real OCR service. Only the demo reader exists (§13).
- An SMS channel.
- Microsoft Entra ID sign-in.
- Forwarded-headers middleware for running behind a proxy.
- An automated test for the interview no-show path.

## 2. Stack

- **Runtime:** .NET 10 SDK (`net10.0`), ASP.NET Core minimal APIs, nullable enabled, `InvariantGlobalization=false` (Arabic culture data is needed).
- **Data:** EF Core 10.0.16 on SQLite (the default) or SQL Server, with `Microsoft.EntityFrameworkCore.Design` for migrations.
- **Libraries:**
  - ClosedXML 0.105.1 for the Excel export.
  - `PasswordHasher<T>` from ASP.NET Core Identity. No Identity stores.
  - Cookie authentication and the built-in rate limiter.
- **Tests:** xUnit 2.9.3, Microsoft.AspNetCore.Mvc.Testing 10.0.16, coverlet.
- **Front end:** vanilla JS and CSS. No framework, npm or build step. Fonts come from Google Fonts.
- Add no packages, frameworks or build tools without the user's approval.

## 3. Structure

```
Aasu.GraduateApply.slnx           solution: web app + tests
src/Aasu.GraduateApply/
  Program.cs                       DI, DB provider, cookies, policies, rate limits, security headers, CSRF header check
  Domain/                          pure rules, no DB access
    Catalog.cs                     programs, criteria, documents (mirrors graduate-apply.js §1–3)
    ApplicationRules.cs            submission rules (mirrors validateStep()/LIVE in graduate-apply.js)
    FormData.cs, Text.cs           form fields; Arabic digits, search keys, email normalisation
    Workflow.cs                    ApplicationStatus, StatusFlow transition table, workflow enums
    WorkflowSettings.cs            configurable policy + validation
    Access.cs                      Roles, Permissions, role→permission matrix
  Data/                            AppDbContext (+ Sqlite/SqlServer subclasses, design-time factories),
                                   Entities.cs (pre-workflow), WorkflowEntities.cs, DatabaseMigrator.cs,
                                   Migrations/{Sqlite,SqlServer}/
  Services/                        ApplicationService, DocumentReader, Email, ExcelExport,
                                   Infrastructure (options, AdmissionsClock, FileStore, Uploads), Seeder
  Services/Workflow/               WorkflowService (partials: .Verification .Academic .Interviews .Decisions
                                   .Applicant .Jobs), Core.cs (WorkflowException, StaffActor, AccessService,
                                   WorkflowContext), WorkflowViews (read models, DTOs), DashboardService,
                                   WorkflowConfigService, Notifications (outbox + dispatcher)
  Endpoints/                       ApplicantEndpoints (/api/auth, /api/me, /api/application),
                                   AdminEndpoints (/api/admin: lists, export, documents, staff),
                                   WorkflowEndpoints (/api/applications/{id}/…, dashboards),
                                   AdministrationEndpoints (workflows, cycles, intakes, conflicts, templates, outbox, audit),
                                   WorkflowFilters (errors, If-Match, Idempotency-Key, RequirePermission),
                                   Shared (Schemes, Policies, Http.Error/Fields)
  wwwroot/                         index.html (AR) / en.html; admin.html (AR) / admin-en.html;
                                   js/graduate-apply.js (applicant portal, exports window.GA_SHARED),
                                   js/admin.js (staff portal, loads after graduate-apply.js), js/theme-init.js;
                                   css/graduate-apply.css (.ga-*), css/admin.css (.ad-*); assets/ (logos, favicon)
  App_Data/                        runtime, git-ignored: SQLite DB, uploads/, keys/ (cookie keys)
tests/Aasu.GraduateApply.Tests/    HTTP integration tests (TestApp.cs harness, WorkflowHelpers.cs) + DomainTests
docs/                              see §20
```

## 4. Architecture rules (preserve)

- **Layers.** Endpoints stay thin. Services hold the business logic and the permission and scope checks. Domain holds pure rules; Data holds EF. No business rules in endpoints or JS.
- **`WorkflowService.Move` (WorkflowService.cs) is the only place `Application.Status` changes.** There is no generic status setter.
  - It checks `StatusFlow.Find` against the application's pinned workflow version.
  - It requires a `reason` on Return and Exceptional edges.
  - It writes the history row through `Record`, which bumps `Version`.
  - It calls `Project` to keep the legacy `Stage`, `Decision` and `DecidedAt` columns in step.
- **One rule set for buttons and endpoints.** `StaffCheck` and `ApplicantCheck` decide both what `available-actions` returns and what each endpoint accepts. A new action needs all of these:
  - a `WorkflowActions` constant;
  - a case in the check;
  - the service method;
  - the endpoint;
  - an entry in the `StaffActions` or `ApplicantActions` list.
- **One save per action:** `LoadAsync` → `Ensure(StaffCheck(...))` → change → `SaveAsync`. The status, its history and its queued notifications then commit together or not at all.
- **Permissions, not role names.** Check `Permissions.*`, using `StaffActor.Has(permission, app)` when scope matters. `Domain/Access.cs` is the only role→permission mapping.
- **Applicant responses** are explicit `Applicant*Dto` records in `WorkflowViews.cs`, never entities.
- **Time.** Inject `AdmissionsClock` (`UtcNow`; `Today` is the Asia/Kuwait date) or `TimeProvider`. Never use `DateTime.Now` or `DateTime.UtcNow` in logic: tests drive `TestClock`. The database stores UTC (`UtcConverter`).
- **Workflow policy** (deadlines, interviews, waitlist, criteria and so on) is versioned in the database through `WorkflowConfigService` and `/api/workflows`, not in appsettings. Each application is pinned to a version (`WorkflowVersionId`).

## 5. Coding conventions

- **Namespaces:** file-scoped, matching the folder (`Aasu.GraduateApply.Services.Workflow`).
- **Types:** `sealed` classes and records; primary constructors for DI.
- **Request bodies:** `sealed record XxxRequest(...)` with nullable members, validated in the service.
- **Names come from constants:**
  - `Roles` (PascalCase);
  - `Permissions` (`area.verb`, for example `decisions.make`);
  - `WorkflowActions` (camelCase);
  - `Policies` and `Schemes`.
- **Error codes** are camelCase strings (`documentsNotApproved`). Field codes: `required`, `invalid`, `range`, `past`, `tooMany`, `notAllowed` and similar.
- **Storage limits:**
  - Enums are stored by name (max 40), and strings default to max 256.
  - Trim user text with `Clip` or `Required` (`MaxText` = 2000).
- **Comments:** they say why. Use `/// <summary>` on public types and `/* ---------- section ---------- */` markers.
- **Formatting:** there is no `.editorconfig` or formatter. Match the surrounding style (4 spaces) and don't reformat code you aren't changing. The build has 0 warnings; keep it that way.

## 6. Backend guidelines

- **Endpoints.** Map into the existing groups with `RequireAuthorization(Policies.X)`.
  - Workflow groups use `.WithWorkflowErrors()`.
  - State-changing workflow routes use `.WorkflowCommand()` (Idempotency-Key and If-Match).
  - Add `.RequirePermission(p)` where a flat permission gate applies.
- **Refusals.**
  - Workflow services throw `WorkflowException`: `NotFound()`, `Forbidden()`, `Invalid(code)`, `Fields(dict)`, or `new(code, status, details)`.
  - The pre-workflow endpoints return `Http.Error(code, status)` or `Http.Fields(dict)` instead.
- **Staff visibility.**
  - Lists, exports and dashboards start from `AccessService.Visible(staff)`.
  - A single application needs `AccessService.CanView` and `ConflictedAsync`. A staff member with the same Civil ID or email as the applicant, or a declared conflict, is refused with `conflictOfInterest`.
- **Audit.** Administrative and configuration changes add an `AuditLog` row through the existing `Audit(...)` helpers (in AdminEndpoints, AdministrationEndpoints and WorkflowConfigService).
- **Notifications.** Enqueue through `NotificationService` inside the same save. Never send email inline from an action; `NotificationDispatcher` delivers from the outbox.
- **Document reading** goes only through `IDocumentReader`.

## 7. Frontend guidelines

- **Scripts.**
  - Static files in `wwwroot`, no bundler.
  - CSP is `script-src 'self'`, so no inline `<script>`, inline event handlers or `eval`. New scripts go in files.
  - Each script is an IIFE with `'use strict'`.
  - `graduate-apply.js` has numbered sections 1–15 (CONFIG, PROGRAMS, STRINGS, HELPERS, API … BOOT). It exports `window.GA_SHARED` (`T`, `LANG`, `esc`, formatters, `api()`, the catalog) for `admin.js`.
- **Languages.**
  - Every string needs Arabic and English: `T` (graduate-apply.js), `STR` and `WF_STR` (admin.js).
  - Keep each pair of pages in sync: `index.html`/`en.html` and `admin.html`/`admin-en.html`.
  - Arabic pages are RTL.
- **User text.** Insert it as text (`esc()` or `textContent`), never as HTML. On Arabic pages, wrap it in `<bdi>`.
- **Workflow buttons** come from the server's `availableActions` and `blockedActions`. Never re-implement permission rules in JS.
- **Writes:**
  - send `X-Requested-With: fetch`;
  - send `If-Match` with the version on screen;
  - create one `Idempotency-Key` per user action and reuse it on retry.

  Use the existing helpers: `command()` in admin.js, `wfCall()` in graduate-apply.js.
- **Styling:** class prefixes `.ga-` (applicant) and `.ad-` (staff). The theme is `html[data-theme]`, set early by `theme-init.js`.
- Details: `docs/FRONTEND_INTEGRATION.md`.

## 8. Database and migrations

- The provider comes from `Database:Provider` (`Sqlite` or `SqlServer`). **Every model change needs a migration for both providers.** Always pass `--context`. `dotnet ef` needs the dotnet-ef 10.0.x tool; the repo has no tool manifest.

  ```bash
  cd src/Aasu.GraduateApply
  dotnet ef migrations add <Name> --context SqliteAppDbContext    --output-dir Data/Migrations/Sqlite
  dotnet ef migrations add <Name> --context SqlServerAppDbContext --output-dir Data/Migrations/SqlServer
  dotnet ef migrations has-pending-model-changes --context SqliteAppDbContext
  dotnet ef migrations has-pending-model-changes --context SqlServerAppDbContext
  dotnet ef migrations script <FromMigration> --context SqliteAppDbContext --idempotent -o <path>   # review the SQL
  ```

- **Startup** runs `Seeder.RunAsync`, then `DatabaseMigrator.MigrateAsync`, then `UpgradeAsync`.
  - A database made before migrations existed is first baselined at `InitialCreate`.
  - Data upgrades must be idempotent, guarded by `SystemSetting` keys (`upgrade:…`).
- **Non-destructive only.**
  - Add tables, or columns with defaults.
  - Never drop or rename tables or columns that hold data.
  - Never edit an applied migration, and never reset or delete a database or `App_Data`.
  - EF rebuilds a SQLite table for some changes, and that rebuild is not atomic. Say so in DATABASE_CHANGES.md and tell the user to back up `App_Data`.
- **Append-only** (enforced by `AppDbContext.GuardHistory`): `ApplicationEvent`, `AuditLog`, `DocumentReview`, `WorkflowDefinitionVersion`, `EvaluationScore`.
- **Concurrency:** `Version` columns are concurrency tokens.
- **Unique keys:** `Applications(ApplicantId, CycleId)` and `Applications(CycleId, Number)`.
- Details: `docs/DATABASE_CHANGES.md`.

## 9. Authentication, roles and permissions

- **Cookies** (keep this mechanism): `Applicant` (`aasu-ga-applicant`) and `Staff` (`aasu-ga-staff`).
  - HttpOnly, SameSite=Strict, 8-hour sliding expiry.
  - The API answers 401/403 instead of redirecting.
  - Keys persist in `App_Data/keys`.
- **Policies** (Endpoints/Shared.cs): `ApplicantPending`, `Applicant` (email verified), `Staff` (any role), `StaffAdmin` (SystemAdministrator) and `AnyUser`.
- **Staff sessions** end at once when someone is deactivated, their roles change or their password is reset (`SecurityStamp`, checked in `OnValidatePrincipal`).
- **Roles.**
  - There are 8 roles and 33 permissions.
  - A person can hold several roles, each optionally limited to a department or program (`StaffRoleGrant`).
  - **SystemAdministrator deliberately has no access to applicant files, reviews or decisions.** Don't grant it any.
- **Personal data and blind review.**
  - Civil IDs are shown only with `applicants.civilId.view`.
  - Blind review: a reviewer sees only their own evaluation until they submit it. They see the others' after that, and only when `ReviewersSeeOthersAfterSubmit` is on.
- **Accounts.**
  - The first admin is created from `Staff:BootstrapAdmin` when there is no staff yet.
  - Demo role accounts (`Seed:DemoStaffPassword`) are created only in Development and Testing.
- Details: `docs/ROLES_AND_PERMISSIONS.md`.

## 10. Admission workflow and business rules (implemented)

The stages are submission, officer verification, academic review (blind evaluations), an optional interview, department review, committee decision, offer and conditions, and enrollment.

- **Submit.**
  - The server re-checks every rule (`ApplicationRules`): the cycle is open, the deadline has not passed (Kuwait date), the program is open, and there is no other submitted application to the same program in the cycle.
  - It then sets the number and reference (`Admissions:ReferencePrefix` plus a sequence), locks the form, routes the application to its department and assigns an officer.
- **Officer assignment.**
  - Only officers who are available and under their maximum workload are considered, never one with a conflict.
  - The pick is the fewest open applications, then the least recently assigned, then the lowest id.
  - It is claimed atomically (`AssignmentSequence`).
- **Corrections.**
  - They unlock only the fields and documents requested; anything else is refused with `fieldsLocked` or `documentLocked`.
  - The deadline must be within 90 days.
  - Document versions are kept, never overwritten.
- **Verify** requires every document to be Approved or Waived.
- **Decisions** need `decisions.make` (the committee).
  - The seats in each `ProgramIntake` are never overbooked.
  - The waitlist is ranked, and the promote action takes someone from it.
- **Conditions and enrollment.** Conditions are verified by an officer or the registrar. Enrollment needs no mandatory condition left unresolved.
- **Withdrawal** is allowed from `WithdrawableStatuses` (configurable).
- **Returns and exceptional moves** need a reason. Acting outside one's assignment needs `applications.override`.
- **Notifications** cover 31 events, by email and in-app, rendered from AR/EN templates stored in the database.
- **Scheduled jobs** (`WorkflowService.Jobs.cs`, every `Workflow:JobIntervalSeconds`):
  - reminders and expiries;
  - overdue alerts;
  - email delivery;
  - removing idempotency records older than 2 days.
- Policy assumptions (seats, interview policy and the rest): `docs/WORKFLOW.md` §11.

## 11. Status transitions

- **21 statuses** (`ApplicationStatus`), stored by name.
- **Allowed edges** (`StatusFlow.Effective(settings)`): `DefaultTable`, plus `Extensions`, plus correction edges, plus withdrawal edges. The edges are then filtered by the settings (waitlist, conditional acceptance, interviews).
- **Status groups:**
  - Terminal: Rejected, OfferDeclined, OfferExpired, Withdrawn, Enrolled.
  - Holding a seat: Accepted, ConditionallyAccepted, OfferAccepted, Enrolled.
- **Changing an edge** means updating `docs/WORKFLOW.md` (the table and the Mermaid diagram) and the tests.
- **Retired endpoints.** `POST /api/admin/applications/{id}/stage` and `/decision` return 410 `replacedByWorkflow`. Don't revive them.

## 12. API conventions

- **Format:** JSON, with enums as strings.
- **Error shapes:**
  - `{error}`
  - `{error:"validation", errors:{field:code}}`, where nested fields use dotted names such as `conditions[0].title`
  - `{error, details}`

  None of them carries personal data or internal details.
- **CSRF header.** Every `/api` call other than GET or HEAD must send `X-Requested-With: fetch`; otherwise it gets 400 `missingHeader`.
- **If-Match:** `If-Match: "<version>"`. A stale version gets 409 `staleVersion`.
- **Idempotency-Key** (8–100 printable ASCII characters):
  - It is scoped to the caller, method and path, and stored for 2 days.
  - A repeat replays the stored 2xx answer.
  - A refusal releases the key.
  - The same key with a different body gets 422 `idempotencyKeyReused`.
  - A copy arriving while the first is still running gets 409 `requestInProgress`.
- **What commands return.**
  - Staff commands: `{applicationId, status, version}`, plus `id` for a record they create.
  - Applicant commands: `ApplicantStatusDto`.
- **Other rules.** Rate limits (`auth`, `upload`) apply per IP. An unknown `/api/*` route gets 404 `{error:"notFound"}`.
- Details and the full list of error codes: `docs/API_GUIDE.md`.

## 13. Document management and AI integration

- **Uploads.**
  - PDF, JPG or PNG up to 10 MB, checked by their content (`Uploads.CheckAsync`).
  - `FileStore` saves them to `App_Data/uploads/yyyy-MM/<guid>.<ext>`, never under `wwwroot`.
  - Staff download them only through `/api/admin/documents/{id}`, with permission and scope checks and no caching.
- **Document statuses:** Missing, Uploaded, Processing, PendingReview, Approved, Rejected, Expired, Waived. Versions are kept (`IsCurrent`), and reviews are append-only.
- **OCR.** `IDocumentReader.ReadAsync(kind, …)` reads the kinds `civilId`, `transcript`, `passport`, `langReport` and `greReport`.
  - **Only `DemoDocumentReader` exists.** It returns sample values flagged `Demo: true`, and the staff portal labels them as demo.
  - A real reader is planned: implement `IDocumentReader` and register it in `Program.cs` (marked `TODO`).
- **There is no AI or LLM integration.** Don't add calls to external AI services, or send applicant data or documents to any third party, without the user's explicit approval.

## 14. Security and privacy

- **Nothing staff-only reaches applicants.** Internal notes, department and committee comments, evaluations, internal reasons and staff names must never appear in applicant responses, including nested objects. The applicant timeline names the actor only as `applicant`, `admissions` or `system`. Extend the existing leak tests when you add fields.
- **Never log or return:** passwords, Civil IDs, or document contents. Verification codes appear only in the Log email sender (Development).
- **Keep the protections:** CSP, `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, and outside Development HTTPS, HSTS and Secure cookies.
- **Secrets.** No secrets in `appsettings*.json`; the bootstrap password in `appsettings.Development.json` is for development only. Use environment variables (`Email__Password`) or `dotnet user-secrets`.
- **Email.** Real email goes out only when `Email:Mode=Smtp` and the environment is neither Development nor Testing, unless `Email:AllowInDevelopment` is set. Never send real email or notifications from development or tests.

## 15. Error handling and logging

- **Error mapping.**
  - `WorkflowFilters.Errors` maps `WorkflowException` to its JSON shape, and `DbUpdateConcurrencyException` to 409 `concurrencyConflict`.
  - Outside Development, `UseExceptionHandler` and ProblemDetails handle anything else.
- **Logging.** Use `ILogger<T>` with structured templates (`{Id}`), without personal data, and the existing levels: Information for progress, Warning for degraded states, Error for failed jobs.
- **Notification failures** never roll back a transition. They retry after 1, 5, 15 and 60 minutes, and after 5 attempts the notification is marked `Failed`. A failed job run is logged and runs again at the next interval.

## 16. Testing and verification

```bash
dotnet build Aasu.GraduateApply.slnx                     # from the repo root; expect 0 warnings
dotnet test                                              # 99 tests (~30 s); all must pass
dotnet test --filter "FullyQualifiedName~WorkflowTests"  # one class or test name
```

- **Harness (`TestApp.cs`):**
  - `WebApplicationFactory`, in the `Testing` environment.
  - A temporary SQLite database built by the real migrations.
  - `TestClock`, starting at 2026-12-13 09:00 UTC.
  - `CapturingEmail`; set `Fail = true` to simulate failures.
  - Background jobs off: call `RunJobsAsync` and `DispatchAsync`.
  - No demo data.
- **Helpers:** `WorkflowHelpers.cs` (`TeamAsync`, `NewStaffAsync`, `SubmittedAsync`, `VerifyAsync`, `ApproveAllDocumentsAsync`, `ToCommitteeAsync`, `DbAsync`).
- **Every rule change** needs a success test and a refusal test (status code and error code). Add an applicant-leak assertion where applicant data is involved.
- **Model changes:** run `has-pending-model-changes` for both contexts (§8).
- **UI changes:** run the app (§17) and check AR (RTL) and EN, light and dark, with no CSP or console errors.
- Details: `docs/TESTING_GUIDE.md`.

## 17. Build, run and development

```bash
cd src/Aasu.GraduateApply
dotnet run --launch-profile http                               # Development, http://localhost:5080
dotnet run --launch-profile http -- --urls http://localhost:5090   # when 5080 is taken
dotnet run --launch-profile http -- --urls http://localhost:5091 --Storage:Root=<temp dir>   # throwaway run: leaves App_Data untouched
```

- **Pages:** `/` (AR), `/en.html`, `/admin.html` (AR), `/admin-en.html`. Health check: `/health`.
- **Sign-in and demo data (Development).**
  - The admin's credentials are in `appsettings.Development.json`, and the README section "Run it locally" lists them.
  - `dotnet user-secrets set "Seed:DemoStaffPassword" "<pw>"` adds one demo account per role (`officer1`, `supervisor`, `reviewer1`, `depthead`, `committee`, `registrar` and the others).
  - 36 demo applications are added to an empty database.
  - Codes and notifications are written to the console log.
- **Don't stop processes you didn't start.** The user may already run an instance on port 5080; use another port. Stop what you start.

## 18. Environment configuration

- **Settings** are documented in the README §Settings table. They cover:
  - `Database:Provider`, `ConnectionStrings:Default` and `Storage:Root`;
  - `Admissions:*` (Deadline, LanguageTestMinDate, ReferencePrefix, TimeZone);
  - `Email:*` and `Staff:BootstrapAdmin:*`;
  - `Seed:DemoApplications` (keep 0 outside Development) and `Seed:DemoStaffPassword`;
  - `Workflow:BackgroundJobs` (on one server only) and `Workflow:JobIntervalSeconds` (5–3600);
  - `RateLimits:*` and `Ocr:DemoDelayMs`.
- **Environments:** `Development` (the launch profile), `Testing` (tests) and Production (the default).
- **Values that live in two places; change both together:**
  - The deadline and the oldest language-test date: appsettings and `CONFIG` in `graduate-apply.js`.
  - Programs, criteria and documents: `Domain/Catalog.cs` and `graduate-apply.js` §1–3.
  - The submission rules: `Domain/ApplicationRules.cs` and `validateStep()`/`LIVE` in `graduate-apply.js`.
- **Cycle settings.** After the first start, the cycle's dates and seats come from the database (`/api/admin/cycles`, `/api/admin/intakes`), not from appsettings.

## 19. Git and version control

- The folder is not a git repository at present. `.gitignore` excludes `bin/`, `obj/`, `App_Data/`, `*.user`, `.vs/` and `TestResults/`.
- Run `git init`, commit or push only when the user asks.
- Never commit `App_Data/` (the database, applicants' uploaded documents and the cookie keys) or any secret.

## 20. Documentation maintenance

| Doc | Update it when you change |
|---|---|
| `README.md` | Setup, settings, layout, commands, go-live steps |
| `docs/WORKFLOW.md` | Statuses, transitions and the diagram, stage rules, assignment, notifications, jobs, configuration, assumptions |
| `docs/ROLES_AND_PERMISSIONS.md` | Roles, the permission matrix, who may take each action |
| `docs/API_GUIDE.md` | Endpoints, bodies, limits, error codes |
| `docs/DATABASE_CHANGES.md` | Migrations, tables, columns, indexes, upgrade steps |
| `docs/FRONTEND_INTEGRATION.md` | Portal behaviour, client rules, the code map |
| `docs/TESTING_GUIDE.md` | The test count, classes, harness, manual walkthrough |
| `docs/IMPLEMENTATION_REPORT.md` | A record of the workflow build; update only its limitations and next steps |
| `AGENTS.md` | Commands, conventions or rules in this file |

When you make a significant change to the architecture, business rules, API or schema, update the matching docs in the same task, and check every claim you write against the code.

## 21. Common mistakes and restrictions

- Assigning `Status` outside `Move`, or adding a "set status" endpoint.
- Checking role names instead of permissions, or giving SystemAdministrator review or decision powers.
- Returning entities or staff-only fields to applicants.
- Querying applications for staff without `Visible`, `CanView` and the conflict check.
- Adding a migration for one provider only.
- Writing a destructive migration, editing an applied migration, or deleting or resetting `App_Data`.
- Modifying or deleting append-only rows.
- Sending email synchronously, or real email from development or tests.
- Using `DateTime.Now` or the server's local date. Deadlines use `AdmissionsClock.Today` (Kuwait).
- Changing a value that lives in two places (§18) in only one of them.
- Inline JS or event handlers (the CSP blocks them), unescaped user text, or a string in one language only.
- Adding payment features, packages, frameworks or a build step without approval.

## 22. Continuity after context compaction or a new session

- **Re-establish the facts.** Re-read this file and the doc for the area you are working on. Check every path, name, line number and count from a summary against the code before using it.
- **Re-read before editing.** Read a file again before you change it.
- **Re-check the baseline.** Run `dotnet build Aasu.GraduateApply.slnx` and `dotnet test` before continuing work on code.
- **Carry state over.** State what is done and what remains, any processes you started (PID and port) and any backups you made, so the next context can pick them up.
- **Report at the end of every task:**
  1. Modified files, with line numbers (`path:line` or ranges).
  2. What changed and why.
  3. Verification: the commands you ran and their results (build warnings, tests passed out of the total, pending model changes, browser checks).
  4. The docs you updated.
  5. Anything skipped, unverified or left running.
