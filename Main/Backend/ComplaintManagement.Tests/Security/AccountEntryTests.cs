using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ComplaintManagement.Tests.Security;

public sealed class AccountEntryTests
{
    private const string Password = "CorrectAccess!2026";

    [Fact]
    public async Task Unconfirmed_WrongPassword_RevealsNothing_And_CountsTheFailure()
    {
        var (manager, user) = await CreateAsync();

        var result = await AccountEntry.CheckUnconfirmedAsync(manager, user, "WrongAccess!2026");

        Assert.Equal(UnconfirmedSignIn.WrongPassword, result);
        Assert.Equal(1, user.AccessFailedCount);
    }

    [Fact]
    public async Task Unconfirmed_CorrectPassword_AsksForVerification()
    {
        var (manager, user) = await CreateAsync();

        Assert.Equal(UnconfirmedSignIn.VerificationRequired,
            await AccountEntry.CheckUnconfirmedAsync(manager, user, Password));
    }

    [Fact]
    public async Task Unconfirmed_LockedAccount_OnlyTellsThePasswordHolder()
    {
        var (manager, user) = await CreateAsync();
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(UnconfirmedSignIn.WrongPassword,
                await AccountEntry.CheckUnconfirmedAsync(manager, user, "WrongAccess!2026"));

        Assert.True(await manager.IsLockedOutAsync(user));
        Assert.Equal(UnconfirmedSignIn.WrongPassword,
            await AccountEntry.CheckUnconfirmedAsync(manager, user, "WrongAccess!2026"));
        Assert.Equal(UnconfirmedSignIn.LockedOut,
            await AccountEntry.CheckUnconfirmedAsync(manager, user, Password));
    }

    [Theory]
    [InlineData("FreshAccess!2026", true)]
    [InlineData("weakpassword123", false)]
    public async Task PasswordPolicy_IsCheckedWithoutLookingAtTheEmail(string password, bool expected)
    {
        var (manager, user) = await CreateAsync();

        Assert.Equal(expected, await AccountEntry.MeetsPasswordPolicyAsync(manager, user, password));
    }

    private static async Task<(UserManager<User>, User)> CreateAsync()
    {
        var options = new IdentityOptions();
        options.Password.RequiredLength = 12;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;
        var manager = new UserManager<User>(new MemoryUserStore(), Options.Create(options),
            new PasswordHasher<User>(), [], [new PasswordValidator<User>()],
            new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            new ServiceCollection().AddSingleton(TimeProvider.System).BuildServiceProvider(),
            NullLogger<UserManager<User>>.Instance);
        var user = new User { Id = 1, UserName = "person@example.invalid", Email = "person@example.invalid" };
        Assert.True((await manager.CreateAsync(user, Password)).Succeeded);
        return (manager, user);
    }

    private sealed class MemoryUserStore : IUserPasswordStore<User>, IUserLockoutStore<User>
    {
        private static Task<IdentityResult> Ok() => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> CreateAsync(User user, CancellationToken ct) => Ok();
        public Task<IdentityResult> UpdateAsync(User user, CancellationToken ct) => Ok();
        public Task<IdentityResult> DeleteAsync(User user, CancellationToken ct) => Ok();
        public Task<User?> FindByIdAsync(string userId, CancellationToken ct) => Task.FromResult<User?>(null);
        public Task<User?> FindByNameAsync(string name, CancellationToken ct) => Task.FromResult<User?>(null);
        public Task<string> GetUserIdAsync(User user, CancellationToken ct) => Task.FromResult(user.Id.ToString());
        public Task<string?> GetUserNameAsync(User user, CancellationToken ct) => Task.FromResult(user.UserName);
        public Task<string?> GetNormalizedUserNameAsync(User user, CancellationToken ct) => Task.FromResult(user.NormalizedUserName);
        public Task SetUserNameAsync(User user, string? value, CancellationToken ct) { user.UserName = value; return Task.CompletedTask; }
        public Task SetNormalizedUserNameAsync(User user, string? value, CancellationToken ct) { user.NormalizedUserName = value; return Task.CompletedTask; }
        public Task SetPasswordHashAsync(User user, string? hash, CancellationToken ct) { user.PasswordHash = hash; return Task.CompletedTask; }
        public Task<string?> GetPasswordHashAsync(User user, CancellationToken ct) => Task.FromResult(user.PasswordHash);
        public Task<bool> HasPasswordAsync(User user, CancellationToken ct) => Task.FromResult(user.PasswordHash is not null);
        public Task<DateTimeOffset?> GetLockoutEndDateAsync(User user, CancellationToken ct) => Task.FromResult(user.LockoutEnd);
        public Task SetLockoutEndDateAsync(User user, DateTimeOffset? end, CancellationToken ct) { user.LockoutEnd = end; return Task.CompletedTask; }
        public Task<int> IncrementAccessFailedCountAsync(User user, CancellationToken ct) => Task.FromResult(++user.AccessFailedCount);
        public Task ResetAccessFailedCountAsync(User user, CancellationToken ct) { user.AccessFailedCount = 0; return Task.CompletedTask; }
        public Task<int> GetAccessFailedCountAsync(User user, CancellationToken ct) => Task.FromResult(user.AccessFailedCount);
        public Task<bool> GetLockoutEnabledAsync(User user, CancellationToken ct) => Task.FromResult(user.LockoutEnabled);
        public Task SetLockoutEnabledAsync(User user, bool enabled, CancellationToken ct) { user.LockoutEnabled = enabled; return Task.CompletedTask; }
        public void Dispose() { }
    }
}
