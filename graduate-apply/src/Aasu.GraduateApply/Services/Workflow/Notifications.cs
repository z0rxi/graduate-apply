using System.Globalization;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>Notification events; each has a template (seeded below, editable by the system administrator).</summary>
public static class NotificationEvents
{
    public const string Submitted = "submitted", Assigned = "assigned", Reassigned = "reassigned", Unassigned = "unassigned",
        CorrectionsRequested = "correctionsRequested", CorrectionReminder = "correctionReminder", CorrectionExpired = "correctionExpired",
        Resubmitted = "resubmitted", Verified = "verified", ReviewerAssigned = "reviewerAssigned", ReadyForDepartment = "readyForDepartment",
        InterviewScheduled = "interviewScheduled", InterviewChanged = "interviewChanged", InterviewCancelled = "interviewCancelled",
        ForwardedToCommittee = "forwardedToCommittee", Decision = "decision", ConditionalAcceptance = "conditionalAcceptance",
        ConditionAdded = "conditionAdded", ConditionReviewed = "conditionReviewed", ConditionDeadline = "conditionDeadline",
        ConditionEvidence = "conditionEvidence", ConditionsMet = "conditionsMet", OfferReminder = "offerReminder",
        OfferExpired = "offerExpired", OfferResponse = "offerResponse", SeatAvailable = "seatAvailable", Enrolled = "enrolled",
        Withdrawn = "withdrawn", ReviewOverdue = "reviewOverdue", Message = "message", ApplicantMessage = "applicantMessage";

    private const string Sign = "\n\nعمادة القبول والتسجيل — جامعة عبدالله السالم";
    private const string SignEn = "\n\nAdmissions and Registration — Abdullah Al Salem University";

    /// <summary>Default wording: (event, subject ar, subject en, body ar, body en). Placeholders: {{reference}}, {{name}}, {{program}}, {{status}}, {{deadline}}, {{date}}, {{message}}, {{instructions}}, {{studentId}}.</summary>
    public static readonly IReadOnlyList<(string Event, string SubjectAr, string SubjectEn, string BodyAr, string BodyEn)> Defaults =
    [
        (Submitted, "تم استلام طلبك {{reference}}", "Application {{reference}} received",
            "عزيزي/عزيزتي {{name}}،\nتم استلام طلبك للالتحاق ببرنامج {{program}}. الرقم المرجعي: {{reference}}. يمكنك متابعة حالة الطلب من بوابة التقديم." + Sign,
            "Dear {{name}},\nWe have received your application to {{program}}. Reference: {{reference}}. You can follow its progress in the application portal." + SignEn),
        (CorrectionsRequested, "مطلوب استكمال طلبك {{reference}}", "Action required on application {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nيرجى تعديل البيانات أو المستندات المطلوبة في طلبك قبل {{deadline}}:\n{{instructions}}" + Sign,
            "Dear {{name}},\nPlease correct the items requested on your application by {{deadline}}:\n{{instructions}}" + SignEn),
        (CorrectionReminder, "تذكير: استكمال طلبك {{reference}}", "Reminder: action required on {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nنذكّرك بأن موعد استكمال طلبك ينتهي في {{deadline}}." + Sign,
            "Dear {{name}},\nA reminder that the corrections on your application are due by {{deadline}}." + SignEn),
        (InterviewScheduled, "موعد مقابلة القبول — {{reference}}", "Admission interview — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتم تحديد موعد مقابلتك في {{date}}. يرجى تأكيد الحضور من بوابة التقديم." + Sign,
            "Dear {{name}},\nYour admission interview is scheduled for {{date}}. Please confirm in the application portal." + SignEn),
        (InterviewChanged, "تغيير موعد المقابلة — {{reference}}", "Interview updated — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتم تحديث تفاصيل مقابلتك. الموعد: {{date}}. يرجى مراجعة بوابة التقديم." + Sign,
            "Dear {{name}},\nYour interview details have changed. Time: {{date}}. Please check the application portal." + SignEn),
        (InterviewCancelled, "إلغاء المقابلة — {{reference}}", "Interview cancelled — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتم إلغاء موعد مقابلتك، وسنتواصل معك لتحديد موعد جديد عند الحاجة." + Sign,
            "Dear {{name}},\nYour interview has been cancelled. We will contact you if a new time is needed." + SignEn),
        (Decision, "قرار القبول — {{reference}}", "Admission decision — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nصدر قرار بشأن طلبك للالتحاق ببرنامج {{program}}: {{status}}.\n{{message}}\nيمكنك الاطلاع على التفاصيل من بوابة التقديم." + Sign,
            "Dear {{name}},\nA decision has been made on your application to {{program}}: {{status}}.\n{{message}}\nSee the application portal for details." + SignEn),
        (ConditionalAcceptance, "قبول مشروط — {{reference}}", "Conditional acceptance — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nيسرّنا إبلاغك بقبولك المشروط في برنامج {{program}}. يرجى الاطلاع على الشروط والرد على العرض قبل {{deadline}}.\n{{message}}" + Sign,
            "Dear {{name}},\nWe are pleased to offer you conditional admission to {{program}}. Please review the conditions and respond to the offer by {{deadline}}.\n{{message}}" + SignEn),
        (ConditionAdded, "شرط جديد على طلبك {{reference}}", "New condition on {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nأضيف شرط إلى قبولك: {{message}}. يرجى مراجعة بوابة التقديم." + Sign,
            "Dear {{name}},\nA condition has been added to your admission: {{message}}. Please check the application portal." + SignEn),
        (ConditionReviewed, "تحديث على شروط القبول — {{reference}}", "Admission condition update — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتمت مراجعة أحد شروط قبولك: {{status}}.\n{{message}}" + Sign,
            "Dear {{name}},\nOne of your admission conditions has been reviewed: {{status}}.\n{{message}}" + SignEn),
        (ConditionDeadline, "تذكير بموعد شرط القبول — {{reference}}", "Condition deadline reminder — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nموعد استيفاء الشرط «{{message}}» هو {{deadline}}." + Sign,
            "Dear {{name}},\nThe condition “{{message}}” is due by {{deadline}}." + SignEn),
        (ConditionsMet, "اكتمال شروط القبول — {{reference}}", "Admission conditions met — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتم استيفاء جميع شروط قبولك في برنامج {{program}}، وأصبح قبولك نهائيًا." + Sign,
            "Dear {{name}},\nAll the conditions of your admission to {{program}} have been met; your admission is now final." + SignEn),
        (OfferReminder, "تذكير بالرد على عرض القبول — {{reference}}", "Reminder: respond to your offer — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nيرجى الرد على عرض القبول قبل {{deadline}}." + Sign,
            "Dear {{name}},\nPlease respond to your admission offer by {{deadline}}." + SignEn),
        (OfferExpired, "انتهاء مهلة عرض القبول — {{reference}}", "Admission offer expired — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nانتهت مهلة الرد على عرض القبول دون رد." + Sign,
            "Dear {{name}},\nThe deadline to respond to your admission offer has passed." + SignEn),
        (Enrolled, "تم تسجيلك — {{reference}}", "You are enrolled — {{reference}}",
            "عزيزي/عزيزتي {{name}}،\nتم تسجيلك في برنامج {{program}}. الرقم الجامعي: {{studentId}}." + Sign,
            "Dear {{name}},\nYou are now enrolled in {{program}}. Student ID: {{studentId}}." + SignEn),
        (Message, "رسالة بشأن طلبك {{reference}}", "Message about application {{reference}}",
            "عزيزي/عزيزتي {{name}}،\n{{message}}" + Sign,
            "Dear {{name}},\n{{message}}" + SignEn),

        // staff (no applicant details beyond the reference: the portal shows the rest to those allowed to see it)
        (Assigned, "طلب جديد مسند إليك: {{reference}}", "Application assigned to you: {{reference}}",
            "أسند إليك الطلب {{reference}} ({{program}}) للتدقيق.", "Application {{reference}} ({{program}}) has been assigned to you for verification."),
        (Reassigned, "إعادة إسناد الطلب {{reference}}", "Application {{reference}} reassigned",
            "أعيد إسناد الطلب {{reference}} إلى موظف آخر.", "Application {{reference}} has been reassigned to another officer."),
        (Unassigned, "طلب بلا موظف مسؤول: {{reference}}", "Unassigned application: {{reference}}",
            "لا يوجد موظف قبول متاح للطلب {{reference}} ({{program}}). يرجى إسناده يدويًا.", "No admission officer was available for {{reference}} ({{program}}). Please assign it."),
        (Resubmitted, "أعيد تقديم الطلب {{reference}}", "Application {{reference}} resubmitted",
            "أرسل المتقدم التعديلات المطلوبة على الطلب {{reference}}.", "The applicant has submitted the requested corrections on {{reference}}."),
        (CorrectionExpired, "انتهت مهلة التعديل: {{reference}}", "Correction deadline passed: {{reference}}",
            "انتهت مهلة التعديلات المطلوبة على الطلب {{reference}} دون رد.", "The corrections requested on {{reference}} were not received by the deadline."),
        (Verified, "طلب جاهز للتقييم الأكاديمي: {{reference}}", "Ready for academic review: {{reference}}",
            "تم تدقيق الطلب {{reference}} ({{program}}) وهو بانتظار إسناد المقيّمين.", "Application {{reference}} ({{program}}) has been verified and needs reviewers."),
        (ReviewerAssigned, "طلب للتقييم: {{reference}}", "Application to evaluate: {{reference}}",
            "أسند إليك تقييم الطلب {{reference}} ({{program}}).", "You have been asked to evaluate {{reference}} ({{program}})."),
        (ReadyForDepartment, "الطلب جاهز لتوصية القسم: {{reference}}", "Ready for the department: {{reference}}",
            "اكتملت تقييمات الطلب {{reference}} وهو بانتظار توصية القسم.", "The evaluations of {{reference}} are complete; it awaits the department's recommendation."),
        (ForwardedToCommittee, "طلب بانتظار قرار اللجنة: {{reference}}", "Awaiting the committee: {{reference}}",
            "أحيل الطلب {{reference}} ({{program}}) إلى لجنة القبول.", "Application {{reference}} ({{program}}) has been forwarded to the admissions committee."),
        (ConditionEvidence, "مستند لشرط قبول: {{reference}}", "Condition evidence received: {{reference}}",
            "أرسل المتقدم مستندًا لأحد شروط القبول في الطلب {{reference}}.", "The applicant has sent evidence for a condition on {{reference}}."),
        (OfferResponse, "رد على عرض القبول: {{reference}}", "Offer response: {{reference}}",
            "رد المتقدم على عرض القبول في الطلب {{reference}}: {{status}}.", "The applicant responded to the offer on {{reference}}: {{status}}."),
        (SeatAvailable, "مقعد متاح في {{program}}", "Seat available in {{program}}",
            "أصبح مقعد متاحًا في برنامج {{program}} (الطلب {{reference}}). توجد طلبات في قائمة الانتظار.", "A seat is available in {{program}} (application {{reference}}). There are waitlisted applications."),
        (Withdrawn, "انسحاب من الطلب {{reference}}", "Application {{reference}} withdrawn",
            "انسحب المتقدم من الطلب {{reference}}.", "The applicant has withdrawn application {{reference}}."),
        (ReviewOverdue, "طلب متأخر: {{reference}}", "Overdue: {{reference}}",
            "الطلب {{reference}} في مرحلة «{{status}}» منذ {{date}}.", "Application {{reference}} has been in “{{status}}” since {{date}}."),
        (ApplicantMessage, "رسالة من المتقدم: {{reference}}", "Message from the applicant: {{reference}}",
            "أرسل المتقدم رسالة بشأن الطلب {{reference}}.", "The applicant has sent a message about {{reference}}."),
    ];

    public static readonly IReadOnlySet<string> All = Defaults.Select(d => d.Event).ToHashSet();
}

/// <summary>
/// Queues notifications in the same unit of work as the change that causes them; nothing is sent here.
/// <see cref="NotificationDispatcher"/> sends emails afterwards, so a delivery failure never undoes a workflow change.
/// </summary>
public sealed class NotificationService(AppDbContext db, AccessService access, AdmissionsClock clock)
{
    private Dictionary<string, NotificationTemplate>? _templates;

    public async Task ApplicantAsync(string evt, Application app, Dictionary<string, string>? values = null, CancellationToken ct = default, string? key = null)
    {
        var applicant = app.Applicant ?? await db.Applicants.FirstAsync(a => a.Id == app.ApplicantId, ct);
        await QueueAsync(evt, app, NotificationAudience.Applicant, applicant.Id, values, key, ct);
    }

    public async Task StaffAsync(string evt, Application app, IEnumerable<int> staffIds, Dictionary<string, string>? values = null, CancellationToken ct = default, string? key = null)
    {
        foreach (var id in staffIds.Distinct()) await QueueAsync(evt, app, NotificationAudience.Staff, id, values, key, ct);
    }

    /// <summary>Everyone holding the role for the application's department and program.</summary>
    public async Task RoleAsync(string evt, Application app, string role, Dictionary<string, string>? values = null, CancellationToken ct = default, string? key = null)
    {
        var ids = await access.StaffWithRole(role, app.Department, app.Program).Select(s => s.Id).ToListAsync(ct);
        await StaffAsync(evt, app, ids, values, ct, key);
    }

    private async Task QueueAsync(string evt, Application app, NotificationAudience audience, int recipient, Dictionary<string, string>? values, string? key, CancellationToken ct)
    {
        _templates ??= await db.NotificationTemplates.AsNoTracking().ToDictionaryAsync(t => t.Event, ct);
        if (!_templates.TryGetValue(evt, out var t) || !t.IsActive) return;
        var v = Values(app, values);
        var subject = $"{Render(t.SubjectAr, v, "ar")} | {Render(t.SubjectEn, v, "en")}";
        var body = $"{Render(t.BodyAr, v, "ar")}\n\n— — —\n\n{Render(t.BodyEn, v, "en")}";
        // The key makes a repeated event harmless: the same change never queues the same message twice.
        var dedup = $"{evt}:{app.Id}:{audience}:{recipient}:{key ?? app.Version.ToString(CultureInfo.InvariantCulture)}";
        foreach (var channel in new[] { NotificationChannel.Email, NotificationChannel.InApp })
        {
            if (channel == NotificationChannel.Email && !t.SendEmail || channel == NotificationChannel.InApp && !t.SendInApp) continue;
            var dedupKey = $"{dedup}:{channel}";
            if (db.ChangeTracker.Entries<Notification>().Any(e => e.Entity.DedupKey == dedupKey)
                || await db.Notifications.AnyAsync(n => n.DedupKey == dedupKey, ct)) continue;
            db.Notifications.Add(new Notification
            {
                Audience = audience, ApplicantId = audience == NotificationAudience.Applicant ? recipient : null,
                StaffUserId = audience == NotificationAudience.Staff ? recipient : null, ApplicationId = app.Id == 0 ? null : app.Id,
                Event = evt, Channel = channel, Subject = Cut(subject, 400), Body = Cut(body, 8000), DedupKey = dedupKey, CreatedAt = clock.UtcNow,
                // In-app notices are delivered by being stored; emails wait for the dispatcher.
                Status = channel == NotificationChannel.InApp ? NotificationStatus.Sent : NotificationStatus.Pending,
                SentAt = channel == NotificationChannel.InApp ? clock.UtcNow : null,
            });
        }
    }

    private Dictionary<string, string> Values(Application app, Dictionary<string, string>? extra)
    {
        var program = Catalog.Program(app.Program);
        var v = new Dictionary<string, string>
        {
            ["reference"] = app.Reference ?? "",
            ["name"] = app.FullName,
            ["program.ar"] = program?.Name.Ar ?? "",
            ["program.en"] = program?.Name.En ?? "",
            ["status.ar"] = StatusFlow.Labels[app.Status].Ar,
            ["status.en"] = StatusFlow.Labels[app.Status].En,
        };
        foreach (var (k, value) in extra ?? []) v[k] = value;
        return v;
    }

    public string Date(DateTime utc) => clock.ToLocal(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Render(string template, Dictionary<string, string> v, string lang)
    {
        var s = template;
        foreach (var (k, value) in v.Where(x => !x.Key.Contains('.')))
            s = s.Replace("{{" + k + "}}", value);
        foreach (var (k, value) in v.Where(x => x.Key.EndsWith("." + lang, StringComparison.Ordinal)))
            s = s.Replace("{{" + k[..^(lang.Length + 1)] + "}}", value);
        return System.Text.RegularExpressions.Regex.Replace(s, @"\{\{[a-zA-Z]+\}\}", "");
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>Adds the default template for any event that has none (existing wording is never overwritten).</summary>
    public static async Task EnsureTemplatesAsync(AppDbContext db, DateTime now, CancellationToken ct)
    {
        var existing = await db.NotificationTemplates.Select(t => t.Event).ToListAsync(ct);
        foreach (var d in NotificationEvents.Defaults.Where(d => !existing.Contains(d.Event)))
            db.NotificationTemplates.Add(new NotificationTemplate
            {
                Event = d.Event, SubjectAr = d.SubjectAr, SubjectEn = d.SubjectEn, BodyAr = d.BodyAr, BodyEn = d.BodyEn, UpdatedAt = now,
            });
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Sends queued emails with retries (1, 5, 15, 60 minutes; then marked Failed). Email:Mode "Log" (development)
/// only writes them to the log, and the tests replace the sender, so nothing real is sent outside production.
/// </summary>
public sealed class NotificationDispatcher(AppDbContext db, IEmailSender email, AdmissionsClock clock, ILogger<NotificationDispatcher> log)
{
    public const int MaxAttempts = 5;
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    public async Task<int> DispatchAsync(int batch = 50, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var due = await db.Notifications
            .Where(n => n.Channel == NotificationChannel.Email && n.Status == NotificationStatus.Pending && (n.NextAttemptAt == null || n.NextAttemptAt <= now))
            .OrderBy(n => n.Id).Take(batch).ToListAsync(ct);
        foreach (var n in due)
        {
            var to = n.Audience == NotificationAudience.Applicant
                ? await db.Applicants.Where(a => a.Id == n.ApplicantId).Select(a => a.Email).FirstOrDefaultAsync(ct)
                : await db.Staff.Where(s => s.Id == n.StaffUserId && s.IsActive).Select(s => s.Email).FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(to))
            {
                n.Status = NotificationStatus.Skipped;
                n.LastError = "noAddress";
            }
            else
            {
                try
                {
                    await email.SendAsync(to, n.Subject, n.Body, ct);
                    n.Status = NotificationStatus.Sent;
                    n.SentAt = clock.UtcNow;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    n.Attempts++;
                    n.LastError = ex.GetType().Name;   // never the message text: it can contain addresses
                    if (n.Attempts >= MaxAttempts) n.Status = NotificationStatus.Failed;
                    else n.NextAttemptAt = clock.UtcNow + Backoff[Math.Min(n.Attempts - 1, Backoff.Length - 1)];
                    log.LogWarning("Notification {Id} ({Event}) could not be sent, attempt {Attempt}: {Error}", n.Id, n.Event, n.Attempts, n.LastError);
                }
            }
            await db.SaveChangesAsync(ct);   // one at a time, so a crash never resends what was already sent
        }
        return due.Count;
    }
}
