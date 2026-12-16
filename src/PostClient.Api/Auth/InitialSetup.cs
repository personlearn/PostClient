using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Auth;

public sealed record WelcomeCredentials(string Username, string Password);
public sealed record InitialSetupResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] WelcomeCredentials? Welcome);

public sealed class InitialSetup(UserRepository users, IPasswordHasher<UserAccount> hasher, IConfiguration config)
{
    private readonly string password = string.IsNullOrWhiteSpace(config["Auth:InitialAdminPassword"])
        ? "superadmin@" : config["Auth:InitialAdminPassword"]!;

    public void Initialize()
    {
        if (users.GetByUsername("superadmin") is not null) return;
        var admin = new UserAccount
        {
            Id = IdGen.NewId(), Username = "superadmin", Role = "admin",
            TokenVersion = Guid.NewGuid().ToString("N"), CreatedAt = Clock.NowIso(),
        };
        admin.PasswordHash = hasher.HashPassword(admin, password);
        users.CreateInitialAdmin(admin);
    }

    public WelcomeCredentials? GetWelcome()
    {
        var admin = users.GetWelcomeAdmin();
        // After a configuration or credential change, never disclose a stale initialization password.
        if (admin is null || hasher.VerifyHashedPassword(admin, admin.PasswordHash, password) == PasswordVerificationResult.Failed)
            return null;
        return new(admin.Username, password);
    }
}
