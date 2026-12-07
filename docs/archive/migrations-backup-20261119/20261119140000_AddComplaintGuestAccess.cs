using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations;

public sealed partial class AddComplaintGuestAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ComplaintGuestAccesses",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                ComplaintId = table.Column<int>(type: "int", nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplaintGuestAccesses", x => x.Id);
                table.ForeignKey("FK_ComplaintGuestAccesses_Complaints_ComplaintId", x => x.ComplaintId, "Complaints", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex(name: "IX_ComplaintGuestAccesses_ComplaintId", table: "ComplaintGuestAccesses", column: "ComplaintId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_ComplaintGuestAccesses_TokenHash", table: "ComplaintGuestAccesses", column: "TokenHash", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "ComplaintGuestAccesses");
}
