using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// The outcome of <see cref="IComplianceSchemeService.CreateAsync"/>: either the stored scheme, or
/// an operator id that no organisation has (spec 0017, Persistence).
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
