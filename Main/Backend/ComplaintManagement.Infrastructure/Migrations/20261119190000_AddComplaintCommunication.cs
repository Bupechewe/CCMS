using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

public partial class AddComplaintCommunication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ComplaintMessages",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                OrganizationId = table.Column<int>(type: "int", nullable: false),
                ComplaintId = table.Column<int>(type: "int", nullable: false),
                AuthorUserId = table.Column<int>(type: "int", nullable: true),
                GuestAuthorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                MessageType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Body = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplaintMessages", x => x.Id);
                table.CheckConstraint("CK_ComplaintMessages_MessageType", "[MessageType] IN ('PublicReply', 'InternalNote', 'ComplainantResponse')");
                table.CheckConstraint("CK_ComplaintMessages_BodyLength", "DATALENGTH([Body]) <= 10000");
                table.ForeignKey("FK_ComplaintMessages_Complaints_ComplaintId", x => x.ComplaintId, "Complaints", "Id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_ComplaintMessages_Organizations_OrganizationId", x => x.OrganizationId, "Organizations", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_ComplaintMessages_Users_AuthorUserId", x => x.AuthorUserId, "Users", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_ComplaintMessages_ComplaintId_CreatedAt_Id", table: "ComplaintMessages", columns: new[] { "ComplaintId", "CreatedAt", "Id" });
        migrationBuilder.CreateIndex(name: "IX_ComplaintMessages_OrganizationId", table: "ComplaintMessages", column: "OrganizationId");
        migrationBuilder.CreateIndex(name: "IX_ComplaintMessages_AuthorUserId", table: "ComplaintMessages", column: "AuthorUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "ComplaintMessages");
}
