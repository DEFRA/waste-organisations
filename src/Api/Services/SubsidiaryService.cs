using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Links stored organisations to a parent organisation through the request's
/// <see cref="PostgresDbContext"/> (spec 0010, Persistence). An item whose current link has
/// another parent is a conflict, as is an item with no current link that is an ancestor of the
/// parent, and any conflict stores nothing. An item whose current link already has this parent and
/// joiner date is kept unchanged; every other item becomes a new link, and one whose current link
/// has this parent and another joiner date fails the save on <c>ux_subsidiary_current</c>.
/// </summary>
/// <remarks>
/// No explicit transaction is opened: <c>EnableRetryOnFailure</c> is on, and its execution
/// strategy rejects a transaction started outside it. The single save is the transaction.
/// </remarks>
public class SubsidiaryService(PostgresDbContext context, ILogger<SubsidiaryService> logger) : ISubsidiaryService
{
    public async Task<AddSubsidiariesResult> AddAsync(
        Guid organisationId,
        string service,
        IReadOnlyList<SubsidiaryToAdd> subsidiaries,
        CancellationToken cancellationToken
    )
    {
        if (!await OrganisationExistsAsync(organisationId, cancellationToken))
            return new ParentOrganisationNotFound();

        var requestedIds = subsidiaries.Select(subsidiary => subsidiary.OrganisationId).ToList();
        var storedIds = (await FindOrganisationIdsAsync(requestedIds, cancellationToken)).ToHashSet();
        var missingIds = requestedIds.Where(id => !storedIds.Contains(id)).ToList();
        if (missingIds.Count > 0)
            return new SubsidiaryOrganisationsNotFound(missingIds);

        return await EvaluateAsync(organisationId, service, subsidiaries, cancellationToken);
    }

    private async Task<AddSubsidiariesResult> EvaluateAsync(
        Guid organisationId,
        string service,
        IReadOnlyList<SubsidiaryToAdd> subsidiaries,
        CancellationToken cancellationToken
    )
    {
        var requestedIds = subsidiaries.Select(subsidiary => subsidiary.OrganisationId).ToList();
        var currentLinks = (await FindCurrentLinksAsync(service, requestedIds, cancellationToken)).ToDictionary(link =>
            link.ChildOrganisationId
        );

        var ancestorIds = subsidiaries.Any(subsidiary => !currentLinks.ContainsKey(subsidiary.OrganisationId))
            ? await FindAncestorIdsAsync(organisationId, service, cancellationToken)
            : [];

        var conflicts = subsidiaries
            .Select(subsidiary => ConflictOf(subsidiary.OrganisationId, organisationId, currentLinks, ancestorIds))
            .OfType<SubsidiaryConflict>()
            .ToList();
        if (conflicts.Count > 0)
        {
            logger.LogInformation(
                "Refused {ConflictCount} subsidiaries for organisation '{OrganisationId}' in service '{Service}'",
                conflicts.Count,
                organisationId,
                service
            );

            return new SubsidiaryConflicts(conflicts);
        }

        var outcomes = subsidiaries
            .Select(subsidiary =>
                currentLinks.TryGetValue(subsidiary.OrganisationId, out var current)
                && current.ParentOrganisationId == organisationId
                && current.ValidFrom == subsidiary.JoinerDate
                    ? new AddedSubsidiary(current, SubsidiaryStatus.Unchanged)
                    : new AddedSubsidiary(NewLink(organisationId, service, subsidiary), SubsidiaryStatus.Created)
            )
            .ToList();

        var newLinks = outcomes
            .Where(outcome => outcome.Status == SubsidiaryStatus.Created)
            .Select(outcome => outcome.Link)
            .ToList();
        if (newLinks.Count > 0)
        {
            context.Subsidiaries.AddRange(newLinks);
            await context.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation(
            "Linked {SubsidiaryCount} subsidiaries to organisation '{OrganisationId}' in service '{Service}'",
            subsidiaries.Count,
            organisationId,
            service
        );

        return new SubsidiariesAdded(outcomes);
    }

    private static SubsidiaryConflict? ConflictOf(
        Guid childId,
        Guid organisationId,
        Dictionary<Guid, Subsidiary> currentLinks,
        HashSet<Guid> ancestorIds
    )
    {
        if (currentLinks.TryGetValue(childId, out var current))
            return current.ParentOrganisationId == organisationId
                ? null
                : new SubsidiaryConflict(
                    childId,
                    SubsidiaryConflictReason.HasAnotherParent,
                    current.ParentOrganisationId
                );

        return ancestorIds.Contains(childId)
            ? new SubsidiaryConflict(childId, SubsidiaryConflictReason.CircularRelationship, null)
            : null;
    }

    /// <summary>
    /// The organisations above the parent through current links in the service. The walk stops at
    /// an id it has already seen, so a stored circle cannot hold it (spec 0010, Decisions, "Circle walk").
    /// </summary>
    private async Task<HashSet<Guid>> FindAncestorIdsAsync(
        Guid organisationId,
        string service,
        CancellationToken cancellationToken
    )
    {
        var ancestorIds = new HashSet<Guid>();
        var childId = organisationId;
        while (
            await FindCurrentParentIdAsync(service, childId, cancellationToken) is { } parentId
            && parentId != organisationId
            && ancestorIds.Add(parentId)
        )
            childId = parentId;

        return ancestorIds;
    }

    private static Subsidiary NewLink(Guid organisationId, string service, SubsidiaryToAdd subsidiary) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = organisationId,
            ChildOrganisationId = subsidiary.OrganisationId,
            Service = service,
            ValidFrom = subsidiary.JoinerDate,
        };

    /// <summary>The links of the service that have no <c>valid_to</c>, read untracked.</summary>
    protected IQueryable<Subsidiary> CurrentLinks(string service) =>
        context.Subsidiaries.AsNoTracking().Where(link => link.Service == service && link.ValidTo == null);

    /// <summary>
    /// The current links in the service of the given subsidiaries, in one query.
    /// <c>ux_subsidiary_current</c> allows at most one for each subsidiary.
    /// </summary>
    protected virtual Task<List<Subsidiary>> FindCurrentLinksAsync(
        string service,
        IReadOnlyCollection<Guid> childIds,
        CancellationToken cancellationToken
    ) =>
        CurrentLinks(service).Where(link => childIds.Contains(link.ChildOrganisationId)).ToListAsync(cancellationToken);

    /// <summary>The parent of the current link in the service of one organisation, or null.</summary>
    protected virtual Task<Guid?> FindCurrentParentIdAsync(
        string service,
        Guid childId,
        CancellationToken cancellationToken
    ) =>
        CurrentLinks(service)
            .Where(link => link.ChildOrganisationId == childId)
            .Select(link => (Guid?)link.ParentOrganisationId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Whether an organisation has the given id, read untracked.</summary>
    protected virtual Task<bool> OrganisationExistsAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organisations.AsNoTracking().AnyAsync(organisation => organisation.Id == id, cancellationToken);

    /// <summary>The given ids that an organisation has, read untracked in one query.</summary>
    protected virtual Task<List<Guid>> FindOrganisationIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken
    ) =>
        context
            .Organisations.AsNoTracking()
            .Where(organisation => ids.Contains(organisation.Id))
            .Select(organisation => organisation.Id)
            .ToListAsync(cancellationToken);
}
