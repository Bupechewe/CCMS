using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddReleaseFeatures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "AnonymizedAt",
            table: "Users",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DeletionRequestedAt",
            table: "Users",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Details",
            table: "OrganizationAuditEvents",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "TermsAcceptedAt",
            table: "Complaints",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TermsVersion",
            table: "Complaints",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ChecklistProgress",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: false),
                Role = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                CompletedSteps = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                DismissedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChecklistProgress", x => x.Id);
                table.ForeignKey(
                    name: "FK_ChecklistProgress_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "LegalDocuments",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ConfirmedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ConfirmedByUserId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LegalDocuments", x => x.Id);
                table.ForeignKey(
                    name: "FK_LegalDocuments_Organizations_OrganizationId",
                    column: x => x.OrganizationId,
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LegalDocuments_Users_ConfirmedByUserId",
                    column: x => x.ConfirmedByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TermsAcceptances",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: false),
                OrganizationId = table.Column<int>(type: "int", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false),
                AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TermsAcceptances", x => x.Id);
                table.ForeignKey(
                    name: "FK_TermsAcceptances_Organizations_OrganizationId",
                    column: x => x.OrganizationId,
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TermsAcceptances_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Users_DeletionRequestedAt",
            table: "Users",
            column: "DeletionRequestedAt",
            filter: "[DeletionRequestedAt] IS NOT NULL AND [AnonymizedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ChecklistProgress_UserId_Role",
            table: "ChecklistProgress",
            columns: new[] { "UserId", "Role" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LegalDocuments_ConfirmedByUserId",
            table: "LegalDocuments",
            column: "ConfirmedByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_LegalDocuments_OrganizationId_Kind_Version",
            table: "LegalDocuments",
            columns: new[] { "OrganizationId", "Kind", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TermsAcceptances_OrganizationId",
            table: "TermsAcceptances",
            column: "OrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_TermsAcceptances_UserId_OrganizationId_Version",
            table: "TermsAcceptances",
            columns: new[] { "UserId", "OrganizationId", "Version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ChecklistProgress");

        migrationBuilder.DropTable(
            name: "LegalDocuments");

        migrationBuilder.DropTable(
            name: "TermsAcceptances");

        migrationBuilder.DropIndex(
            name: "IX_Users_DeletionRequestedAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "AnonymizedAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "DeletionRequestedAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "Details",
            table: "OrganizationAuditEvents");

        migrationBuilder.DropColumn(
            name: "TermsAcceptedAt",
            table: "Complaints");

        migrationBuilder.DropColumn(
            name: "TermsVersion",
            table: "Complaints");
    }
}
