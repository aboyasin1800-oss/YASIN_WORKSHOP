using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed class XUserNameAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly YasinWorkshopDbContext _dbContext;

    public XUserNameAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        YasinWorkshopDbContext dbContext)
        : base(options, logger, encoder)
    {
        _dbContext = dbContext;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(authorization)
            || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = authorization["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return AuthenticateResult.Fail("The bearer session token is missing.");
        }

        var tokenHash = UserSecurityService.HashSessionToken(token);
        var now = DateTime.UtcNow;
        var session = await _dbContext.AuthSessions
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash);

        if (session is null
            || session.RevokedAt.HasValue
            || session.ExpiresAt <= now
            || !session.User.IsActive)
        {
            return AuthenticateResult.Fail("Unknown, inactive, disabled, or expired session.");
        }

        var isOwner = string.Equals(session.User.UserName, "yasin", StringComparison.OrdinalIgnoreCase);
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, session.User.UserName),
            new Claim(ClaimTypes.NameIdentifier, session.User.Id.ToString()),
            new Claim("user_name", session.User.UserName),
            new Claim("session_id", session.Id.ToString()),
            new Claim("is_owner", isOwner ? "true" : "false")
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }
}
