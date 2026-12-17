using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("configured-<&>-password", "configured-<&>-password")]
    public async Task WelcomeShowsActualInitialCredentials_AndClosesOnlyOnSuccessfulAdminLogin(string? configured, string? expected)
    {
        using var app = new AuthApp { InitialPassword = configured };
        using var client = app.CreateClient();
        var welcome = await Setup(client);
        Assert.Equal("superadmin", welcome.GetProperty("username").GetString());
        var actual = welcome.GetProperty("password").GetString()!;
        if (expected is null) Assert.Matches("^[A-Za-z0-9_-]{32}$", actual);
        else Assert.Equal(expected, actual);
        expected = actual;
        Assert.Equal(expected, (await Setup(client)).GetProperty("password").GetString());

        // No plaintext bootstrap credentials are persisted in the settings table.
        using (var db = app.Services.GetRequiredService<Database>().CreateDbContext())
        {
            Assert.DoesNotContain(expected, db.AuthSettings.Select(s => s.Value).ToList());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "incorrect" })).StatusCode);
        var users = app.Services.GetRequiredService<UserRepository>();
        var ordinary = Account("ordinary");
        users.Create(ordinary);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { username = ordinary.Username, password = "ordinary-password" })).StatusCode);
        Assert.Equal(JsonValueKind.Object, (await Setup(client)).ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { username = "SUPERADMIN", password = expected })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
        using (var db = app.Services.GetRequiredService<Database>().CreateDbContext())
        {
            Assert.False(db.AuthSettings.Any(s => s.Key.StartsWith("initial_admin_")));
        }
        using var anotherVisitor = app.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(anotherVisitor)).ValueKind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("initial-password")]
    public async Task PendingWelcomeSurvivesRestart_AndCompletionIsSharedAcrossProcessesAndRestarts(string? configured)
    {
        using var first = new AuthApp { InitialPassword = configured };
        using var firstClient = first.CreateClient();
        var password = (await Setup(firstClient)).GetProperty("password").GetString();
        using (var second = new AuthApp { ExistingDb = first.DbFile, InitialPassword = configured })
        using (var secondClient = second.CreateClient())
        {
            Assert.Equal(password, (await Setup(secondClient)).GetProperty("password").GetString());
            Assert.Equal(HttpStatusCode.OK, (await secondClient.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password })).StatusCode);
            Assert.Equal(JsonValueKind.Null, (await Setup(firstClient)).ValueKind);
        }
        using var restarted = new AuthApp { ExistingDb = first.DbFile, InitialPassword = configured };
        using var restartedClient = restarted.CreateClient();
        Assert.Equal(JsonValueKind.Null, (await Setup(restartedClient)).ValueKind);
    }

    [Fact]
    public async Task ConfigurationChangesKeepOriginalPassword_AndCredentialChangesHideWelcome()
    {
        using var first = new AuthApp { InitialPassword = "original-password" };
        using var client = first.CreateClient();
        Assert.Equal(JsonValueKind.Object, (await Setup(client)).ValueKind);
        using var changedConfig = new AuthApp { ExistingDb = first.DbFile, InitialPassword = "other-password" };
        using var otherClient = changedConfig.CreateClient();
        Assert.Equal("original-password", (await Setup(otherClient)).GetProperty("password").GetString());

        var users = first.Services.GetRequiredService<UserRepository>();
        var admin = users.GetByUsername("superadmin")!;
        admin.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(admin, "changed-password");
        users.Update(admin);
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
    }

    [Fact]
    public async Task RandomPasswordsDifferBetweenDatabases_AndSurviveFullRestartWithoutBeingResetByConfiguration()
    {
        string database;
        string password;
        using (var first = new AuthApp())
        using (var client = first.CreateClient())
        {
            database = first.DbFile;
            password = (await Setup(client)).GetProperty("password").GetString()!;
        }
        using (var independent = new AuthApp())
        using (var client = independent.CreateClient())
            Assert.NotEqual(password, (await Setup(client)).GetProperty("password").GetString());

        using var restarted = new AuthApp { ExistingDb = database, InitialPassword = "new-config-must-not-reset-account" };
        using var restartedClient = restarted.CreateClient();
        Assert.Equal(password, (await Setup(restartedClient)).GetProperty("password").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await restartedClient.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "superadmin@" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await restartedClient.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Setup(restartedClient)).ValueKind);
    }

    [Fact]
    public async Task DamagedEncryptedWelcomeIsNeverReturnedAsCredentials()
    {
        using var app = new AuthApp();
        using var client = app.CreateClient();
        var welcome = await Setup(client);
        using (var db = app.Services.GetRequiredService<Database>().CreateDbContext())
        {
            Assert.Equal(1, db.AuthSettings.Where(s => s.Key == "initial_admin_password")
                .ExecuteUpdate(update => update.SetProperty(s => s.Value, "invalid-ciphertext")));
        }
        Assert.Equal(JsonValueKind.Null, (await Setup(client)).ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = "superadmin", password = welcome.GetProperty("password").GetString(),
        })).StatusCode);
    }

    [Fact]
    public async Task ExistingAccountsWithoutWelcomeMarkerNeverReopenWelcome()
    {
        using var app = new AuthApp();
        var db = new Database(app.DbFile);
        db.Initialize();
        var admin = Account("superadmin", "existing-password", "admin");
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
