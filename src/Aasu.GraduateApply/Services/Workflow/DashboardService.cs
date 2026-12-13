using System.Linq.Expressions;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Endpoints;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>
/// Lists, search, statistics, workloads and overdue work. Everything starts from
/// <see cref="AccessService.Visible"/>, so each person only counts and finds what they may open.
/// </summary>
public sealed class DashboardService(AppDbContext db, AccessService access, WorkflowConfigService configs, AdmissionsClock clock)
{
    private static readonly int[] PageSizes = [10, 25, 50, 100];

    /// <summary>Statuses where someone on staff has the next move (used for "overdue").</summary>
    private static readonly S[] StaffOwned =
        [S.Submitted, S.UnderVerification, S.Resubmitted, S.Verified, S.AcademicReview, S.InterviewCompleted, S.DepartmentReview, S.CommitteeReview];

    /* ---------- lists ---------- */

    /// <summary>The applications this person may see, filtered by the query.</summary>
    public IQueryable<Application> Query(StaffActor s, AdminQuery f) => FilterDates(Filter(access.Visible(s), f, s), f, clock);

    /// <summary>A page of applications. scope: null (all visible), "assigned" (mine) or "unassigned" (no officer yet).</summary>
    public async Task<object> ListAsync(StaffActor s, AdminQuery f, string? scope, CancellationToken ct)
    {
        var q = Query(s, f);
        if (scope == "assigned") q = Mine(q, s.Id);
        else if (scope == "unassigned")
        {
            if (!s.Has(P.Assign)) throw WorkflowException.Forbidden();
            q = Unassigned(q);
        }
        var total = await q.CountAsync(ct);
        var size = PageSizes.Contains(f.PageSize) ? f.PageSize : PageSizes[0];
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)size));
        var page = Math.Clamp(f.Page, 1, pages);
        var items = await Sort(q, f.Sort, s).Skip((page - 1) * size).Take(size).Select(ToItem(s.Has(P.ViewCivilId))).ToListAsync(ct);
        return new { total, page, pageSize = size, items };
    }

    internal static IQueryable<Application> Mine(IQueryable<Application> q, int me) =>
        q.Where(a => a.Assignments.Any(x => x.StaffUserId == me && x.EndedAt == null && (x.Kind == AssignmentKind.Officer || x.CompletedAt == null))
            || a.Interviews.Any(i => (i.Status == InterviewStatus.Scheduled || i.Status == InterviewStatus.Confirmed || i.Status == InterviewStatus.Rescheduled)
                && i.Participants.Any(p => p.StaffUserId == me && p.SubmittedAt == null)));

    internal static IQueryable<Application> Unassigned(IQueryable<Application> q)
    {
        var stages = StatusFlow.OfficerStages.ToList();
        return q.Where(a => stages.Contains(a.Status) && !a.Assignments.Any(x => x.Kind == AssignmentKind.Officer && x.EndedAt == null));
    }

    /// <summary>A row of the applications table. The Civil ID is only filled in for those allowed to see it.</summary>
    public static Expression<Func<Application, AdminListItem>> ToItem(bool civilId) => x => new AdminListItem(
        x.Id, x.Number, x.Reference, x.SubmittedAt, x.Stage, x.Decision, x.MeetsMinimum,
        x.FullName, civilId ? x.Applicant.CivilId : null, x.Applicant.Email, x.Mobile, x.Nationality, x.Gender,
        x.Program, x.StudyMode, x.Gpa, x.LangTest, x.LangScore, x.GradYear,
        x.Status, x.Department, x.CycleId, x.StatusChangedAt, x.Version,
        x.Assignments.Where(a => a.Kind == AssignmentKind.Officer && a.EndedAt == null).Select(a => a.StaffUser.DisplayName).FirstOrDefault());

    /// <summary>
    /// The table's filters. Status takes a workflow status (CommitteeReview), a group (verification) or one of the
    /// values the portal used before the workflow (new, review, test, evaluation, pending, accepted, rejected).
    /// The search box matches the reference, name, email, mobile, university and major; a full Civil ID matches
    /// only for those allowed to see Civil IDs.
    /// </summary>
    public static IQueryable<Application> Filter(IQueryable<Application> q, AdminQuery f, StaffActor? s)
    {
        var raw = (f.Q ?? "").Trim();
        if (Text.SearchKey(raw) is { Length: > 0 } key)
        {
            var digits = Text.Digits(raw).Replace(" ", "");
            q = s is not null && s.Has(P.ViewCivilId) && digits.Length == 12 && digits.All(char.IsAsciiDigit)
                ? q.Where(x => x.SearchText.Contains(key) || x.Applicant.CivilId == digits)
                : q.Where(x => x.SearchText.Contains(key));
        }
        if (Catalog.Program(f.Program) is { } p) q = q.Where(x => x.Program == p.Id);
        q = f.Status switch
        {
            "new" => q.Where(x => x.Decision == null && x.Stage == 0),
            "review" => q.Where(x => x.Decision == null && x.Stage == 1),
            "test" => q.Where(x => x.Decision == null && x.Stage == 2),
            "evaluation" => q.Where(x => x.Decision == null && x.Stage == 3),
            "pending" => q.Where(x => x.Decision == null),
            Domain.Decision.Accepted or Domain.Decision.Rejected => q.Where(x => x.Decision == f.Status),
            _ when StatusFlow.TryParse(f.Status, out var st) => q.Where(x => x.Status == st),
            _ when f.Status is not null && StatusFlow.Groups.Contains(f.Status) => InGroup(q, f.Status),
            _ => q,
        };
        q = f.Screening switch
        {
            "meets" => q.Where(x => x.MeetsMinimum),
            "below" => q.Where(x => !x.MeetsMinimum),
            _ => q,
        };
        if (f.StudyMode is { } mode && Catalog.Options["studyMode"].ContainsKey(mode)) q = q.Where(x => x.StudyMode == mode);
        if (f.Gender is { } gender && Catalog.Options["gender"].ContainsKey(gender)) q = q.Where(x => x.Gender == gender);
        if (!string.IsNullOrWhiteSpace(f.Nationality)) q = q.Where(x => x.Nationality == f.Nationality);
        if (f.GpaMin is { } min) q = q.Where(x => x.Gpa >= min);
        if (f.GpaMax is { } max) q = q.Where(x => x.Gpa <= max);
        if (f.Cycle is { } cycle) q = q.Where(x => x.CycleId == cycle);
        if (!string.IsNullOrWhiteSpace(f.AcademicYear)) q = q.Where(x => x.Cycle!.AcademicYear == f.AcademicYear);
        if (!string.IsNullOrWhiteSpace(f.Semester)) q = q.Where(x => x.Cycle!.Semester == f.Semester);
        if ((f.Department ?? f.College) is { Length: > 0 } dept) q = q.Where(x => x.Department == dept);
        if (f.Assignee is { Length: > 0 } assignee)
        {
            if (assignee == "none") q = q.Where(a => !a.Assignments.Any(x => x.Kind == AssignmentKind.Officer && x.EndedAt == null));
            else if (assignee == "me" && s is not null) q = Mine(q, s.Id);
            else if (int.TryParse(assignee, out var staffId)) q = q.Where(a => a.Assignments.Any(x => x.StaffUserId == staffId && x.EndedAt == null));
        }
        return q;
    }

    public static IQueryable<Application> FilterDates(IQueryable<Application> q, AdminQuery f, AdmissionsClock clock)
    {
        if (Text.Day(f.From) is { } from) { var t = clock.StartOfDayUtc(from); q = q.Where(x => x.SubmittedAt >= t); }
        if (Text.Day(f.To) is { } to) { var t = clock.StartOfDayUtc(to.AddDays(1)); q = q.Where(x => x.SubmittedAt < t); }
        return q;
    }

    private static IQueryable<Application> InGroup(IQueryable<Application> q, string group)
    {
        var statuses = Enum.GetValues<S>().Where(x => StatusFlow.Group(x) == group).ToList();
        return q.Where(x => statuses.Contains(x.Status));
    }

    /// <summary>
    /// "gpa:desc,lang:desc,number:asc" — the sort cards in order of priority. Empty values sort last.
    /// The application number always breaks ties (newest first unless "number:asc" is given).
    /// </summary>
    public static IOrderedQueryable<Application> Sort(IQueryable<Application> q, string? sort, StaffActor? s)
    {
        IOrderedQueryable<Application>? o = null;
        IOrderedQueryable<Application> By<T>(Expression<Func<Application, T>> key, bool desc) => o = o is null
            ? (desc ? q.OrderByDescending(key) : q.OrderBy(key))
            : (desc ? o.ThenByDescending(key) : o.ThenBy(key));

        var numberDesc = true;
        var seen = new HashSet<string>();
        foreach (var part in (sort ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(10))
        {
            var bits = part.Split(':');
            var desc = bits.Length > 1 && bits[1] == "desc";
            if (!seen.Add(bits[0])) continue;
            switch (bits[0])
            {
                case "number": numberDesc = desc; break;
                case "submitted": By(x => x.SubmittedAt, desc); break;
                case "gpa": By(x => x.Gpa == null, false); By(x => x.Gpa, desc); break;
                case "lang": By(x => x.LangScorePct == null, false); By(x => x.LangScorePct, desc); break;
                case "gradYear": By(x => x.GradYear == null, false); By(x => x.GradYear, desc); break;
                case "name": By(x => x.FullName, desc); break;
                case "civilId" when s is null || s.Has(P.ViewCivilId): By(x => x.Applicant.CivilId, desc); break;
                case "email": By(x => x.Applicant.NormalizedEmail, desc); break;
                case "status": By(x => x.Status, desc); break;
                case "statusChanged": By(x => x.StatusChangedAt, desc); break;
            }
        }
        return By(x => x.Number, numberDesc);
    }

    /* ---------- statistics ---------- */

    public async Task<object> StatisticsAsync(StaffActor s, AdminQuery f, CancellationToken ct)
    {
        if (!s.Has(P.DashboardView)) throw WorkflowException.Forbidden();
        var q = Query(s, f);
        var byStatus = await q.GroupBy(x => x.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var unassigned = await Unassigned(q).CountAsync(ct);
        var decided = await (from a in q
                             join d in db.Decisions on a.Id equals d.ApplicationId
                             where d.IsCurrent
                             select new { a.SubmittedAt, d.DecidedAt }).ToListAsync(ct);
        var days = decided.Where(x => x.SubmittedAt is not null && x.DecidedAt >= x.SubmittedAt)
            .Select(x => (x.DecidedAt - x.SubmittedAt!.Value).TotalDays).ToList();
        var open = StatusFlow.PostDecision.Append(S.Draft).ToList();
        var departments = await q.Where(x => !open.Contains(x.Status)).GroupBy(x => x.Department)
            .Select(g => new { department = g.Key, open = g.Count() }).ToListAsync(ct);
        var overdue = await OverdueItemsAsync(s, f, ct);

        return new
        {
            total = byStatus.Sum(x => x.Count),
            groups = StatusFlow.Groups.Where(g => g != "draft").ToDictionary(g => g, g => byStatus.Where(x => StatusFlow.Group(x.Status) == g).Sum(x => x.Count)),
            statuses = Enum.GetValues<S>().Where(x => x != S.Draft).ToDictionary(x => x.ToString(), x => byStatus.FirstOrDefault(b => b.Status == x)?.Count ?? 0),
            seats = await SeatsAsync(s, f, ct),
            unassigned,
            overdue = overdue.Count,
            averageProcessingDays = days.Count == 0 ? (double?)null : Math.Round(days.Average(), 1),
            decided = days.Count,
            departments,
            workloads = s.Has(P.WorkloadView) ? await WorkloadRowsAsync(s, ct) : null,
        };
    }

    /// <summary>Seats per program in the cycle: capacity, taken (accepted, offer accepted, enrolled), waitlisted and free.</summary>
    private async Task<List<object>> SeatsAsync(StaffActor s, AdminQuery f, CancellationToken ct)
    {
        var cycleId = f.Cycle ?? await db.Cycles.Where(c => c.Status == CycleStatus.Open).OrderByDescending(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct)
            ?? AdmissionCycle.DefaultId;
        var holding = StatusFlow.SeatHolding.ToList();
        var intakes = await db.Intakes.AsNoTracking().Where(i => i.CycleId == cycleId).OrderBy(i => i.Program).ToListAsync(ct);
        var taken = await db.Applications.Where(a => a.CycleId == cycleId && holding.Contains(a.Status))
            .GroupBy(a => a.Program).Select(g => new { Program = g.Key, Count = g.Count() }).ToListAsync(ct);
        var waiting = await db.Waitlist.Where(w => w.CycleId == cycleId && w.Status == WaitlistStatus.Active)
            .GroupBy(w => w.Program).Select(g => new { Program = g.Key, Count = g.Count() }).ToListAsync(ct);
        return intakes.Where(i => SeesProgram(s, i.Department, i.Program)).Select(i =>
        {
            var t = taken.FirstOrDefault(x => x.Program == i.Program)?.Count ?? 0;
            return (object)new
            {
                cycleId, program = i.Program, i.Department, capacity = i.Capacity, taken = t,
                available = i.Capacity is { } c ? Math.Max(0, c - t) : (int?)null,
                waitlisted = waiting.FirstOrDefault(x => x.Program == i.Program)?.Count ?? 0, i.IsOpen,
            };
        }).ToList();
    }

    private static bool SeesProgram(StaffActor s, string department, string program) =>
        new[] { P.ViewAll, P.ViewDepartment, P.ViewDecided, P.DashboardView }
            .Any(p => s.GrantsFor(p).Any(g => StaffActor.Covers(g, department, program)));

    /* ---------- workloads ---------- */

    public async Task<object> WorkloadsAsync(StaffActor s, CancellationToken ct)
    {
        if (!s.Has(P.WorkloadView)) throw WorkflowException.Forbidden();
        return new { items = await WorkloadRowsAsync(s, ct) };
    }

    /// <summary>For each active staff member in the caller's scope: open officer work, pending reviews and interviews, and capacity.</summary>
    private async Task<List<object>> WorkloadRowsAsync(StaffActor s, CancellationToken ct)
    {
        var stages = StatusFlow.OfficerStages.ToList();
        var now = clock.UtcNow;
        var staff = await db.Staff.AsNoTracking().Include(x => x.Grants).Where(x => x.IsActive).OrderBy(x => x.DisplayName).ToListAsync(ct);
        var officer = await db.Assignments.Where(a => a.Kind == AssignmentKind.Officer && a.EndedAt == null && stages.Contains(a.Application.Status))
            .GroupBy(a => a.StaffUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var reviews = await db.Assignments.Where(a => a.Kind == AssignmentKind.AcademicReviewer && a.EndedAt == null && a.CompletedAt == null)
            .GroupBy(a => a.StaffUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var interviews = await db.InterviewParticipants
            .Where(p => p.SubmittedAt == null && (p.Interview.Status == InterviewStatus.Scheduled || p.Interview.Status == InterviewStatus.Confirmed || p.Interview.Status == InterviewStatus.Rescheduled))
            .GroupBy(p => p.StaffUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        var defaults = (await configs.CurrentForProgramAsync(null, ct)).Settings;
        var scope = s.GrantsFor(P.WorkloadView).ToList();
        return staff
            .Where(x => x.Grants.Any(g => g.Role != Roles.SystemAdministrator && Roles.All.Contains(g.Role)
                && scope.Any(sg => sg.Department is null && sg.Program is null || (sg.Department is not null && sg.Department == g.Department))))
            .Select(x => (object)new
            {
                staffUserId = x.Id, name = x.DisplayName, roles = x.Grants.Select(g => g.Role).Distinct(),
                available = x.IsAvailable && (x.UnavailableUntil == null || x.UnavailableUntil <= now), x.UnavailableUntil,
                maxWorkload = x.MaxWorkload ?? defaults.DefaultMaxWorkload,
                openApplications = officer.GetValueOrDefault(x.Id),
                pendingEvaluations = reviews.GetValueOrDefault(x.Id),
                pendingInterviews = interviews.GetValueOrDefault(x.Id),
                x.LastAssignedAt,
            }).ToList();
    }

    /* ---------- overdue ---------- */

    public async Task<object> OverdueAsync(StaffActor s, AdminQuery f, CancellationToken ct)
    {
        if (!s.Has(P.DashboardView) && !s.Has(P.WorkloadView)) throw WorkflowException.Forbidden();
        var items = await OverdueItemsAsync(s, f, ct);
        return new { total = items.Count, items };
    }

    public sealed record OverdueItem(int ApplicationId, string? Reference, string Name, S Status, string Reason, DateTime Since, DateTime Due,
        double DaysOverdue, int? StaffUserId, string? StaffName);

    /// <summary>
    /// Work past its time: a stage held by staff longer than the workflow's review deadline, an academic review not
    /// submitted in time, corrections past their deadline, unresolved conditions past theirs, and offers past expiry
    /// that the background job has not closed yet.
    /// </summary>
    public async Task<List<OverdueItem>> OverdueItemsAsync(StaffActor s, AdminQuery f, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var owned = StaffOwned.ToList();
        var q = Query(s, f);
        var apps = await q.Where(a => owned.Contains(a.Status) || a.Status == S.ActionRequired || a.Status == S.ConditionallyAccepted
                || a.Status == S.Accepted || a.Status == S.OfferAccepted)
            .Select(a => new
            {
                a.Id, a.Reference, a.FullName, a.Status, a.StatusChangedAt, a.SubmittedAt, a.WorkflowVersionId, a.Program,
                Officer = a.Assignments.Where(x => x.Kind == AssignmentKind.Officer && x.EndedAt == null).Select(x => new { x.StaffUserId, x.StaffUser.DisplayName }).FirstOrDefault(),
                Reviews = a.Assignments.Where(x => x.Kind == AssignmentKind.AcademicReviewer && x.EndedAt == null && x.CompletedAt == null)
                    .Select(x => new { x.StaffUserId, x.StaffUser.DisplayName, x.AssignedAt }).ToList(),
                Correction = db.Corrections.Where(c => c.ApplicationId == a.Id && c.Status == CorrectionStatus.Open).Select(c => (DateTime?)c.Deadline).FirstOrDefault(),
                Conditions = a.Conditions.Where(c => c.Deadline != null && c.Deadline < now && c.Status != ConditionStatus.Satisfied
                    && c.Status != ConditionStatus.Waived && c.Status != ConditionStatus.Expired).Select(c => new { c.Id, c.Deadline, c.CreatedAt }).ToList(),
                Offer = a.Offers.Where(o => o.Status == OfferStatus.Pending && o.ExpiresAt < now).Select(o => (DateTime?)o.ExpiresAt).FirstOrDefault(),
            })
            .AsSplitQuery()
            .ToListAsync(ct);

        var list = new List<OverdueItem>();
        foreach (var a in apps)
        {
            var settings = a.WorkflowVersionId is { } v ? await configs.VersionAsync(v, ct) : (await configs.CurrentForProgramAsync(a.Program, ct)).Settings;
            var limit = TimeSpan.FromDays(settings.ReviewDeadlineDays);
            var since = a.StatusChangedAt ?? a.SubmittedAt ?? now;
            if (owned.Contains(a.Status) && now - since > limit)
                list.Add(new OverdueItem(a.Id, a.Reference, a.FullName, a.Status, "stageOverdue", since, since + limit, Days(now - since - limit),
                    a.Officer?.StaffUserId, a.Officer?.DisplayName));
            foreach (var r in a.Reviews.Where(r => now - r.AssignedAt > limit))
                list.Add(new OverdueItem(a.Id, a.Reference, a.FullName, a.Status, "reviewOverdue", r.AssignedAt, r.AssignedAt + limit,
                    Days(now - r.AssignedAt - limit), r.StaffUserId, r.DisplayName));
            if (a.Correction is { } deadline && deadline < now)
                list.Add(new OverdueItem(a.Id, a.Reference, a.FullName, a.Status, "correctionOverdue", since, deadline, Days(now - deadline),
                    a.Officer?.StaffUserId, a.Officer?.DisplayName));
            foreach (var c in a.Conditions)
                list.Add(new OverdueItem(a.Id, a.Reference, a.FullName, a.Status, "conditionOverdue", c.CreatedAt, c.Deadline!.Value, Days(now - c.Deadline.Value), null, null));
            if (a.Offer is { } expires)
                list.Add(new OverdueItem(a.Id, a.Reference, a.FullName, a.Status, "offerExpired", expires, expires, Days(now - expires), null, null));
        }
        return list.OrderByDescending(x => x.DaysOverdue).ToList();
    }

    private static double Days(TimeSpan t) => Math.Round(Math.Max(0, t.TotalDays), 1);
}
