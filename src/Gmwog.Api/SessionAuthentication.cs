using Gmwog.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace Gmwog.Api;

public sealed class SessionAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    MarketDatabase database) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());
        var token = header[7..];
        if (token.Length != 64 || !token.All(Uri.IsHexDigit))
            return Task.FromResult(AuthenticateResult.Fail("Недействительный токен."));

        using var connection = database.Open();
        var user = connection.Query("""
            SELECT u.id, u.login, u.role FROM dbo.users u JOIN dbo.sessions s ON s.user_id = u.id
            WHERE s.token_hash = @token AND s.expires_at > @now
            """, row => new[] { row.GetInt64(0).ToString(), row.GetString(1), row.GetString(2) },
            null, ("@token", MarketStore.HashToken(token)), ("@now", MarketStore.Now())).SingleOrDefault();
        if (user is null)
            return Task.FromResult(AuthenticateResult.Fail("Сессия истекла или завершена."));

        var identity = new ClaimsIdentity([
            new(ClaimTypes.NameIdentifier, user[0]), new(ClaimTypes.Name, user[1]),
            new(ClaimTypes.Role, user[2])
        ], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
