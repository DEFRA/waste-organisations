using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;
using Microsoft.EntityFrameworkCore;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Stores and reads v2 organisations through the request's <see cref="PostgresDbContext"/>
/// (spec 0005, Persistence). On a create, the reference rows are read untracked and attached on
/// save, so this service sets every navigation the response needs itself rather than relying on
/// what the context tracks.
/// </summary>
public class PostgresOrganisationService(PostgresDbContext context, ILogger<PostgresOrganisationService> logger)
    : IPostgresOrganisationService
{
    private const string AddressValuesIndex = "ux_address_values";
    private const string CompaniesHouseNumberIndex = "ux_organisation_companies_house_number";

    public async Task<Guid> OrganisationTypeIdAsync(string code, CancellationToken cancellationToken) =>
        await context
            .OrganisationTypes.AsNoTracking()
            .Where(type => type.Code == code)
            .Select(type => (Guid?)type.Id)
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new InvalidOperationException($"No organisation_type row has the code '{code}'.");

    public async Task<IReadOnlyDictionary<AddressType, Guid>> UsageTypeIdsAsync(CancellationToken cancellationToken)
    {
        var usageTypes = await LoadUsageTypesAsync(cancellationToken);

        return Enum.GetValues<AddressType>()
            .ToDictionary(
                kind => kind,
                kind =>
                    usageTypes.SingleOrDefault(usageType => usageType.Name == kind.ToJsonValue())?.Id
                    ?? throw new InvalidOperationException(
                        $"No address_usagetype row has the name '{kind.ToJsonValue()}'."
                    )
            );
    }

    /// <summary>
    /// Returns <see cref="OrganisationAlreadyExists"/> and saves nothing when an organisation already
    /// holds the Companies House number (spec 0008, Enforcement); an organisation without a number
    /// is not checked. Otherwise finds each distinct address of the organisation in the <c>address</c> table and links the
    /// organisation to the stored row, or inserts the address when there is none; then saves once,
    /// so everything is stored or nothing is. Two requests inserting the same new address at the
    /// same time both miss the look-up and the later save fails on <c>ux_address_values</c>; that
    /// save is rolled back and run once more with a fresh look-up, which then finds the row; the
    /// retried save keeps each <c>valid_from</c> the caller set (spec 0014). A save that fails on
    /// <c>ux_organisation_companies_house_number</c>, because a concurrent request stored the
    /// number first, is not retried: the holder is looked up again and
    /// <see cref="OrganisationAlreadyExists"/> returned, or the failure thrown when there is none. A
    /// second address failure, or any other failure, is thrown.
    /// </summary>
    /// <remarks>
    /// No explicit transaction is opened: <c>EnableRetryOnFailure</c> is on, and its execution
    /// strategy rejects a transaction started outside it. The single save is the transaction.
    /// </remarks>
    public async Task<CreateOrganisationResult> CreateAsync(
        Organisation organisation,
        CancellationToken cancellationToken
    )
    {
        if (
            organisation.CompaniesHouseNumber is { } companiesHouseNumber
            && await FindOrganisationIdAsync(companiesHouseNumber, cancellationToken) is { } existingId
        )
            return AlreadyExists(existingId);

        // Each link's candidate, as the mapping built it. An attempt re-points the links at stored
        // rows, so the candidates are kept apart to look them up again on the retry
        var links = organisation.Addresses.Select(link => (Link: link, Candidate: link.Address)).ToList();

        var organisationType = organisation.OrganisationTypeId is { } organisationTypeId
            ? await FindOrganisationTypeAsync(organisationTypeId, cancellationToken)
            : null;
        if (organisationType is null)
            throw new InvalidOperationException(
                $"No organisation_type row has the id '{organisation.OrganisationTypeId}'."
            );

        var usageTypes = (await LoadUsageTypesAsync(cancellationToken)).ToDictionary(usageType => usageType.Id);

        try
        {
            try
            {
                await SaveAsync(organisation, organisationType, usageTypes, links, cancellationToken);
            }
            catch (DbUpdateException exception) when (IsAddressValuesViolation(exception))
            {
                logger.LogInformation(
                    exception,
                    "An address of organisation '{OrganisationId}' was stored by a concurrent request; retrying once",
                    organisation.Id
                );

                // Forgets the failed attempt: its organisation, links and new addresses were Added and
                // would be inserted again, and a row found then is looked up afresh
                context.ChangeTracker.Clear();

                await SaveAsync(organisation, organisationType, usageTypes, links, cancellationToken);
            }
        }
        catch (DbUpdateException exception) when (IsCompaniesHouseNumberViolation(exception))
        {
            // A clashing number can never be stored, so the save is not retried (spec 0008, Decisions)
            context.ChangeTracker.Clear();

            // ux_organisation_companies_house_number holds only non-null numbers, so a clash means the number is set
            if (
                await FindOrganisationIdAsync(organisation.CompaniesHouseNumber!, cancellationToken) is not { } holderId
            )
                throw;

            return AlreadyExists(holderId);
        }

        logger.LogInformation("Created organisation with id '{OrganisationId}'", organisation.Id);

        return new OrganisationCreated(organisation);
    }

    public Task<Organisation?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        OrganisationWithCurrentAddresses(id).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The organisation with the given id, untracked, with its organisation type and its current
    /// links.
    /// </summary>
    protected IQueryable<Organisation> OrganisationWithCurrentAddresses(Guid id) =>
        context.Organisations.AsNoTracking().Where(organisation => organisation.Id == id).WithTypeAndCurrentAddresses();

    public async Task<BulkGetOrganisationsResult> BulkGetAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken
    )
    {
        var distinctIds = ids.Distinct().ToList();
        var organisations = await FindOrganisationsAsync(distinctIds, cancellationToken);

        var foundIds = organisations.Select(organisation => organisation.Id).ToHashSet();
        var unknownIds = distinctIds.Where(id => !foundIds.Contains(id)).ToList();

        return unknownIds.Count > 0 ? new OrganisationsNotFound(unknownIds) : new OrganisationsFound(organisations);
    }

    /// <summary>
    /// The organisations with the given ids, untracked, with their organisation type and their
    /// current links, in ascending id order. The primary key serves the query.
    /// </summary>
    protected IQueryable<Organisation> OrganisationsWithIds(IReadOnlyCollection<Guid> ids) =>
        context
            .Organisations.AsNoTracking()
            .Where(organisation => ids.Contains(organisation.Id))
            .WithTypeAndCurrentAddresses()
            .OrderBy(organisation => organisation.Id);

    /// <summary>Reads <see cref="OrganisationsWithIds"/> in one query.</summary>
    protected virtual Task<List<Organisation>> FindOrganisationsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken
    ) => OrganisationsWithIds(ids).ToListAsync(cancellationToken);

    /// <summary>
    /// The id of the organisation holding the given normalised Companies House number, or null.
    /// <c>ux_organisation_companies_house_number</c> serves the query and allows at most one such
    /// row.
    /// </summary>
    protected virtual async Task<Guid?> FindOrganisationIdAsync(
        string companiesHouseNumber,
        CancellationToken cancellationToken
    ) =>
        await context
            .Organisations.AsNoTracking()
            .Where(organisation => organisation.CompaniesHouseNumber == companiesHouseNumber)
            .Select(organisation => (Guid?)organisation.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The <c>organisation_type</c> row with the given id, untracked.</summary>
    protected virtual Task<OrganisationType?> FindOrganisationTypeAsync(Guid id, CancellationToken cancellationToken) =>
        context.OrganisationTypes.AsNoTracking().SingleOrDefaultAsync(type => type.Id == id, cancellationToken);

    /// <summary>Every <c>address_usagetype</c> row, untracked: five rows, not cached.</summary>
    protected virtual Task<List<AddressUsageType>> LoadUsageTypesAsync(CancellationToken cancellationToken) =>
        context.AddressUsageTypes.AsNoTracking().ToListAsync(cancellationToken);

    /// <summary>
    /// The stored <c>address</c> row holding the candidate's six parts (spec 0007, Decisions),
    /// untracked, or null. EF Core turns a null part into <c>IS NULL</c>, so
    /// <c>ux_address_values</c> serves the query; that index also means there is at most one such
    /// row.
    /// </summary>
    protected virtual Task<Address?> FindAddressAsync(Address candidate, CancellationToken cancellationToken) =>
        context
            .Addresses.AsNoTracking()
            .FirstOrDefaultAsync(
                address =>
                    address.AddressLine1 == candidate.AddressLine1
                    && address.AddressLine2 == candidate.AddressLine2
                    && address.TownOrCity == candidate.TownOrCity
                    && address.County == candidate.County
                    && address.Postcode == candidate.Postcode
                    && address.CountryIso == candidate.CountryIso,
                cancellationToken
            );

    private async Task SaveAsync(
        Organisation organisation,
        OrganisationType organisationType,
        Dictionary<Guid, AddressUsageType> usageTypes,
        List<(OrganisationAddress Link, Address Candidate)> links,
        CancellationToken cancellationToken
    )
    {
        // Rows that already exist are attached before the organisation is added, so Add leaves
        // them Unchanged instead of inserting them
        context.Attach(organisationType);
        foreach (var usageType in usageTypes.Values)
            context.Attach(usageType);

        organisation.OrganisationType = organisationType;

        // Distinct candidates differ in at least one of the six parts (spec 0007, Decisions), so no
        // two find the same row
        var addresses = new Dictionary<Address, Address>(ReferenceEqualityComparer.Instance);

        foreach (var (link, candidate) in links)
        {
            if (!addresses.TryGetValue(candidate, out var address))
            {
                var stored = await FindAddressAsync(candidate, cancellationToken);
                if (stored is not null)
                    context.Attach(stored);

                address = stored ?? candidate;
                addresses.Add(candidate, address);
            }

            // Through the navigation, not only the foreign key: a link still holding the candidate
            // would make Add insert it, and the save would fail on ux_address_values
            link.Address = address;
            link.AddressId = address.Id;
            link.UsageType = usageTypes.TryGetValue(link.UsageTypeId, out var usageType)
                ? usageType
                : throw new InvalidOperationException($"No address_usagetype row has the id '{link.UsageTypeId}'.");
        }

        context.Organisations.Add(organisation);

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Logs the refused create with the existing organisation's id only: the number and the request
    /// are not logged (spec 0008, Logging).
    /// </summary>
    private OrganisationAlreadyExists AlreadyExists(Guid existingId)
    {
        logger.LogInformation(
            "Create refused: organisation '{OrganisationId}' already holds the Companies House number",
            existingId
        );

        return new OrganisationAlreadyExists(existingId);
    }

    private static bool IsCompaniesHouseNumberViolation(DbUpdateException exception) =>
        exception.IsUniqueViolationOf(CompaniesHouseNumberIndex);

    private static bool IsAddressValuesViolation(DbUpdateException exception) =>
        exception.IsUniqueViolationOf(AddressValuesIndex);
}
