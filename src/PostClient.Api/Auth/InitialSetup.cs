using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Auth;

public sealed record WelcomeCredentials(string Username, string Password);
public sealed record InitialSetupResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] WelcomeCredentials? Welcome);

public sealed class InitialSetup(UserRepository users, IPasswordHasher<UserAccount> hasher, IConfiguration config, IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("InitialAdminPassword.v1");

    public void Initialize()
    {
        if (users.GetByUsername("superadmin") is not null) return;
        var configured = config["Auth:InitialAdminPassword"];
        var password = string.IsNullOrWhiteSpace(configured)
            ? WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24)) : configured;
        var admin = new UserAccount
        {
            Id = IdGen.NewId(), Username = "superadmin", Role = "admin",
            TokenVersion = Guid.NewGuid().ToString("N"), CreatedAt = Clock.NowIso(),
        };
        admin.PasswordHash = hasher.HashPassword(admin, password);
        users.CreateInitialAdmin(admin, protector.CreateProtector(admin.Id).Protect(password));
    }

    public WelcomeCredentials? GetWelcome()
    {
        var admin = users.GetWelcomeAdmin();
        if (admin is null) return null;
        var protectedPassword = users.GetWelcomePassword();
        string? password;
        try
        {
            // Keep the original password across restarts, even if configuration is changed later.
            // Legacy pending welcomes have only a marker and can still use a matching configured password.
            password = protectedPassword is null ? config["Auth:InitialAdminPassword"]
                : protector.CreateProtector(admin.Id).Unprotect(protectedPassword);
        }
        catch (CryptographicException) { return null; }
        if (string.IsNullOrWhiteSpace(password) || hasher.VerifyHashedPassword(admin, admin.PasswordHash, password) == PasswordVerificationResult.Failed)
            return null;
        return new(admin.Username, password);
    }
}
