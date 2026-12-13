using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aasu.GraduateApply.Data.Migrations.Sqlite
{
    /// <summary>Maps existing applications, documents, history and staff accounts to the workflow (data only, no schema change).</summary>
    public partial class WorkflowData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The first admission cycle, which every existing application belongs to, is created by the Workflow
            // migration: it must exist before the Applications → Cycles foreign key is added.

            // Existing data, mapped to the workflow. Nothing is deleted: Stage, Decision and Role stay as they were.
            migrationBuilder.Sql(@"UPDATE ""Applications"" SET ""Status"" = CASE
    WHEN ""SubmittedAt"" IS NULL THEN 'Draft'
    WHEN ""Decision"" = 'accepted' THEN 'Accepted'
    WHEN ""Decision"" = 'rejected' THEN 'Rejected'
    WHEN ""Stage"" = 0 THEN 'Submitted'
    WHEN ""Stage"" = 1 THEN 'UnderVerification'
    WHEN ""Stage"" = 2 THEN 'AcademicReview'
    ELSE 'CommitteeReview' END,
    ""StatusChangedAt"" = COALESCE(""DecidedAt"", ""SubmittedAt"");");
            migrationBuilder.Sql(@"UPDATE ""Documents"" SET ""Status"" = 'PendingReview'
    WHERE ""ApplicationId"" IN (SELECT ""Id"" FROM ""Applications"" WHERE ""SubmittedAt"" IS NOT NULL);");
            migrationBuilder.Sql(@"UPDATE ""Events"" SET ""Visibility"" = 'Applicant' WHERE ""Action"" IN ('submitted', 'stage', 'decision');");
            migrationBuilder.Sql(@"UPDATE ""Events"" SET ""ActorType"" = 'Applicant' WHERE ""Action"" = 'submitted';");
            // Admin = system administrator + admission supervisor (not the committee: decisions need an explicit grant).
            migrationBuilder.Sql(@"INSERT INTO ""RoleGrants"" (""StaffUserId"", ""Role"", ""GrantedAt"")
    SELECT ""Id"", 'SystemAdministrator', ""CreatedAt"" FROM ""Staff"" WHERE ""Role"" = 'Admin';");
            migrationBuilder.Sql(@"INSERT INTO ""RoleGrants"" (""StaffUserId"", ""Role"", ""GrantedAt"")
    SELECT ""Id"", 'AdmissionSupervisor', ""CreatedAt"" FROM ""Staff"" WHERE ""Role"" = 'Admin';");
            migrationBuilder.Sql(@"INSERT INTO ""RoleGrants"" (""StaffUserId"", ""Role"", ""GrantedAt"")
    SELECT ""Id"", 'AdmissionOfficer', ""CreatedAt"" FROM ""Staff"" WHERE ""Role"" <> 'Admin';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mapped values stay; the Workflow migration's Down removes the columns that hold them.
        }
    }
}
