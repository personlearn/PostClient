using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Auth;

public sealed class JwtTokens
{
    private readonly SigningCredentials _credentials;
    private readonly int _hours;
    public TokenValidationParameters Validation { get; }

    public JwtTokens(IConfiguration config, UserRepository users)
    {
        var key = config["Auth:JwtSigningKey"];
        if (string.IsNullOrWhiteSpace(key))
            key = users.GetOrCreateSigningKey(Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
        if (Encoding.UTF8.GetByteCount(key) < 32)
            throw new InvalidOperationException("Auth:JwtSigningKey 至少需要 32 字节；留空则自动生成并持久化到数据库。");
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        _credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        _hours = Math.Clamp(config.GetValue("Auth:TokenLifetimeHours", 8), 1, 168);
        Validation = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true, IssuerSigningKey = signingKey,
            ValidateIssuer = true, ValidIssuer = "PostClient",
            ValidateAudience = true, ValidAudience = "PostClient",
            ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(15),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "name", RoleClaimType = "role",
        };
    }

    public object Issue(UserAccount user)
    {
        var now = DateTime.UtcNow;
        var expires = now.AddHours(_hours);
        var token = new JwtSecurityToken("PostClient", "PostClient",
        [
            new("sub", user.Id), new("name", user.Username), new("role", user.Role),
            new("token_version", user.TokenVersion), new("jti", Guid.NewGuid().ToString("N")),
        ], now, expires, _credentials);
        return new { token = new JwtSecurityTokenHandler().WriteToken(token), expiresAt = expires, user };
    }

    public ClaimsPrincipal? Validate(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            return new JwtSecurityTokenHandler { MapInboundClaims = false }
                .ValidateToken(token, Validation, out _);
        }
        catch (SecurityTokenException) { return null; }
        catch (ArgumentException) { return null; }
    }
}
