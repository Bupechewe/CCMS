using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountAndAnonymousComplaintAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowAnonymousSubmissions",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AnonymousRetentionDays",
                table: "Organizations",
                type: "int",
                nullable: false,
                defaultValue: 365);

            migrationBuilder.AddColumn<int>(
                name: "TargetComplaintId",
                table: "OrganizationAuditEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AnonymousContentPurgedAt",
                table: "Complaints",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAnonymous",
                table: "Complaints",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Organizations_AnonymousRetentionDays",
                table: "Organizations",
                sql: "[AnonymousRetentionDays] BETWEEN 1 AND 3650");

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_AnonymousRetention",
                table: "Complaints",
                column: "SubmittedAt",
                filter: "[IsAnonymous] = 1 AND [AnonymousContentPurgedAt] IS NULL")
                .Annotation("SqlServer:Include", new[] { "OrganizationId", "AnonymousContentPurgedAt" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Complaints_AnonymousIdentity",
                table: "Complaints",
                sql: "[IsAnonymous] = 0 OR ([SubmittedByUserId] IS NULL AND [GuestName] IS NULL AND [GuestEmail] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Organizations_AnonymousRetentionDays",
                table: "Organizations");

            migrationBuilder.DropIndex(
                name: "IX_Complaints_AnonymousRetention",
                table: "Complaints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Complaints_AnonymousIdentity",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "AllowAnonymousSubmissions",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "AnonymousRetentionDays",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "TargetComplaintId",
                table: "OrganizationAuditEvents");

            migrationBuilder.DropColumn(
                name: "AnonymousContentPurgedAt",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "IsAnonymous",
                table: "Complaints");
        }
    }
}
