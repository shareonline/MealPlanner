using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using MealPlanner.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.WebApi.Hosting;

public sealed class TokenOptions : AuthenticationSchemeOptions
{
    public string Admin { get; set; } = "";
    public string? Reader { get; set; }
}

public sealed class HouseholdAuthentication(IOptionsMonitor<TokenOptions> options, ILoggerFactory logger, UrlEncoder encoder, PlannerDbContext db)
    : AuthenticationHandler<TokenOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header) ||
            !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(header.Parameter))
            return AuthenticateResult.NoResult();
        var digest = Digest(header.Parameter);
        string? role = CryptographicOperations.FixedTimeEquals(digest, Digest(Options.Admin)) ? "Admin" :
            Options.Reader is not null && CryptographicOperations.FixedTimeEquals(digest, Digest(Options.Reader)) ? "Reader" : null;
        if (Request.Headers.TryGetValue("X-MealPlanner-User", out var principal))
        {
            if (role is not ("Admin" or "Reader") || !Guid.TryParse(principal.ToString(), out var id))
                return AuthenticateResult.Fail("Invalid delegated identity.");
            if (role == "Admin")
                role = await db.KitchenMembers.Where(m => m.Id == id).Select(m => m.Role).SingleOrDefaultAsync(Context.RequestAborted) ?? "Reader";
        }
        else if (role is null)
        {
            var hash = Convert.ToHexString(digest);
            role = await db.KitchenMembers.Where(m => m.TokenHash == hash).Select(m => m.Role).SingleOrDefaultAsync(Context.RequestAborted);
        }
        if (role is null) return AuthenticateResult.Fail("Invalid token.");
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, role), new Claim(ClaimTypes.Role, role)], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        await base.HandleChallengeAsync(properties);
    }

    private static byte[] Digest(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
