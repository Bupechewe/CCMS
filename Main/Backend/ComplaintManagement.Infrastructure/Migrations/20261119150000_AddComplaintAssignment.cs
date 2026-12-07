using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

[DbContext(typeof(ComplaintDbContext))]
[Migration("20261119150000_AddComplaintAssignment")]
public sealed partial class AddComplaintAssignment : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "AssignedToUserId", table: "Complaints", type: "int", nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Complaints_AssignedToUserId", table: "Complaints", column: "AssignedToUserId");

        migrationBuilder.AddForeignKey(
            name: "FK_Complaints_Users_AssignedToUserId", table: "Complaints", column: "AssignedToUserId",
            principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateTable(
            name: "ComplaintAssignmentHistory",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                ComplaintId = table.Column<int>(type: "int", nullable: false),
                PreviousAssigneeUserId = table.Column<int>(type: "int", nullable: true),
                AssignedToUserId = table.Column<int>(type: "int", nullable: true),
                AssignedByUserId = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplaintAssignmentHistory", x => x.Id);
                table.ForeignKey("FK_ComplaintAssignmentHistory_Complaints_ComplaintId", x => x.ComplaintId, "Complaints", "Id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_ComplaintAssignmentHistory_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAssignmentHistory_Users_AssignedByUserId", x => x.AssignedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAssignmentHistory_Users_AssignedToUserId", x => x.AssignedToUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAssignmentHistory_Users_PreviousAssigneeUserId", x => x.PreviousAssigneeUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("IX_ComplaintAssignmentHistory_AssignedByUserId", "ComplaintAssignmentHistory", "AssignedByUserId");
        migrationBuilder.CreateIndex("IX_ComplaintAssignmentHistory_AssignedToUserId", "ComplaintAssignmentHistory", "AssignedToUserId");
        migrationBuilder.CreateIndex("IX_ComplaintAssignmentHistory_ComplaintId_OccurredAt", "ComplaintAssignmentHistory", new[] { "ComplaintId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_ComplaintAssignmentHistory_OrganizationId", "ComplaintAssignmentHistory", "OrganizationId");
        migrationBuilder.CreateIndex("IX_ComplaintAssignmentHistory_PreviousAssigneeUserId", "ComplaintAssignmentHistory", "PreviousAssigneeUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ComplaintAssignmentHistory");
        migrationBuilder.DropForeignKey(name: "FK_Complaints_Users_AssignedToUserId", table: "Complaints");
        migrationBuilder.DropIndex(name: "IX_Complaints_AssignedToUserId", table: "Complaints");
        migrationBuilder.DropColumn(name: "AssignedToUserId", table: "Complaints");
    }
}
