using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

[DbContext(typeof(ComplaintDbContext))]
[Migration("20261119170000_AddComplaintLifecycleManagement")]
public sealed partial class AddComplaintLifecycleManagement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Priority", table: "Complaints", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Normal");
        migrationBuilder.AddColumn<DateTime>(name: "ResolvedAt", table: "Complaints", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<int>(name: "ResolvedByUserId", table: "Complaints", type: "int", nullable: true);
        migrationBuilder.AddColumn<string>(name: "ResolutionSummary", table: "Complaints", type: "nvarchar(4000)", maxLength: 4000, nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "ClosedAt", table: "Complaints", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<int>(name: "ClosedByUserId", table: "Complaints", type: "int", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "LastReopenedAt", table: "Complaints", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<int>(name: "LastReopenedByUserId", table: "Complaints", type: "int", nullable: true);
        migrationBuilder.AddColumn<string>(name: "LifecycleStage", table: "WorkflowStates", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Active");
        migrationBuilder.AddCheckConstraint("CK_Complaints_Priority", "Complaints", "[Priority] IN ('Low', 'Normal', 'High', 'Urgent')");
        migrationBuilder.AddCheckConstraint("CK_WorkflowStates_LifecycleStage", "WorkflowStates", "[LifecycleStage] IN ('Active', 'Resolved', 'Closed')");

        migrationBuilder.AddForeignKey("FK_Complaints_Users_ResolvedByUserId", "Complaints", "ResolvedByUserId", "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey("FK_Complaints_Users_ClosedByUserId", "Complaints", "ClosedByUserId", "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey("FK_Complaints_Users_LastReopenedByUserId", "Complaints", "LastReopenedByUserId", "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.CreateIndex("IX_Complaints_ResolvedByUserId", "Complaints", "ResolvedByUserId");
        migrationBuilder.CreateIndex("IX_Complaints_ClosedByUserId", "Complaints", "ClosedByUserId");
        migrationBuilder.CreateIndex("IX_Complaints_LastReopenedByUserId", "Complaints", "LastReopenedByUserId");

        migrationBuilder.CreateTable(name: "ComplaintLifecycleHistory", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            OrganizationId = table.Column<int>(type: "int", nullable: false),
            ComplaintId = table.Column<int>(type: "int", nullable: false),
            FromWorkflowStateId = table.Column<int>(type: "int", nullable: true),
            ToWorkflowStateId = table.Column<int>(type: "int", nullable: false),
            ActorUserId = table.Column<int>(type: "int", nullable: false),
            EventType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
            Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
            ResolutionSummary = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
            OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_ComplaintLifecycleHistory", x => x.Id);
            table.ForeignKey("FK_ComplaintLifecycleHistory_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_ComplaintLifecycleHistory_Complaints_ComplaintId", x => x.ComplaintId, "Complaints", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_ComplaintLifecycleHistory_WorkflowStates_FromWorkflowStateId", x => x.FromWorkflowStateId, "WorkflowStates", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_ComplaintLifecycleHistory_WorkflowStates_ToWorkflowStateId", x => x.ToWorkflowStateId, "WorkflowStates", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_ComplaintLifecycleHistory_Users_ActorUserId", x => x.ActorUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_ComplaintLifecycleHistory_ComplaintId_OccurredAt", "ComplaintLifecycleHistory", new[] { "ComplaintId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_ComplaintLifecycleHistory_OrganizationId", "ComplaintLifecycleHistory", "OrganizationId");
        migrationBuilder.CreateIndex("IX_ComplaintLifecycleHistory_FromWorkflowStateId", "ComplaintLifecycleHistory", "FromWorkflowStateId");
        migrationBuilder.CreateIndex("IX_ComplaintLifecycleHistory_ToWorkflowStateId", "ComplaintLifecycleHistory", "ToWorkflowStateId");
        migrationBuilder.CreateIndex("IX_ComplaintLifecycleHistory_ActorUserId", "ComplaintLifecycleHistory", "ActorUserId");

        migrationBuilder.CreateTable(name: "ComplaintPriorityHistory", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            OrganizationId = table.Column<int>(type: "int", nullable: false),
            ComplaintId = table.Column<int>(type: "int", nullable: false),
            PreviousPriority = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
            NewPriority = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
            ChangedByUserId = table.Column<int>(type: "int", nullable: false),
            Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
            OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_ComplaintPriorityHistory", x => x.Id);
            table.ForeignKey("FK_ComplaintPriorityHistory_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_ComplaintPriorityHistory_Complaints_ComplaintId", x => x.ComplaintId, "Complaints", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_ComplaintPriorityHistory_Users_ChangedByUserId", x => x.ChangedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_ComplaintPriorityHistory_ComplaintId_OccurredAt", "ComplaintPriorityHistory", new[] { "ComplaintId", "OccurredAt" });
        migrationBuilder.CreateIndex("IX_ComplaintPriorityHistory_OrganizationId", "ComplaintPriorityHistory", "OrganizationId");
        migrationBuilder.CreateIndex("IX_ComplaintPriorityHistory_ChangedByUserId", "ComplaintPriorityHistory", "ChangedByUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("ComplaintLifecycleHistory");
        migrationBuilder.DropTable("ComplaintPriorityHistory");
        migrationBuilder.DropForeignKey("FK_Complaints_Users_ResolvedByUserId", "Complaints");
        migrationBuilder.DropForeignKey("FK_Complaints_Users_ClosedByUserId", "Complaints");
        migrationBuilder.DropForeignKey("FK_Complaints_Users_LastReopenedByUserId", "Complaints");
        migrationBuilder.DropIndex("IX_Complaints_ResolvedByUserId", "Complaints");
        migrationBuilder.DropIndex("IX_Complaints_ClosedByUserId", "Complaints");
        migrationBuilder.DropIndex("IX_Complaints_LastReopenedByUserId", "Complaints");
        migrationBuilder.DropColumn("Priority", "Complaints");
        migrationBuilder.DropColumn("ResolvedAt", "Complaints");
        migrationBuilder.DropColumn("ResolvedByUserId", "Complaints");
        migrationBuilder.DropColumn("ResolutionSummary", "Complaints");
        migrationBuilder.DropColumn("ClosedAt", "Complaints");
        migrationBuilder.DropColumn("ClosedByUserId", "Complaints");
        migrationBuilder.DropColumn("LastReopenedAt", "Complaints");
        migrationBuilder.DropCheckConstraint("CK_Complaints_Priority", "Complaints");
        migrationBuilder.DropCheckConstraint("CK_WorkflowStates_LifecycleStage", "WorkflowStates");
        migrationBuilder.DropColumn("LastReopenedByUserId", "Complaints");
        migrationBuilder.DropColumn("LifecycleStage", "WorkflowStates");
    }
}
