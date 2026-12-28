using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Survey.Persistence;

/// <summary>Application identity supplied by the authenticated host, never by a request body.</summary>
public sealed record ApplicationScope
{
    /// <summary>Registered application identity.</summary>
    public Guid ApplicationId { get; }
    /// <summary>Exact tenant boundary. Null only matches unpartitioned surveys.</summary>
    public string? TenantId { get; }
    /// <summary>Current verified organization. Never parsed as a 32-bit key.</summary>
    public string? OrganizationId { get; }
    /// <summary>Subject resolved by the host. Used for assignments and audit.</summary>
    public string? UserId { get; }
    /// <summary>Compatibility for unpartitioned versions that have never had any assignments.</summary>
    public bool AllowUnassigned { get; init; }

    /// <summary>Reject ambiguous identifiers rather than normalizing them into another identity.</summary>
    public static bool ValidId(string? value) =>
        value is { Length: > 0 and <= 200 } && value == value.Trim() && !value.Any(char.IsControl);

    /// <summary>Scope a request using only trusted, server-resolved identity fields.</summary>
    public ApplicationScope(Guid applicationId, string? tenantId, string? organizationId, string? userId)
        : this(applicationId)
    {
        if (new[] { tenantId, organizationId, userId }.Any(x => x != null && !ValidId(x)))
            throw new ArgumentException("Invalid survey identity.");
        (TenantId, OrganizationId, UserId) = (tenantId, organizationId, userId);
    }

    /// <summary>Constructs a nonempty scope after the host has verified its identity.</summary>
    public ApplicationScope(Guid applicationId)
    {
        if (applicationId == Guid.Empty) throw new ArgumentException("Application identity is required.", nameof(applicationId));
        ApplicationId = applicationId;
    }
}

/// <summary>Central application registration, separate from any consumer-side configuration.</summary>
public sealed record SurveyApplication(Guid Id, string Code, string Name, bool IsEnabled);

/// <summary>Central administrative registration service. Hosts must restrict it to platform administrators.</summary>
public sealed partial class ApplicationRegistry(IDbContextFactory<SurveyDbContext> factory)
{
    /// <summary>Registers a unique, normalized application code. Duplicate codes fail at the database boundary.</summary>
    public async Task<SurveyApplication> RegisterAsync(string code, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        code = code.Trim().ToUpperInvariant();
        if (!ApplicationCode().IsMatch(code)) throw new ArgumentException("Application code must contain 1-64 ASCII letters, digits, underscores or hyphens and start with a letter.", nameof(code));
        if (name.Trim().Length > 200) throw new ArgumentException("Application name exceeds 200 characters.", nameof(name));
        var row = new ApplicationRow { Id = Guid.NewGuid(), Code = code, Name = name.Trim(), IsEnabled = true };
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        db.Applications.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return new(row.Id, row.Code, row.Name, row.IsEnabled);
    }

    /// <summary>Lists a bounded page for central administrators.</summary>
    public async Task<IReadOnlyList<SurveyApplication>> ListAsync(int skip = 0, int take = 25, CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(take));
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Applications.AsNoTracking().OrderBy(a => a.Code).Skip(skip).Take(take)
            .Select(a => new SurveyApplication(a.Id, a.Code, a.Name, a.IsEnabled)).ToListAsync(cancellationToken);
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ApplicationCode();
}
