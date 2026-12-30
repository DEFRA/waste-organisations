using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// The outcome of <see cref="IPostgresOrganisationService.BulkGetAsync"/>: either every requested
/// organisation, or the ids that no organisation has (spec 0018, Persistence).
/// </summary>
public abstract record BulkGetOrganisationsResult
{
    // Only this assembly can derive, so the two records below are the whole set
    private protected BulkGetOrganisationsResult() { }
}

public sealed record OrganisationsFound(IReadOnlyList<Organisation> Organisations) : BulkGetOrganisationsResult;

public sealed record OrganisationsNotFound(IReadOnlyCollection<Guid> OrganisationIds) : BulkGetOrganisationsResult;
