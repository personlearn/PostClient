using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Tests;

public sealed class InitialSetupTests
{
    private static async Task<JsonElement> Setup(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/setup");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("welcome");
    }

    [Theory]
    [InlineData(null, "superadmin@")]
    [InlineData("", "superadmin@")]
    [InlineData("   ", "superadmin@")]
    [InlineData("configured-<&>-password", "configured-<&>-password")]
    public async Task WelcomeShowsActualInitialCredentials_AndClosesOnlyOnSuccessfulAdminLogin(string? configured, string expected)
    {
        using var app = new AuthApp { InitialPassword = configured };
        using var client = app.CreateClient();
        var welcome = await Setup(client);
        Assert.Equal("superadmin", welcome.GetProperty("username").GetString());
        Assert.Equal(expected, welcome.GetProperty("password").GetString());

        // No plaintext bootstrap credentials are persisted in the settings table.
        using (var conn = app.Services.GetRequiredService<Database>().Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT value FROM auth_settings";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) Assert.NotEqual(expected, reader.GetString(0));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "incorrect" })).StatusCode);
        var users = app.Services.GetRequiredService<UserRepository>();
        var ordinary = Account("ordinary");
        users.Create(ordinary);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { username = ordinary.Username, password = "ordinary-password" })).StatusCode);
        Assert.Equal(JsonValueKind.Object, (await Setup(client)).ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { username = "SUPERADMIN", password = expected })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
        using var anotherVisitor = app.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(anotherVisitor)).ValueKind);
    }

    [Fact]
    public async Task PendingWelcomeSurvivesRestart_AndCompletionIsSharedAcrossProcessesAndRestarts()
    {
        using var first = new AuthApp { InitialPassword = "initial-password" };
        using var firstClient = first.CreateClient();
        Assert.Equal("initial-password", (await Setup(firstClient)).GetProperty("password").GetString());
        using (var second = new AuthApp { ExistingDb = first.DbFile, InitialPassword = "initial-password" })
        using (var secondClient = second.CreateClient())
        {
            Assert.Equal(JsonValueKind.Object, (await Setup(secondClient)).ValueKind);
            Assert.Equal(HttpStatusCode.OK, (await secondClient.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "initial-password" })).StatusCode);
            Assert.Equal(JsonValueKind.Null, (await Setup(firstClient)).ValueKind);
        }
        using var restarted = new AuthApp { ExistingDb = first.DbFile, InitialPassword = "initial-password" };
        using var restartedClient = restarted.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(restartedClient)).ValueKind);
    }

    [Fact]
    public async Task ChangedConfigurationOrCredentialsNeverDiscloseStalePasswords()
    {
        using var first = new AuthApp { InitialPassword = "original-password" };
        using var client = first.CreateClient();
        Assert.Equal(JsonValueKind.Object, (await Setup(client)).ValueKind);
        using var changedConfig = new AuthApp { ExistingDb = first.DbFile, InitialPassword = "other-password" };
        using var otherClient = changedConfig.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(otherClient)).ValueKind);

        var users = first.Services.GetRequiredService<UserRepository>();
        var admin = users.GetByUsername("superadmin")!;
        admin.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(admin, "changed-password");
        users.Update(admin);
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
    }

    [Fact]
    public async Task ExistingAccountsWithoutWelcomeMarkerNeverReopenWelcome()
    {
        using var app = new AuthApp();
        var db = new Database(app.DbFile);
        db.Initialize();
        var admin = Account("superadmin", "superadmin@", "admin");
        new UserRepository(db).Create(admin);
        using var client = app.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
    }

    private static UserAccount Account(string username, string password = "ordinary-password", string role = "user")
    {
        var user = new UserAccount
        {
            Id = IdGen.NewId(), Username = username, Role = role,
            TokenVersion = Guid.NewGuid().ToString("N"), CreatedAt = Clock.NowIso(),
        };
        user.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(user, password);
        return user;
    }
}
