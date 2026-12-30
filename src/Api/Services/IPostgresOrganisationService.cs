using Defra.WasteOrganisations.Api.Dtos;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Stores and reads v2 organisations in Postgres. Named after its store so it does not collide
/// with the Mongo-backed v1 <see cref="IOrganisationService"/>, which is not extended.
/// </summary>
public interface IPostgresOrganisationService
{
    /// <summary>
    /// The id of the <c>organisation_type</c> row with the given code. Throws when there is none:
    /// validation has already checked the code against <c>OrganisationTypeCodes.All</c>, so a
    /// missing row is drift between the list and the changelog (a <c>500</c>).
    /// </summary>
    Task<Guid> OrganisationTypeIdAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// The id of the <c>address_usagetype</c> row of every <see cref="AddressType"/>, looked up by
    /// its wire value. Throws when a kind has no row.
    /// </summary>
    Task<IReadOnlyDictionary<AddressType, Guid>> UsageTypeIdsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns <see cref="OrganisationAlreadyExists"/> with the id of the organisation that already
    /// holds the Companies House number, and stores nothing; an organisation without a number is
    /// not checked. Otherwise stores the organisation, its links and every address the <c>address</c> table does not
    /// already hold, in one save. Returns <see cref="OrganisationCreated"/> holding the
    /// organisation with its organisation type, usage types and addresses set, as the v2 response
    /// needs them.
    /// </summary>
    Task<CreateOrganisationResult> CreateAsync(Organisation organisation, CancellationToken cancellationToken);

    /// <summary>
    /// The organisation with the given id, untracked, with its organisation type and only its
    /// current links (<c>valid_to IS NULL</c>), each with its address and usage type; null when no
    /// row has the id.
    /// </summary>
    Task<Organisation?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the organisations with the given ids in one untracked query, each with its organisation
    /// type and only its current links, in ascending id order. Returns <see cref="OrganisationsNotFound"/>
    /// with the distinct ids that no organisation has, if any; otherwise <see cref="OrganisationsFound"/>.
    /// </summary>
    Task<BulkGetOrganisationsResult> BulkGetAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
