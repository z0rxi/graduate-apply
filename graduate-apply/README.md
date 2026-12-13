# AASU Graduate Programs Application Portal 2027/2028

The applicant portal and the staff review portal for graduate admissions at Abdullah Al Salem University, with an ASP.NET Core back end.

- **Applicant portal**: sign up with a Civil ID scan and an emailed code, a 5-step application with document uploads, and Track Order.
- **Staff portal**: search, filter and sort applications, export them to Excel, and take each application through the admissions workflow: verification, academic review, optional interview, department review, committee decision, offer and enrollment. Each person sees and does only what their roles allow.
- **Admissions workflow**: 21 statuses with a fixed transition table, automatic officer assignment, document review and targeted corrections, blind academic evaluation, interviews, conditional acceptance, a waitlist that never overbooks, an append-only history, and email and in-app notifications. The applicant follows it on Track Order and answers corrections, interviews, offers and conditions there.

Both portals come in Arabic (right to left) and English.

## Documentation

| Document | Read it for |
|---|---|
| [docs/WORKFLOW.md](docs/WORKFLOW.md) | Statuses, transitions, each stage, assignment, notifications, configuration, assumptions |
| [docs/ROLES_AND_PERMISSIONS.md](docs/ROLES_AND_PERMISSIONS.md) | Roles, the permission matrix, who may take each action, conflicts of interest |
| [docs/API_GUIDE.md](docs/API_GUIDE.md) | Endpoints, request bodies, `If-Match`, `Idempotency-Key`, error codes |
| [docs/DATABASE_CHANGES.md](docs/DATABASE_CHANGES.md) | Migrations, how an existing database is upgraded, new tables and columns |
| [docs/FRONTEND_INTEGRATION.md](docs/FRONTEND_INTEGRATION.md) | How the portals use the API, and rules for other clients |
| [docs/TESTING_GUIDE.md](docs/TESTING_GUIDE.md) | Running the tests, what they cover, trying the workflow by hand |
| [docs/IMPLEMENTATION_REPORT.md](docs/IMPLEMENTATION_REPORT.md) | What was built, design decisions, limitations |

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
cd graduate-apply/src/Aasu.GraduateApply
dotnet run --launch-profile http
```

| Page | Address |
|---|---|
| Applicant portal (Arabic) | http://localhost:5080/ |
| Applicant portal (English) | http://localhost:5080/en.html |
| Staff portal (Arabic) | http://localhost:5080/admin.html |
| Staff portal (English) | http://localhost:5080/admin-en.html |

In Development:

- The staff sign-in is `admin` / `Aasu-Admin-2027`, set in `appsettings.Development.json`. This account is a system administrator and admission supervisor.
- To try every workflow role, set a password for the demo staff accounts:

  ```bash
  dotnet user-secrets init                                     # once
  dotnet user-secrets set "Seed:DemoStaffPassword" "<a password>"
  ```

  The next start creates `officer1`, `officer2`, `supervisor`, `reviewer1`, `reviewer2`, `depthead`, `interviewer`, `committee` and `registrar`, each with its workflow role. [docs/TESTING_GUIDE.md](docs/TESTING_GUIDE.md#trying-the-workflow-by-hand) walks one application through.
- 36 demo applications are created the first time the server starts.
- Emails are not sent. Verification codes and workflow notifications are written to the server's console log instead.
- The database, uploaded files and sign-in keys are kept in `src/Aasu.GraduateApply/App_Data/`. Delete that folder to start again with fresh demo data.
- **Upgrading from an earlier copy.** A database from before the workflow is upgraded in place on the first start: tables and columns are added and nothing is removed. Back up `App_Data` first; see [docs/DATABASE_CHANGES.md](docs/DATABASE_CHANGES.md).

Fonts load from Google Fonts, so the browser needs an internet connection.

## Run the tests

```bash
cd graduate-apply
dotnet test
```

The tests start the whole application in memory, each class with its own temporary database, a controllable clock and captured emails (nothing is sent). The 99 test cases cover:

- sign-up, the emailed code, sign-in and lockout
- drafts, uploads, submission rules and the deadline
- staff search, filters, sorting, document downloads, the Excel export and staff accounts
- every stage of the workflow, refused transitions, and what applicants can and cannot see
- assignment fairness, conflicts of interest, concurrency and repeated requests
- reminders, expiries, overdue alerts and failed emails
- workflow configuration versions, dashboards by role, and upgrading a database from before the workflow

See [docs/TESTING_GUIDE.md](docs/TESTING_GUIDE.md).

## Project layout

| Path | Purpose |
|---|---|
| `Aasu.GraduateApply.slnx` | Solution: the web app and its tests |
| `src/Aasu.GraduateApply/Program.cs` | Settings, database, sign-in cookies, security headers, rate limits |
| `src/Aasu.GraduateApply/Endpoints/` | The API: `ApplicantEndpoints.cs` (`/api/auth`, `/api/me`, `/api/application`), `AdminEndpoints.cs` (`/api/admin`), `WorkflowEndpoints.cs` (workflow actions and dashboards), `AdministrationEndpoints.cs` (workflow configuration, cycles, conflicts, templates, audit), `WorkflowFilters.cs` (`If-Match`, `Idempotency-Key`, errors) |
| `src/Aasu.GraduateApply/Domain/` | Programs, options and documents (`Catalog.cs`), the submission rules (`ApplicationRules.cs`), the form fields (`FormData.cs`), the workflow statuses and transitions (`Workflow.cs`), its settings (`WorkflowSettings.cs`), roles and permissions (`Access.cs`) |
| `src/Aasu.GraduateApply/Data/` | Database tables (Entity Framework Core), migrations for SQLite and SQL Server (`Migrations/`), the startup upgrade (`DatabaseMigrator.cs`) |
| `src/Aasu.GraduateApply/Services/` | Email, verification codes, file storage, document reading, Excel export, demo data |
| `src/Aasu.GraduateApply/Services/Workflow/` | The workflow: actions by stage, access rules, read models, dashboards, configuration, notifications and scheduled jobs |
| `docs/` | Workflow, roles, API, database, front-end and testing documentation |
| `src/Aasu.GraduateApply/wwwroot/` | The pages. `js/graduate-apply.js` is the applicant portal. `js/admin.js` and `css/admin.css` are the staff portal. |
| `tests/Aasu.GraduateApply.Tests/` | Integration and unit tests (xUnit) |

## How it works

**Applicants.**
1. Sign-up creates an account and emails a 6-digit code. The code is valid for 15 minutes, allows 5 attempts, and can be re-sent once a minute.
2. The application opens only after the email address is verified.
3. Drafts save automatically.
4. When the applicant submits, the server checks every rule again (the browser checks are only a convenience). It then gives the application a number and a reference such as `AASU-PG-2027-0001`, locks it, routes it to its department and assigns an admission officer.
5. From then on the application moves through the workflow ([docs/WORKFLOW.md](docs/WORKFLOW.md)). Track Order shows its status and anything the applicant needs to do.

**Staff.**
- Staff sign in with their own accounts. Each person holds one or more roles, optionally limited to a department or program:
  - Admission officer
  - Admission supervisor
  - Academic reviewer
  - Department head
  - Interviewer
  - Admissions committee
  - Registrar
  - System administrator

  What each role may do is in [docs/ROLES_AND_PERMISSIONS.md](docs/ROLES_AND_PERMISSIONS.md). System administrators manage the system but do not make admission decisions unless they are also given an admissions role.
- Staff never see or handle the application of someone with the same Civil ID or email, or someone they have a declared conflict with.
- The first administrator is created from `Staff:BootstrapAdmin` when the database has no staff yet. Without a configured password, a random one is generated and written to the log once.
- Deactivating someone, changing their roles or resetting their password ends their open sessions straight away.

**Uploads.**
- PDF, JPG or PNG files up to 10 MB are accepted, checked by their content rather than their name.
- Files are stored under `App_Data/uploads`, outside `wwwroot`, and are served only to signed-in staff, with no caching.

**Security.**
- Sign-in uses HttpOnly, SameSite=Strict cookies, with separate cookies for applicants and staff.
- Every API call that changes data must send `X-Requested-With: fetch`. This protects against cross-site request forgery.
- Sign-in and uploads are rate limited per IP address.
- Accounts lock for 15 minutes after 5 wrong passwords.
- Passwords are stored as ASP.NET Core Identity hashes.
- Pages are served with a strict Content-Security-Policy (`script-src 'self'`), `X-Frame-Options: DENY` and `nosniff`.

## Settings

Settings are in `appsettings.json`. Override them per environment with environment variables, using a double underscore for nesting (for example `Email__Password`), or with `dotnet user-secrets` on a developer machine (run `dotnet user-secrets init` in `src/Aasu.GraduateApply` once first). Never put passwords in the JSON files.

| Setting | Default | Meaning |
|---|---|---|
| `Database:Provider` | `Sqlite` | `Sqlite` or `SqlServer` |
| `ConnectionStrings:Default` | `Data Source=graduate-apply.db` | For SQLite, the file is created inside `Storage:Root` |
| `Storage:Root` | `App_Data` | Database (SQLite), uploaded files and sign-in keys |
| `Admissions:Deadline` | `2027-03-07` | Last day to submit, in Kuwait time |
| `Admissions:LanguageTestMinDate` | `2025-03-07` | Oldest accepted English test date |
| `Admissions:ReferencePrefix` | `AASU-PG-2027-` | Start of every application reference |
| `Email:Mode` | `Log` | `Log` writes emails to the log. `Smtp` sends them. |
| `Email:Host`, `Port`, `EnableSsl`, `UserName`, `Password`, `From`, `FromName` | | SMTP server, used when `Email:Mode` is `Smtp` |
| `Staff:BootstrapAdmin:UserName`, `DisplayName`, `Password` | `admin` | First administrator account |
| `Seed:DemoApplications` | `0` | Number of demo applications to create in an empty database. Keep this at 0 outside Development. |
| `Seed:DemoStaffPassword` | | Development only: creates one demo account per workflow role with this password |
| `Workflow:BackgroundJobs` | `true` (`false` in tests) | Runs reminders, expiries, overdue alerts and email delivery in the background |
| `Workflow:JobIntervalSeconds` | `60` | How often the background jobs run (5–3600) |
| `RateLimits:AuthPerMinute`, `UploadsPerMinute` | `20`, `40` | Per IP address |
| `Ocr:DemoDelayMs` | `1200` | Delay of the demo document reader |

The deadline and the oldest test date also appear in `CONFIG` at the top of `wwwroot/js/graduate-apply.js`, for the messages applicants see. Change both places together.

The `Admissions` deadline, test date and reference prefix are copied into admission cycle 1 the first time the workflow version starts. After that, cycles are edited through `/api/admin/cycles`. Workflow policy (deadlines, interviews, waitlist, evaluation criteria and so on) is set through `/api/workflows`, not in `appsettings.json`; see [docs/WORKFLOW.md](docs/WORKFLOW.md#10-configuration-and-versions).

## Before going live

1. **Database.** Use SQL Server (`Database:Provider` = `SqlServer`, with a connection string in an environment variable). The schema is managed with Entity Framework migrations, applied automatically at startup. A DBA can review them first as a SQL script ([docs/DATABASE_CHANGES.md](docs/DATABASE_CHANGES.md#generating-migrations-later)).
2. **Email.** Set `Email:Mode` to `Smtp` and configure the SMTP account. Check that codes arrive and do not land in spam.
3. **Document reading.**
   - `DemoDocumentReader` returns sample values for the Civil ID, transcript, passport and language report.
   - Replace it with the real OCR service by implementing `IDocumentReader` and registering it in `Program.cs` (marked `TODO`).
   - Until then, the staff portal marks documents read by the demo reader as demo values.
4. **First administrator and roles.** Set `Staff__BootstrapAdmin__Password` for the first start, sign in, and create named accounts for the admissions team with their roles: officers, supervisors, department heads, reviewers, interviewers, the committee and the registrar. Then remove the variable. Check the cycle dates and each program's capacity and department.
   - **Background jobs.** With more than one server, set `Workflow__BackgroundJobs=false` on all but one.
5. **Hosting.**
   - Serve over HTTPS only. Outside Development the app redirects to HTTPS, sends HSTS and marks cookies Secure.
   - Behind a reverse proxy or load balancer, add the forwarded-headers middleware so the app sees the real scheme and client IP. Rate limits depend on the client IP.
   - With more than one server, share `Storage:Root`, or at least the sign-in keys and uploads.
6. **Backups.** Back up the database and `uploads` together.
7. **Search engines.** Remove `<meta name="robots" content="noindex, nofollow">` from `index.html` and `en.html` when the portal opens. Keep it on the staff pages.
8. **Optional.** Sign staff in with the university's Microsoft Entra ID instead of local passwords.
