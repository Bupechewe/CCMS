using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddComplaintWorkflowState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WorkflowStateId",
                table: "Complaints",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_WorkflowStateId",
                table: "Complaints",
                column: "WorkflowStateId");

            migrationBuilder.AddForeignKey(
                name: "FK_Complaints_WorkflowStates_WorkflowStateId",
                table: "Complaints",
                column: "WorkflowStateId",
                principalTable: "WorkflowStates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Complaints_WorkflowStates_WorkflowStateId",
                table: "Complaints");

            migrationBuilder.DropIndex(
                name: "IX_Complaints_WorkflowStateId",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "WorkflowStateId",
                table: "Complaints");
        }
    }
}
