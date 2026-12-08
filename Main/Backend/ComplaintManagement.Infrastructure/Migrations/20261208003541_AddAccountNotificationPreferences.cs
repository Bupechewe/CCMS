using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ComplaintManagement.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddAccountNotificationPreferences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "OrganizationId",
            table: "UserNotificationPreferences",
            type: "int",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "int");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Account-level choices cannot exist in the older shape, so they are removed first.
        migrationBuilder.Sql("DELETE FROM [UserNotificationPreferences] WHERE [OrganizationId] IS NULL;");

        migrationBuilder.AlterColumn<int>(
            name: "OrganizationId",
            table: "UserNotificationPreferences",
            type: "int",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true);
    }
}
