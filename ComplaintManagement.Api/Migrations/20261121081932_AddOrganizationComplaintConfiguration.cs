using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationComplaintConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Complaints",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DepartmentId",
                table: "Complaints",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ComplaintCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplaintCategories", x => x.Id);
                    table.UniqueConstraint("AK_ComplaintCategories_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.ForeignKey(
                        name: "FK_ComplaintCategories_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationDepartments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDepartments", x => x.Id);
                    table.UniqueConstraint("AK_OrganizationDepartments_Id_OrganizationId", x => new { x.Id, x.OrganizationId });
                    table.ForeignKey(
                        name: "FK_OrganizationDepartments_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_CategoryId_OrganizationId",
                table: "Complaints",
                columns: new[] { "CategoryId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_DepartmentId_OrganizationId",
                table: "Complaints",
                columns: new[] { "DepartmentId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplaintCategories_OrganizationId_Code",
                table: "ComplaintCategories",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationDepartments_OrganizationId_Code",
                table: "OrganizationDepartments",
                columns: new[] { "OrganizationId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Complaints_ComplaintCategories_CategoryId_OrganizationId",
                table: "Complaints",
                columns: new[] { "CategoryId", "OrganizationId" },
                principalTable: "ComplaintCategories",
                principalColumns: new[] { "Id", "OrganizationId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Complaints_OrganizationDepartments_DepartmentId_OrganizationId",
                table: "Complaints",
                columns: new[] { "DepartmentId", "OrganizationId" },
                principalTable: "OrganizationDepartments",
                principalColumns: new[] { "Id", "OrganizationId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Complaints_ComplaintCategories_CategoryId_OrganizationId",
                table: "Complaints");

            migrationBuilder.DropForeignKey(
                name: "FK_Complaints_OrganizationDepartments_DepartmentId_OrganizationId",
                table: "Complaints");

            migrationBuilder.DropTable(
                name: "ComplaintCategories");

            migrationBuilder.DropTable(
                name: "OrganizationDepartments");

            migrationBuilder.DropIndex(
                name: "IX_Complaints_CategoryId_OrganizationId",
                table: "Complaints");

            migrationBuilder.DropIndex(
                name: "IX_Complaints_DepartmentId_OrganizationId",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "Complaints");
        }
    }
}
