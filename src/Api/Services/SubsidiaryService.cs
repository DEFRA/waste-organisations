using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Links stored organisations to a parent organisation through the request's
/// <see cref="PostgresDbContext"/> (spec 0010, Persistence). An item with a link to another parent
/// that overlaps its joiner date is a conflict (spec 0013, The rules), as is an item with no current
/// link that is an ancestor of the parent, and an item that is the parent of a link that overlaps
/// its joiner date; any conflict stores nothing. An item whose current
/// link already has this parent and joiner date is kept unchanged; one whose current link has this
/// parent and another joiner date ends that link and gets a new one; every other item gets a new
/// link.
/// </summary>
/// <remarks>
/// A request that ends a link saves the ended links and then the new links in one transaction,
/// because <c>ux_subsidiary_current</c> is checked for each statement. Any other request is one
/// save, which is its own transaction. When a concurrent request stores a current link first, the
/// save fails on <c>ux_subsidiary_current</c> and the request is evaluated once more against the
/// committed rows; a second such failure is thrown (spec 0010, Decisions, "Evaluated again").
/// </remarks>
public class SubsidiaryService(PostgresDbContext context, ILogger<SubsidiaryService> logger) : ISubsidiaryService
{
    private const string CurrentLinkIndex = "ux_subsidiary_current";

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

        try
        {
            return await EvaluateAsync(organisationId, service, subsidiaries, cancellationToken);
        }
        catch (DbUpdateException exception) when (IsCurrentLinkViolation(exception))
        {
            // Forgets the failed attempt: its new links were Added and would be inserted again
            context.ChangeTracker.Clear();
        }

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
        var subsidiaryLinks = await FindSubsidiaryLinksAsync(service, requestedIds, cancellationToken);
        var currentLinks = subsidiaryLinks
            .Where(link => link.ValidTo == null)
            .ToDictionary(link => link.ChildOrganisationId);

        var ancestorIds = subsidiaries.Any(subsidiary => !currentLinks.ContainsKey(subsidiary.OrganisationId))
            ? await FindAncestorIdsAsync(organisationId, service, cancellationToken)
            : [];

        var linksAsParent = subsidiaries.Any(subsidiary => !IsUnchanged(subsidiary, organisationId, currentLinks))
            ? await FindSubsidiaryAsParentLinksAsync(service, requestedIds, cancellationToken)
            : [];

        var conflicts = subsidiaries
            .Select(subsidiary =>
                ConflictOf(subsidiary, organisationId, subsidiaryLinks, currentLinks, ancestorIds, linksAsParent)
            )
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
            .Select(subsidiary => OutcomeOf(subsidiary, organisationId, service, currentLinks))
            .ToList();

        var newLinks = outcomes
            .Where(outcome => outcome.Status != SubsidiaryStatus.Unchanged)
            .Select(outcome => outcome.Link)
            .ToList();
        var endedLinks = outcomes
            .Where(outcome => outcome.Status == SubsidiaryStatus.Updated)
            .Select(outcome =>
                (Stored: currentLinks[outcome.Link.ChildOrganisationId], JoinerDate: outcome.Link.ValidFrom)
            )
            .ToList();
        if (endedLinks.Count > 0)
            await SaveInTransactionAsync(
                token => SaveEndedThenNewAsync(endedLinks, newLinks, token),
                cancellationToken
            );
        else if (newLinks.Count > 0)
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

    // Called after the conflict check, so a current link here always has this parent
    private static AddedSubsidiary OutcomeOf(
        SubsidiaryToAdd subsidiary,
        Guid organisationId,
        string service,
        Dictionary<Guid, Subsidiary> currentLinks
    )
    {
        if (!currentLinks.TryGetValue(subsidiary.OrganisationId, out var current))
            return new AddedSubsidiary(NewLink(organisationId, service, subsidiary), SubsidiaryStatus.Created);

        if (current.ValidFrom == subsidiary.JoinerDate)
            return new AddedSubsidiary(current, SubsidiaryStatus.Unchanged);

        var replacement = NewLink(organisationId, service, subsidiary);
        replacement.ExternalSubsidiaryId = current.ExternalSubsidiaryId;

        return new AddedSubsidiary(replacement, SubsidiaryStatus.Updated);
    }

    /// <summary>
    /// Ends each stored link on the later of its <c>valid_from</c> and the joiner date, then adds
    /// the new links, in two saves. It starts from an empty change tracker, so a retry by the
    /// execution strategy sends both saves in full (spec 0010, Decisions, "Two saves").
    /// </summary>
    private async Task SaveEndedThenNewAsync(
        IReadOnlyList<(Subsidiary Stored, DateOnly JoinerDate)> endedLinks,
        IReadOnlyList<Subsidiary> newLinks,
        CancellationToken cancellationToken
    )
    {
        context.ChangeTracker.Clear();

        foreach (var (stored, joinerDate) in endedLinks)
        {
            context.Subsidiaries.Attach(stored);
            stored.ValidTo = stored.ValidFrom > joinerDate ? stored.ValidFrom : joinerDate;
            context.Entry(stored).Property(link => link.ValidTo).IsModified = true;
        }

        await context.SaveChangesAsync(cancellationToken);

        context.Subsidiaries.AddRange(newLinks);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="save"/> in one transaction, opened through the execution strategy:
    /// <c>EnableRetryOnFailure</c> rejects a transaction started outside it.
    /// </summary>
    protected virtual Task SaveInTransactionAsync(
        Func<CancellationToken, Task> save,
        CancellationToken cancellationToken
    ) =>
        context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    await save(token);
                    await transaction.CommitAsync(token);
                },
                cancellationToken
            );

    private static SubsidiaryConflict? ConflictOf(
        SubsidiaryToAdd subsidiary,
        Guid organisationId,
        IReadOnlyList<Subsidiary> subsidiaryLinks,
        Dictionary<Guid, Subsidiary> currentLinks,
        HashSet<Guid> ancestorIds,
        IReadOnlyList<Subsidiary> linksAsParent
    )
    {
        var childId = subsidiary.OrganisationId;
        if (IsUnchanged(subsidiary, organisationId, currentLinks))
            return null;

        var linksToAnotherParent = subsidiaryLinks.Where(link =>
            link.ChildOrganisationId == childId && link.ParentOrganisationId != organisationId
        );
        if (BlockingLink(linksToAnotherParent, subsidiary.JoinerDate) is { } blocking)
            return new SubsidiaryConflict(
                childId,
                SubsidiaryConflictReason.HasAnotherParent,
                blocking.ParentOrganisationId
            );

        if (!currentLinks.ContainsKey(childId) && ancestorIds.Contains(childId))
            return new SubsidiaryConflict(childId, SubsidiaryConflictReason.ParentIsSubsidiary, null);

        var linksOfItemAsParent = linksAsParent.Where(link => link.ParentOrganisationId == childId);

        return BlockingLink(linksOfItemAsParent, subsidiary.JoinerDate) is not null
            ? new SubsidiaryConflict(childId, SubsidiaryConflictReason.SubsidiaryIsParent, null)
            : null;
    }

    private static bool IsUnchanged(
        SubsidiaryToAdd subsidiary,
        Guid organisationId,
        Dictionary<Guid, Subsidiary> currentLinks
    ) =>
        currentLinks.TryGetValue(subsidiary.OrganisationId, out var current)
        && current.ParentOrganisationId == organisationId
        && current.ValidFrom == subsidiary.JoinerDate;

    /// <summary>
    /// Whether a link covers a date on or after the joiner date: its half-open period
    /// <c>[valid_from, valid_to)</c> is not empty and does not end on or before the joiner date
    /// (spec 0013, Periods and overlap).
    /// </summary>
    private static bool Overlaps(Subsidiary link, DateOnly joinerDate) =>
        link.ValidTo is not { } validTo || (link.ValidFrom < validTo && validTo > joinerDate);

    /// <summary>
    /// The link that names the parent of a conflict: of the links that overlap the joiner date, the
    /// current one, otherwise the one with the latest <c>valid_from</c>; null when none overlaps.
    /// </summary>
    private static Subsidiary? BlockingLink(IEnumerable<Subsidiary> links, DateOnly joinerDate)
    {
        var overlapping = links.Where(link => Overlaps(link, joinerDate)).ToList();

        return overlapping.Find(link => link.ValidTo == null) ?? overlapping.MaxBy(link => link.ValidFrom);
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
    /// The links of the service that cover a date: those with no <c>valid_to</c> and those whose
    /// <c>valid_from</c> is before their <c>valid_to</c>, read untracked.
    /// </summary>
    protected IQueryable<Subsidiary> LinksThatCoverADate(string service) =>
        context
            .Subsidiaries.AsNoTracking()
            .Where(link => link.Service == service && (link.ValidTo == null || link.ValidFrom < link.ValidTo));

    /// <summary>
    /// The links in the service of the given subsidiaries that cover a date, in one query.
    /// <c>ux_subsidiary_current</c> allows at most one current link for each subsidiary.
    /// </summary>
    protected virtual Task<List<Subsidiary>> FindSubsidiaryLinksAsync(
        string service,
        IReadOnlyCollection<Guid> childIds,
        CancellationToken cancellationToken
    ) =>
        LinksThatCoverADate(service)
            .Where(link => childIds.Contains(link.ChildOrganisationId))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The links in the service whose parent is one of the given organisations and that cover a date,
    /// in one query.
    /// </summary>
    protected virtual Task<List<Subsidiary>> FindSubsidiaryAsParentLinksAsync(
        string service,
        IReadOnlyCollection<Guid> parentIds,
        CancellationToken cancellationToken
    ) =>
        LinksThatCoverADate(service)
            .Where(link => parentIds.Contains(link.ParentOrganisationId))
            .ToListAsync(cancellationToken);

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

    private static bool IsCurrentLinkViolation(DbUpdateException exception) =>
        exception.IsUniqueViolationOf(CurrentLinkIndex);
}
