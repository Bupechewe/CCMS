using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Api.Migrations;

public sealed partial class AddComplaintIntakeSettingsAndReferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AllowRegisteredSubmissions", table: "Organizations", type: "bit",
            nullable: false, defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "AllowGuestSubmissions", table: "Organizations", type: "bit",
            nullable: false, defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "PublicReference", table: "Complaints", type: "nvarchar(40)",
            maxLength: 40, nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Complaints_PublicReference", table: "Complaints",
            column: "PublicReference", unique: true,
            filter: "[PublicReference] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Complaints_PublicReference", table: "Complaints");
        migrationBuilder.DropColumn(name: "PublicReference", table: "Complaints");
        migrationBuilder.DropColumn(name: "AllowGuestSubmissions", table: "Organizations");
        migrationBuilder.DropColumn(name: "AllowRegisteredSubmissions", table: "Organizations");
    }
}
