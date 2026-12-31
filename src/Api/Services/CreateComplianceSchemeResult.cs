using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// The outcome of <see cref="IComplianceSchemeService.CreateAsync"/>: the stored scheme, an
/// operator id that no organisation has, or the id of the scheme that already holds the same four
/// values (spec 0017, Persistence).
/// </summary>
public abstract record CreateComplianceSchemeResult
{
    // Only this assembly can derive, so the records below are the whole set
    private protected CreateComplianceSchemeResult() { }
}

/// <summary>
/// The scheme was stored.
/// </summary>
public sealed record ComplianceSchemeCreated(ComplianceScheme Scheme) : CreateComplianceSchemeResult;

/// <summary>
/// No organisation has the operator id of the scheme. Nothing is stored.
/// </summary>
public sealed record OperatorOrganisationNotFound : CreateComplianceSchemeResult;

/// <summary>
/// A stored scheme already has the operator, service, regulator nation and name, the name compared
/// without regard to case. Nothing is stored.
/// </summary>
public sealed record ComplianceSchemeAlreadyExists(Guid ExistingId) : CreateComplianceSchemeResult;
