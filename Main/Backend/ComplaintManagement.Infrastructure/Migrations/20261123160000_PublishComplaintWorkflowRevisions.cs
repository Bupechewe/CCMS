using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ComplaintManagement.Infrastructure.Migrations;

[DbContext(typeof(ComplaintDbContext))]
[Migration("20261123160000_PublishComplaintWorkflowRevisions")]
public sealed class PublishComplaintWorkflowRevisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsPublished", table: "WorkflowDefinitions", type: "bit", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>(
            name: "IsIntakeDefault", table: "WorkflowDefinitions", type: "bit", nullable: false, defaultValue: false);
        migrationBuilder.CreateIndex(
            name: "IX_WorkflowDefinitions_OrganizationId", table: "WorkflowDefinitions",
            column: "OrganizationId", unique: true, filter: "[IsIntakeDefault] = 1");
        migrationBuilder.AddCheckConstraint(
            name: "CK_WorkflowDefinitions_IntakeDefault", table: "WorkflowDefinitions",
            sql: "[IsIntakeDefault] = 0 OR ([IsPublished] = 1 AND [IsActive] = 1)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_WorkflowDefinitions_IntakeDefault", table: "WorkflowDefinitions");
        migrationBuilder.DropIndex(name: "IX_WorkflowDefinitions_OrganizationId", table: "WorkflowDefinitions");
        migrationBuilder.DropColumn(name: "IsIntakeDefault", table: "WorkflowDefinitions");
        migrationBuilder.DropColumn(name: "IsPublished", table: "WorkflowDefinitions");
    }
}
