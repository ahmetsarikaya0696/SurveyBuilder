using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Survey.Api;

internal sealed record BasicAccount(Guid ApplicationId, string Subject, string Permission, byte[] KeyHash)
{
    public static Dictionary<string, BasicAccount> Load(IConfiguration config)
    {
        var accounts = new Dictionary<string, BasicAccount>(StringComparer.Ordinal);
        var identities = new HashSet<(Guid, string)>();
        foreach (var entry in config.GetSection("Authentication:Accounts").GetChildren())
        {
            var name = entry["Username"];
            var subject = entry["Subject"];
            var permission = entry["Permission"];
            var hash = Convert.FromHexString(entry["KeyHash"] ?? "");
            if (string.IsNullOrWhiteSpace(name) || name.Contains(':') || name != name.Trim() ||
                !Guid.TryParse(entry["ApplicationId"], out var app) || app == Guid.Empty ||
                string.IsNullOrWhiteSpace(subject) || subject.Length > 200 || subject != subject.Trim() ||
                permission is not ("survey.manage" or "survey.respond") || hash.Length != 32 ||
                !identities.Add((app, subject)) ||
                !accounts.TryAdd(name, new(app, subject, permission, hash)))
                throw new InvalidOperationException($"Invalid or duplicate Basic account at {entry.Path}.");
        }
        if (accounts.Count == 0) throw new InvalidOperationException("Basic authentication requires accounts.");
        return accounts;
    }
}

internal sealed class BasicHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, Dictionary<string, BasicAccount> accounts)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateRequest());

    private AuthenticateResult AuthenticateRequest()
    {
        var denied = AuthenticateResult.Fail("Invalid Basic credentials.");
        var values = Request.Headers.Authorization;
        if (!Request.IsHttps || values.Count != 1 ||
            !AuthenticationHeaderValue.TryParse(values[0], out var header) ||
            !header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase) ||
            header.Parameter is not { Length: > 0 and <= 2048 } token)
            return denied;

        Span<byte> data = stackalloc byte[1536];
        if (!Convert.TryFromBase64String(token, data, out var length)) return denied;
        data = data[..length];
        var split = data.IndexOf((byte)':');
        if (split <= 0 || length - split - 1 < 32) return denied;
        string username;
        try { username = new UTF8Encoding(false, true).GetString(data[..split]); }
        catch (DecoderFallbackException) { return denied; }
        var hash = SHA256.HashData(data[(split + 1)..]);
        CryptographicOperations.ZeroMemory(data);
        if (!accounts.TryGetValue(username, out var account) ||
            !CryptographicOperations.FixedTimeEquals(hash, account.KeyHash)) return denied;

        var identity = new ClaimsIdentity(Scheme.Name);
        identity.AddClaim(new Claim("application_id", account.ApplicationId.ToString("D")));
        identity.AddClaim(new Claim("sub", account.Subject));
        identity.AddClaim(new Claim("permission", account.Permission));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Request.IsHttps) Response.Headers.WWWAuthenticate = "Basic realm=\"Survey\", charset=\"UTF-8\"";
        return base.HandleChallengeAsync(properties);
    }
}
