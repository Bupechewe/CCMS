using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace ComplaintManagement.Tests;

// Tests run against a throwaway SQL Server in Docker by default. Setting the
// CCMS_TEST_SQLSERVER environment variable to a server connection string (for example
// Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true, or just .\SQLEXPRESS) runs them on
// that server instead. Each test then gets its own database named Complaint(Tests|Migrations)_<32 hex>,
// and only databases with that exact shape that this run created are ever dropped.
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string ExternalServerVariable = "CCMS_TEST_SQLSERVER";

    private static readonly Regex OwnedName =
        new("^Complaint(Tests|Migrations)_[0-9a-f]{32}$", RegexOptions.CultureInvariant);

    private readonly string? _external =
        Environment.GetEnvironmentVariable(ExternalServerVariable) is { } value && !string.IsNullOrWhiteSpace(value)
            ? NormalizeServerSetting(value)
            : null;
    private MsSqlContainer? _container;
    private readonly System.Collections.Concurrent.ConcurrentBag<string> _created = new();

    public bool UsesExternalServer => _external is not null;

    // Accepts a full connection string, or just a server name such as .\SQLEXPRESS, which then
    // uses Windows sign-in. Anything that is not a usable setting fails with a plain explanation
    // instead of a failure inside every test.
    public static string NormalizeServerSetting(string setting)
    {
        var trimmed = setting.Trim();
        var connectionString = trimmed.Contains('=')
            ? trimmed
            : $"Server={trimmed};Integrated Security=true;TrustServerCertificate=true";
        try
        {
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource.StartsWith('<'))
                throw new ArgumentException("No server name.");
            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException(
                $"{ExternalServerVariable} must be a SQL Server name such as .\\SQLEXPRESS or a full connection string such as " +
                "Server=.\\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true. " +
                $"To use Docker instead, remove the variable (PowerShell: Remove-Item Env:{ExternalServerVariable}).");
        }
    }

    public string GetConnectionString() => _external ?? _container!.GetConnectionString();

    // Only names this fixture generates may be dropped; the real application database never matches.
    public static bool IsOwnedDatabaseName(string name) => OwnedName.IsMatch(name);

    public string NewDatabaseName(string kind)
    {
        var name = $"Complaint{kind}_{Guid.NewGuid():N}";
        if (!IsOwnedDatabaseName(name))
            throw new ArgumentException($"Unsupported test database kind '{kind}'.", nameof(kind));
        _created.Add(name);
        return name;
    }

    public string ConnectionStringFor(string databaseName) =>
        new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(GetConnectionString())
        {
            InitialCatalog = databaseName
        }.ConnectionString;

    public async Task DropAsync(string databaseName)
    {
        // The Docker container is discarded as a whole, so only an external server needs cleaning.
        if (!UsesExternalServer || !IsOwnedDatabaseName(databaseName)) return;

        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(GetConnectionString())
        {
            InitialCatalog = "master"
        };
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText =
            $"IF DB_ID(N'{databaseName}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{databaseName}]; END";
        await command.ExecuteNonQueryAsync();
    }

    public Task InitializeAsync()
    {
        if (_external is not null) return Task.CompletedTask;

        _container = new MsSqlBuilder("ccms-sqlserver-test:2022-stable")
            .WithPassword("Test_only_Password!2026")
            .Build();
        return _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        // Anything a test did not already drop (for example after a failed test).
        foreach (var name in _created)
        {
            try { await DropAsync(name); } catch { /* leave it; the next run uses new names */ }
        }
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}
