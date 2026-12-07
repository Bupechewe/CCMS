using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

[DbContext(typeof(ComplaintDbContext))]
[Migration("20261118223000_AddOrganizationInvitationsAndAudit")]
public sealed class AddOrganizationInvitationsAndAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OrganizationInvitations",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                InvitedByUserId = table.Column<int>(type: "int", nullable: false),
                Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                NormalizedEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                Role = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                AcceptedByUserId = table.Column<int>(type: "int", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrganizationInvitations", x => x.Id);
                table.ForeignKey("FK_OrganizationInvitations_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_OrganizationInvitations_Users_InvitedByUserId", x => x.InvitedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_OrganizationInvitations_Users_AcceptedByUserId", x => x.AcceptedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OrganizationAuditEvents",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                ActorUserId = table.Column<int>(type: "int", nullable: true),
                TargetUserId = table.Column<int>(type: "int", nullable: true),
                EventType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                TargetEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrganizationAuditEvents", x => x.Id);
                table.ForeignKey("FK_OrganizationAuditEvents_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_OrganizationAuditEvents_Users_ActorUserId", x => x.ActorUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_OrganizationAuditEvents_Users_TargetUserId", x => x.TargetUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("IX_OrganizationInvitations_TokenHash", "OrganizationInvitations", "TokenHash", unique: true);
        migrationBuilder.CreateIndex("IX_OrganizationInvitations_OrganizationId_NormalizedEmail_ExpiresAt", "OrganizationInvitations", new[] { "OrganizationId", "NormalizedEmail", "ExpiresAt" });
        migrationBuilder.CreateIndex("IX_OrganizationInvitations_InvitedByUserId", "OrganizationInvitations", "InvitedByUserId");
        migrationBuilder.CreateIndex("IX_OrganizationInvitations_AcceptedByUserId", "OrganizationInvitations", "AcceptedByUserId");
        migrationBuilder.CreateIndex("IX_OrganizationAuditEvents_OrganizationId_OccurredAt", "OrganizationAuditEvents", new[] { "OrganizationId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_OrganizationAuditEvents_ActorUserId", "OrganizationAuditEvents", "ActorUserId");
        migrationBuilder.CreateIndex("IX_OrganizationAuditEvents_TargetUserId", "OrganizationAuditEvents", "TargetUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "OrganizationAuditEvents");
        migrationBuilder.DropTable(name: "OrganizationInvitations");
    }
}
