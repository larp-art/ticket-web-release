using LarpArt.Localization;
using Microsoft.AspNetCore.Identity;

namespace LarpArt.Api.Services;

/// <summary>
/// Fehlermeldungen von ASP.NET Identity (Passwortregeln, vergebene Adresse, ungültiger Link …) aus den Textdateien
/// (auth.identity.*) in der Sprache des Aufrufs, statt der englischen Standardtexte.
/// </summary>
public class LocalizedIdentityErrors : IdentityErrorDescriber
{
    static IdentityError Error(string code, params ReadOnlySpan<(string Name, object? Value)> args) =>
        new() { Code = code, Description = L.T("auth.identity." + char.ToLowerInvariant(code[0]) + code[1..], args) };

    public override IdentityError DefaultError() => Error(nameof(DefaultError));
    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure));
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch));
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken));
    public override IdentityError RecoveryCodeRedemptionFailed() => Error(nameof(RecoveryCodeRedemptionFailed));
    public override IdentityError LoginAlreadyAssociated() => Error(nameof(LoginAlreadyAssociated));
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), ("name", userName));
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), ("email", email));
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), ("name", userName));
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), ("email", email));
    public override IdentityError InvalidRoleName(string? role) => Error(nameof(InvalidRoleName), ("role", role));
    public override IdentityError DuplicateRoleName(string role) => Error(nameof(DuplicateRoleName), ("role", role));
    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword));
    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled));
    public override IdentityError UserAlreadyInRole(string role) => Error(nameof(UserAlreadyInRole), ("role", role));
    public override IdentityError UserNotInRole(string role) => Error(nameof(UserNotInRole), ("role", role));
    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), ("length", length));
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), ("count", uniqueChars));
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric));
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit));
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower));
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper));
}
