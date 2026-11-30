using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddComplaintSlaManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationSlaPolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    ResponseTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    ResolutionTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationSlaPolicies", x => x.Id);
                    table.UniqueConstraint("AK_OrganizationSlaPolicies_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.CheckConstraint("CK_SlaPolicy_ResolutionTarget", "[ResolutionTargetMinutes] > 0");
                    table.CheckConstraint("CK_SlaPolicy_ResponseTarget", "[ResponseTargetMinutes] > 0");
                    table.ForeignKey(
                        name: "FK_OrganizationSlaPolicies_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ComplaintSlas",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    ComplaintId = table.Column<int>(type: "int", nullable: false),
                    PolicyId = table.Column<int>(type: "int", nullable: false),
                    CycleNumber = table.Column<int>(type: "int", nullable: false),
                    ResponseTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    ResolutionTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ResponseDueAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ResolutionDueAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FirstResponseAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplaintSlas", x => x.Id);
                    table.UniqueConstraint("AK_ComplaintSlas_Id_OrganizationId_ComplaintId", x => new { x.Id, x.OrganizationId, x.ComplaintId });
                    table.CheckConstraint("CK_ComplaintSla_Cycle", "[CycleNumber] > 0");
                    table.CheckConstraint("CK_ComplaintSla_Deadlines", "[ResponseDueAt] > [StartedAt] AND [ResolutionDueAt] > [StartedAt]");
                    table.CheckConstraint("CK_ComplaintSla_Targets", "[ResponseTargetMinutes] > 0 AND [ResolutionTargetMinutes] > 0");
                    table.ForeignKey(
                        name: "FK_ComplaintSlas_Complaints_ComplaintId_OrganizationId",
                        columns: x => new { x.ComplaintId, x.OrganizationId },
                        principalTable: "Complaints",
                        principalColumns: new[] { "Id", "OrganizationId" });
                    table.ForeignKey(
                        name: "FK_ComplaintSlas_OrganizationSlaPolicies_PolicyId_OrganizationId",
                        columns: x => new { x.PolicyId, x.OrganizationId },
                        principalTable: "OrganizationSlaPolicies",
                        principalColumns: new[] { "Id", "OrganizationId" });
                });

            migrationBuilder.CreateTable(
                name: "ComplaintSlaEscalations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    ComplaintId = table.Column<int>(type: "int", nullable: false),
                    ComplaintSlaId = table.Column<long>(type: "bigint", nullable: false),
                    DeadlineType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DueAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EscalatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NotificationQueuedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplaintSlaEscalations", x => x.Id);
                    table.CheckConstraint("CK_SlaEscalation_DeadlineType", "[DeadlineType] IN ('Response', 'Resolution')");
                    table.ForeignKey(
                        name: "FK_ComplaintSlaEscalations_ComplaintSlas_ComplaintSlaId_OrganizationId_ComplaintId",
                        columns: x => new { x.ComplaintSlaId, x.OrganizationId, x.ComplaintId },
                        principalTable: "ComplaintSlas",
                        principalColumns: new[] { "Id", "OrganizationId", "ComplaintId" });
                    table.ForeignKey(
                        name: "FK_ComplaintSlaEscalations_Complaints_ComplaintId_OrganizationId",
                        columns: x => new { x.ComplaintId, x.OrganizationId },
                        principalTable: "Complaints",
                        principalColumns: new[] { "Id", "OrganizationId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlaEscalations_ComplaintId_OrganizationId",
                table: "ComplaintSlaEscalations",
                columns: new[] { "ComplaintId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlaEscalations_ComplaintSlaId_DeadlineType",
                table: "ComplaintSlaEscalations",
                columns: new[] { "ComplaintSlaId", "DeadlineType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlaEscalations_ComplaintSlaId_OrganizationId_ComplaintId",
                table: "ComplaintSlaEscalations",
                columns: new[] { "ComplaintSlaId", "OrganizationId", "ComplaintId" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlas_ComplaintId_CycleNumber",
                table: "ComplaintSlas",
                columns: new[] { "ComplaintId", "CycleNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlas_ComplaintId_OrganizationId",
                table: "ComplaintSlas",
                columns: new[] { "ComplaintId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlas_OrganizationId_ResolutionDueAt",
                table: "ComplaintSlas",
                columns: new[] { "OrganizationId", "ResolutionDueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlas_OrganizationId_ResponseDueAt",
                table: "ComplaintSlas",
                columns: new[] { "OrganizationId", "ResponseDueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintSlas_PolicyId_OrganizationId",
                table: "ComplaintSlas",
                columns: new[] { "PolicyId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationSlaPolicies_OrganizationId",
                table: "OrganizationSlaPolicies",
                column: "OrganizationId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComplaintSlaEscalations");

            migrationBuilder.DropTable(
                name: "ComplaintSlas");

            migrationBuilder.DropTable(
                name: "OrganizationSlaPolicies");
        }
    }
}
