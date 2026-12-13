using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;

namespace Aasu.GraduateApply.Tests;

public sealed class AdminTests(TestApp app) : IClassFixture<TestApp>
{
    private static int[] Ids(JsonNode list) => list["items"]!.AsArray().Select(i => (int)i!["id"]!).ToArray();

    /// <summary>Submitted applications whose applicants share a last name no other test uses, so a search finds exactly them.</summary>
    private async Task<(string Tag, List<int> Ids)> SubmitManyAsync(params (string First, string Gpa, string Score)[] people)
    {
        var tag = $"وسم{Guid.NewGuid().ToString("N")[..6]}";
        var ids = new List<int>();
        var admin = await app.StaffAsync();
        foreach (var p in people)
        {
            var a = await app.NewApplicantAsync(p.First, tag);
            var state = await TestApp.SubmitCompleteAsync(a.Client, p.Gpa, p.Score);
            var list = await admin.GetJsonAsync($"/api/admin/applications?q={Uri.EscapeDataString((string)state["submitted"]!["ref"]!)}");
            ids.Add(Ids(list).Single());
        }
        return (tag, ids);
    }

    [Fact]
    public async Task Staff_pages_need_a_staff_sign_in()
    {
        await Http.ExpectAsync(await app.Browser().GetAsync("/api/admin/applications"), HttpStatusCode.Unauthorized);
        // An applicant's cookie is not a staff sign-in.
        var a = await app.NewApplicantAsync();
        await Http.ExpectAsync(await a.Client.GetAsync("/api/admin/applications"), HttpStatusCode.Unauthorized);

        var bad = await Http.ExpectAsync(await app.Browser().PostAsJsonAsync("/api/admin/auth/signin", new { userName = TestApp.AdminUser, password = "nope" }), HttpStatusCode.BadRequest);
        Assert.Equal("signInError", (string?)bad!["error"]);
        var me = await (await app.StaffAsync()).GetJsonAsync("/api/admin/auth/me");
        Assert.Equal("Admin", (string?)me["role"]);
    }

    [Fact]
    public async Task Sorting_combines_cards_and_keeps_numbers_as_the_tie_breaker()
    {
        var (tag, ids) = await SubmitManyAsync(("أ", "3.20", "100"), ("ب", "3.90", "85"), ("ج", "3.20", "110"));
        var admin = await app.StaffAsync();
        var q = Uri.EscapeDataString(tag);

        Assert.Equal([ids[1], ids[0], ids[2]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&sort=gpa:desc,number:asc")));
        Assert.Equal([ids[1], ids[2], ids[0]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&sort=gpa:desc,lang:desc")));
        Assert.Equal([ids[2], ids[1], ids[0]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}")));   // newest first by default
        Assert.Equal([ids[0], ids[1], ids[2]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&sort=number:asc")));
    }

    [Fact]
    public async Task Filters_search_and_pages()
    {
        var (tag, ids) = await SubmitManyAsync(("أحمد", "2.80", "95"), ("مريم", "3.60", "95"), ("ليلى", "3.70", "100"));
        var admin = await app.StaffAsync();
        var q = Uri.EscapeDataString(tag);

        // Below the minimum GPA of 3.0 (English scores under the minimum cannot be submitted at all).
        Assert.Equal([ids[0]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&screening=below")));
        Assert.Equal([ids[2], ids[1]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&screening=meets")));
        Assert.Equal([ids[2], ids[1]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&gpaMin=3.5")));
        Assert.Equal([ids[0]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={q}&gpaMax=3")));

        // Arabic search ignores hamza forms: "احمد" finds "أحمد".
        Assert.Equal([ids[0]], Ids(await admin.GetJsonAsync($"/api/admin/applications?q={Uri.EscapeDataString($"احمد {tag}")}")));

        // Pages past the end show the last page; page sizes other than 10/25/50/100 fall back to 10.
        var page = await admin.GetJsonAsync($"/api/admin/applications?q={q}&pageSize=7&page=9");
        Assert.Equal(3, (int)page["total"]!);
        Assert.Equal(1, (int)page["page"]!);
        Assert.Equal(10, (int)page["pageSize"]!);
        Assert.Equal(3, page["items"]!.AsArray().Count);
    }

    [Fact]
    public async Task Review_stages_and_decisions_reach_the_applicant()
    {
        var (applicant, id, _) = await app.SubmittedAsync();
        var admin = await app.StaffAsync();

        // Free status setting is gone: every change goes through the workflow.
        var gone = await Http.ExpectAsync(await admin.PostAsJsonAsync($"/api/admin/applications/{id}/stage", new { stage = 3 }), HttpStatusCode.Gone);
        Assert.Equal("replacedByWorkflow", (string?)gone!["error"]);
        await Http.ExpectAsync(await admin.PostAsJsonAsync($"/api/admin/applications/{id}/decision", new { decision = "accepted" }), HttpStatusCode.Gone);

        // Submitted before any officer existed here, so it waits unassigned; the supervisor takes it on.
        var t = await app.TeamAsync();
        await t.Supervisor.VerifyAsync(id);
        var seen = await applicant.Client.GetJsonAsync("/api/application");
        Assert.Equal(1, (int)seen["submitted"]!["stage"]!);
        Assert.Null((string?)seen["submitted"]!["decision"]);

        await t.ToCommitteeAsync(id);
        Assert.Equal(3, (int)(await applicant.Client.GetJsonAsync("/api/application"))["submitted"]!["stage"]!);
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "Strong file." });
        seen = await applicant.Client.GetJsonAsync("/api/application");
        Assert.Equal("accepted", (string?)seen["submitted"]!["decision"]);
        Assert.Equal("Accepted", (string?)seen["submitted"]!["status"]);

        // The admin detail shows the history the workflow wrote, newest first.
        var detail = await admin.GetJsonAsync($"/api/admin/applications/{id}");
        var actions = detail["events"]!.AsArray().Select(e => (string?)e!["action"]).ToList();
        Assert.Equal("submitted", actions[^1]);
        Assert.Contains("decision", actions);
    }

    [Fact]
    public async Task Documents_are_served_to_staff_without_caching()
    {
        var a = await app.NewApplicantAsync();
        var state = await TestApp.SubmitCompleteAsync(a.Client);
        var admin = await app.StaffAsync();
        var id = Ids(await admin.GetJsonAsync($"/api/admin/applications?q={Uri.EscapeDataString((string)state["submitted"]!["ref"]!)}")).Single();
        var detail = await admin.GetJsonAsync($"/api/admin/applications/{id}");
        var docId = (int)detail["documents"]![0]!["id"]!;

        var res = await admin.GetAsync($"/api/admin/documents/{docId}?download=true");
        await Http.ExpectAsync(res, HttpStatusCode.OK);
        Assert.Equal("application/pdf", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.Equal(Files.Pdf, await res.Content.ReadAsByteArrayAsync());

        // Files of applications that are still drafts are not shown to staff.
        var draft = await app.NewApplicantAsync();
        await TestApp.Upload(draft.Client, "transcript");
        var draftDoc = (int)(await draft.Client.GetJsonAsync("/api/application"))["docs"]!["transcript"]!["id"]!;
        await Http.ExpectAsync(await admin.GetAsync($"/api/admin/documents/{draftDoc}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Excel_export_has_a_header_and_one_row_per_application()
    {
        var (tag, _) = await SubmitManyAsync(("هدى", "3.10", "90"), ("دانة", "3.30", "92"));
        var admin = await app.StaffAsync();
        var res = await admin.GetAsync($"/api/admin/applications/export?q={Uri.EscapeDataString(tag)}&lang=ar");
        await Http.ExpectAsync(res, HttpStatusCode.OK);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", res.Content.Headers.ContentType?.MediaType);

        using var book = new XLWorkbook(await res.Content.ReadAsStreamAsync());
        var sheet = book.Worksheet(1);
        Assert.True(sheet.RightToLeft);
        Assert.Equal(3, sheet.LastRowUsed()!.RowNumber());
        Assert.Contains(sheet.Column(1).CellsUsed().Skip(1), c => c.GetString().Length > 0);
    }

    [Fact]
    public async Task Overview_counts_submitted_applications()
    {
        await SubmitManyAsync(("سلمى", "3.40", "100"));
        var o = await (await app.StaffAsync()).GetJsonAsync("/api/admin/overview");
        Assert.True((int)o["totals"]!["submitted"]! >= 1);
        Assert.Equal(4, o["stages"]!.AsArray().Count);
        Assert.Equal(5, o["programs"]!.AsArray().Count);
        var notifications = await (await app.StaffAsync()).GetJsonAsync("/api/admin/notifications");
        Assert.True((int)notifications["count"]! >= 1);
    }

    [Fact]
    public async Task Only_administrators_manage_staff_and_changes_end_sessions()
    {
        var admin = await app.StaffAsync();
        var userName = $"rev{Guid.NewGuid().ToString("N")[..6]}";

        var invalid = await Http.ExpectAsync(await admin.PostAsJsonAsync("/api/admin/staff", new { userName = "Bad Name", displayName = "", password = "short", role = "Boss" }), HttpStatusCode.BadRequest);
        Assert.Equal("userNameFormat", (string?)invalid!["errors"]!["userName"]);
        Assert.Equal("staffPasswordRule", (string?)invalid["errors"]!["password"]);
        Assert.Equal("choose", (string?)invalid["errors"]!["role"]);

        var created = await Http.ExpectAsync(await admin.PostAsJsonAsync("/api/admin/staff", new { userName, displayName = "Reviewer", password = "Reviewer-2027", role = "Reviewer" }), HttpStatusCode.OK);
        var id = (int)created!["id"]!;
        var taken = await Http.ExpectAsync(await admin.PostAsJsonAsync("/api/admin/staff", new { userName, displayName = "Again", password = "Reviewer-2027", role = "Reviewer" }), HttpStatusCode.BadRequest);
        Assert.Equal("userNameTaken", (string?)taken!["errors"]!["userName"]);

        var reviewer = await app.StaffAsync(userName, "Reviewer-2027");
        await Http.ExpectAsync(await reviewer.GetAsync("/api/admin/applications"), HttpStatusCode.OK);
        await Http.ExpectAsync(await reviewer.GetAsync("/api/admin/staff"), HttpStatusCode.Forbidden);

        // Administrators cannot lock themselves out.
        var me = (int)(await admin.GetJsonAsync("/api/admin/auth/me"))["id"]!;
        var self = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/staff/{me}", new { isActive = false }), HttpStatusCode.BadRequest);
        Assert.Equal("notSelf", (string?)self!["errors"]!["role"]);

        // Deactivating the reviewer ends their open session at once.
        await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/staff/{id}", new { isActive = false }), HttpStatusCode.OK);
        await Http.ExpectAsync(await reviewer.GetAsync("/api/admin/applications"), HttpStatusCode.Unauthorized);
        await Http.ExpectAsync(await app.Browser().PostAsJsonAsync("/api/admin/auth/signin", new { userName, password = "Reviewer-2027" }), HttpStatusCode.BadRequest);
    }
}
