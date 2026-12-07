using Xunit;

namespace ComplaintManagement.Tests;

// Guards the only databases the test setup may drop on a developer's own SQL Server.
public sealed class SqlServerFixtureTests
{
    [Theory]
    [InlineData("ComplaintManagement")]
    [InlineData("ComplaintManagement_Dev")]
    [InlineData("ComplaintTests_")]
    [InlineData("ComplaintTests_abc")]
    [InlineData("ComplaintTests_0123456789abcdef0123456789abcdeF")]
    [InlineData("ComplaintTests_0123456789abcdef0123456789abcdef0")]
    [InlineData("master")]
    [InlineData("")]
    public void Only_Generated_Test_Database_Names_Are_Droppable(string name) =>
        Assert.False(SqlServerFixture.IsOwnedDatabaseName(name));

    [Theory]
    [InlineData("ComplaintTests_0123456789abcdef0123456789abcdef")]
    [InlineData("ComplaintMigrations_0123456789abcdef0123456789abcdef")]
    public void Generated_Test_Database_Names_Are_Droppable(string name) =>
        Assert.True(SqlServerFixture.IsOwnedDatabaseName(name));

    [Fact]
    public async Task Generated_Names_Always_Match_The_Guard_And_Drop_Is_A_NoOp_Without_An_External_Server()
    {
        if (Environment.GetEnvironmentVariable(SqlServerFixture.ExternalServerVariable) is { Length: > 0 }) return;
        var fixture = new SqlServerFixture();
        Assert.True(SqlServerFixture.IsOwnedDatabaseName(fixture.NewDatabaseName("Tests")));
        Assert.True(SqlServerFixture.IsOwnedDatabaseName(fixture.NewDatabaseName("Migrations")));
        Assert.Throws<ArgumentException>(() => fixture.NewDatabaseName("Management"));
        await fixture.DropAsync("ComplaintManagement");
    }

    [Theory]
    [InlineData(@".\SQLEXPRESS")]
    [InlineData(@"localhost\SQLEXPRESS")]
    [InlineData(@"Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true")]
    public void Server_Setting_Accepts_A_Server_Name_Or_A_Connection_String(string setting)
    {
        var normalized = SqlServerFixture.NormalizeServerSetting(setting);
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(normalized);
        Assert.Equal(@".\SQLEXPRESS".Replace(".", builder.DataSource.StartsWith('.') ? "." : "localhost"), builder.DataSource);
        Assert.True(builder.IntegratedSecurity);
        Assert.True(builder.TrustServerCertificate);
    }

    [Theory]
    [InlineData("<your server connection string>")]
    [InlineData("Server=;Integrated Security=true")]
    [InlineData("Server=a;;;=b")]
    public void Server_Setting_Rejects_Placeholders_And_Garbage_With_A_Clear_Message(string setting)
    {
        var error = Assert.Throws<InvalidOperationException>(() => SqlServerFixture.NormalizeServerSetting(setting));
        Assert.Contains("CCMS_TEST_SQLSERVER", error.Message);
        Assert.Contains("Remove-Item", error.Message);
    }
}
