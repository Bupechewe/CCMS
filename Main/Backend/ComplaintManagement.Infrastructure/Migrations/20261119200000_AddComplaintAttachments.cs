using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

public partial class AddComplaintAttachments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_Complaints_Id_OrganizationId",
            table: "Complaints",
            columns: new[] { "Id", "OrganizationId" });

        migrationBuilder.CreateTable(
            name: "ComplaintAttachments",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                ComplaintId = table.Column<int>(type: "int", nullable: false),
                UploadedByUserId = table.Column<int>(type: "int", nullable: true),
                DeletedByUserId = table.Column<int>(type: "int", nullable: true),
                StorageKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                Sha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Visibility = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Public"),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                DeletionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                PurgedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplaintAttachments", x => x.Id);
                table.CheckConstraint("CK_ComplaintAttachments_Visibility", "[Visibility] IN ('Public', 'Internal')");
                table.CheckConstraint("CK_ComplaintAttachments_ContentType", "[ContentType] IN ('application/pdf', 'image/png', 'image/jpeg', 'text/plain; charset=utf-8')");
                table.CheckConstraint("CK_ComplaintAttachments_SizeBytes", "[SizeBytes] > 0 AND [SizeBytes] <= 10485760");
                table.ForeignKey("FK_ComplaintAttachments_Complaints_ComplaintId_OrganizationId", x => new { x.ComplaintId, x.OrganizationId }, "Complaints", new[] { "Id", "OrganizationId" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAttachments_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAttachments_Users_DeletedByUserId", x => x.DeletedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintAttachments_Users_UploadedByUserId", x => x.UploadedByUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_DeletedByUserId", table: "ComplaintAttachments", column: "DeletedByUserId");
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_UploadedByUserId", table: "ComplaintAttachments", column: "UploadedByUserId");
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_OrganizationId", table: "ComplaintAttachments", column: "OrganizationId");
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_StorageKey", table: "ComplaintAttachments", column: "StorageKey", unique: true, filter: "[StorageKey] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_ComplaintId_CreatedAt_Id", table: "ComplaintAttachments", columns: new[] { "ComplaintId", "CreatedAt", "Id" });
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_ComplaintId_OrganizationId", table: "ComplaintAttachments", columns: new[] { "ComplaintId", "OrganizationId" });
        migrationBuilder.CreateIndex(name: "IX_ComplaintAttachments_DeletedAt_PurgedAt", table: "ComplaintAttachments", columns: new[] { "DeletedAt", "PurgedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ComplaintAttachments");
        migrationBuilder.DropUniqueConstraint(name: "AK_Complaints_Id_OrganizationId", table: "Complaints");
    }
}
