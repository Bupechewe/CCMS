using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddRetrySafetyAndAccountAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountAuditEvents",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<int>(type: "int", nullable: true),
                EventType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IpAddress = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true),
                CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountAuditEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_AccountAuditEvents_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IdempotencyRecords",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Scope = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                KeyHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                RequestHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                StatusCode = table.Column<int>(type: "int", nullable: false),
                Location = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ProtectedResponse = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IdempotencyRecords", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccountAuditEvents_OccurredAt",
            table: "AccountAuditEvents",
            column: "OccurredAt");

        migrationBuilder.CreateIndex(
            name: "IX_AccountAuditEvents_UserId_OccurredAt",
            table: "AccountAuditEvents",
            columns: new[] { "UserId", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_IdempotencyRecords_ExpiresAt",
            table: "IdempotencyRecords",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_IdempotencyRecords_Scope_KeyHash",
            table: "IdempotencyRecords",
            columns: new[] { "Scope", "KeyHash" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccountAuditEvents");

        migrationBuilder.DropTable(
            name: "IdempotencyRecords");
    }
}
