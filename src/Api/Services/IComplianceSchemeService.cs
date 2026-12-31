using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Stores compliance schemes in Postgres (spec 0017, Persistence).
/// </summary>
public interface IComplianceSchemeService
{
    /// <summary>
    /// Returns <see cref="OperatorOrganisationNotFound"/> and stores nothing when no organisation
    /// has the operator id of <paramref name="scheme"/>, and
    /// <see cref="ComplianceSchemeAlreadyExists"/> with the stored id when a scheme already holds its
    /// operator, service, regulator nation and name. Otherwise stores the scheme and returns
    /// <see cref="ComplianceSchemeCreated"/>.
    /// </summary>
    Task<CreateComplianceSchemeResult> CreateAsync(ComplianceScheme scheme, CancellationToken cancellationToken);
}
