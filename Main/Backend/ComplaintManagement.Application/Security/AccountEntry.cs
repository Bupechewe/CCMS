using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace ComplaintManagement.Application.Security;

public enum UnconfirmedSignIn { WrongPassword, VerificationRequired, LockedOut }

/// <summary>Registration and sign-in checks that must not disclose whether an account exists.</summary>
public static class AccountEntry
{
    /// <summary>Does the same password-hashing work as a real check, to narrow response-time differences.</summary>
    public static void SpendPasswordHashingTime(UserManager<User> userManager, string password) =>
        userManager.PasswordHasher.HashPassword(new User(), password);

    /// <summary>
    /// Identity reports "not allowed" for an unverified account before it looks at the password.
    /// Here the password is checked first, so only its holder learns anything about the account.
    /// </summary>
    public static async Task<UnconfirmedSignIn> CheckUnconfirmedAsync(
        UserManager<User> userManager, User user, string password)
    {
        var lockedOut = await userManager.IsLockedOutAsync(user);
        if (!await userManager.CheckPasswordAsync(user, password))
        {
            if (!lockedOut)
                await userManager.AccessFailedAsync(user);
            return UnconfirmedSignIn.WrongPassword;
        }

        return lockedOut ? UnconfirmedSignIn.LockedOut : UnconfirmedSignIn.VerificationRequired;
    }

    /// <summary>Runs the password rules on their own, so new and existing addresses fail the same way.</summary>
    public static async Task<bool> MeetsPasswordPolicyAsync(
        UserManager<User> userManager, User user, string password)
    {
        foreach (var validator in userManager.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(userManager, user, password)).Succeeded)
                return false;
        }

        return true;
    }
}
