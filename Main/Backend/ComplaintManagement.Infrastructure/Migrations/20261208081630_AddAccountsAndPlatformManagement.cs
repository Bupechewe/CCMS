using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddAccountsAndPlatformManagement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsPlatformAccount",
            table: "Users",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "MustChangePassword",
            table: "Users",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "SuspendedAt",
            table: "Users",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "SuspendedAt",
            table: "Organizations",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ActorUserId",
            table: "AccountAuditEvents",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Details",
            table: "AccountAuditEvents",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "OrganizationId",
            table: "AccountAuditEvents",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Reason",
            table: "AccountAuditEvents",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AccountCodes",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: false),
                Purpose = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                CodeHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                SentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                FailedAttempts = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountCodes", x => x.Id);
                table.ForeignKey(
                    name: "FK_AccountCodes_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "BackupCodes",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: false),
                CodeHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UsedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupCodes", x => x.Id);
                table.ForeignKey(
                    name: "FK_BackupCodes_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RefreshTokens",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: false),
                FamilyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                SessionVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                FamilyExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UsedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_RefreshTokens_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccountAuditEvents_ActorUserId",
            table: "AccountAuditEvents",
            column: "ActorUserId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountAuditEvents_OrganizationId_OccurredAt",
            table: "AccountAuditEvents",
            columns: new[] { "OrganizationId", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AccountCodes_ExpiresAt",
            table: "AccountCodes",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_AccountCodes_UserId_Purpose",
            table: "AccountCodes",
            columns: new[] { "UserId", "Purpose" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BackupCodes_UserId_CodeHash",
            table: "BackupCodes",
            columns: new[] { "UserId", "CodeHash" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_ExpiresAt",
            table: "RefreshTokens",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_FamilyId",
            table: "RefreshTokens",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_TokenHash",
            table: "RefreshTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_UserId",
            table: "RefreshTokens",
            column: "UserId");

        migrationBuilder.AddForeignKey(
            name: "FK_AccountAuditEvents_Organizations_OrganizationId",
            table: "AccountAuditEvents",
            column: "OrganizationId",
            principalTable: "Organizations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_AccountAuditEvents_Users_ActorUserId",
            table: "AccountAuditEvents",
            column: "ActorUserId",
            principalTable: "Users",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_AccountAuditEvents_Organizations_OrganizationId",
            table: "AccountAuditEvents");

        migrationBuilder.DropForeignKey(
            name: "FK_AccountAuditEvents_Users_ActorUserId",
            table: "AccountAuditEvents");

        migrationBuilder.DropTable(
            name: "AccountCodes");

        migrationBuilder.DropTable(
            name: "BackupCodes");

        migrationBuilder.DropTable(
            name: "RefreshTokens");

        migrationBuilder.DropIndex(
            name: "IX_AccountAuditEvents_ActorUserId",
            table: "AccountAuditEvents");

        migrationBuilder.DropIndex(
            name: "IX_AccountAuditEvents_OrganizationId_OccurredAt",
            table: "AccountAuditEvents");

        migrationBuilder.DropColumn(
            name: "IsPlatformAccount",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "MustChangePassword",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "SuspendedAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "SuspendedAt",
            table: "Organizations");

        migrationBuilder.DropColumn(
            name: "ActorUserId",
            table: "AccountAuditEvents");

        migrationBuilder.DropColumn(
            name: "Details",
            table: "AccountAuditEvents");

        migrationBuilder.DropColumn(
            name: "OrganizationId",
            table: "AccountAuditEvents");

        migrationBuilder.DropColumn(
            name: "Reason",
            table: "AccountAuditEvents");
    }
}
