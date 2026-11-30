using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddComplaintClassificationHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ComplaintClassificationHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    ComplaintId = table.Column<int>(type: "int", nullable: false),
                    PreviousCategoryId = table.Column<int>(type: "int", nullable: true),
                    NewCategoryId = table.Column<int>(type: "int", nullable: true),
                    PreviousDepartmentId = table.Column<int>(type: "int", nullable: true),
                    NewDepartmentId = table.Column<int>(type: "int", nullable: true),
                    ChangedByUserId = table.Column<int>(type: "int", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplaintClassificationHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComplaintClassificationHistory_Complaints_ComplaintId_OrganizationId",
                        columns: x => new { x.ComplaintId, x.OrganizationId },
                        principalTable: "Complaints",
                        principalColumns: new[] { "Id", "OrganizationId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintClassificationHistory_ComplaintId_OccurredAt_Id",
                table: "ComplaintClassificationHistory",
                columns: new[] { "ComplaintId", "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintClassificationHistory_ComplaintId_OrganizationId",
                table: "ComplaintClassificationHistory",
                columns: new[] { "ComplaintId", "OrganizationId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComplaintClassificationHistory");
        }
    }
}
