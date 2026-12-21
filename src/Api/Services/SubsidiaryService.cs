using System.Linq.Expressions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Extensions;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Links stored organisations to a parent organisation through the request's
/// <see cref="PostgresDbContext"/> (spec 0010, Persistence). An item whose current link already has
/// this parent and joiner date is kept unchanged and is not checked. Every other item is a conflict
/// when the parent is the child of a link that overlaps its joiner date, or when it is the parent of
/// a link that overlaps its joiner date (spec 0013, The rules); any conflict stores nothing and ends
/// nothing. Otherwise each such item gets a new link and ends each of its links that overlaps its
/// joiner date, whatever its parent, so a subsidiary of another parent moves to this parent and no
/// two of its links cover the same date (spec 0016, The move). It also reads the
/// organisations linked to a parent as subsidiaries in a service (spec 0012, Persistence); only
/// links active on today's date in London count (spec 0012, Which links are returned).
/// </summary>
/// <remarks>
/// A request that ends a link saves the ended links and then the new links in one transaction,
/// because <c>ux_subsidiary_current</c> is checked for each statement. Any other request is one
/// save, which is its own transaction. When a concurrent request stores a current link first, the
/// save fails on <c>ux_subsidiary_current</c> and the request is evaluated once more against the
/// committed rows; a second such failure is thrown (spec 0010, Decisions, "Evaluated again").
/// </remarks>
public class SubsidiaryService(PostgresDbContext context, ILogger<SubsidiaryService> logger, ILondonClock londonClock)
    : ISubsidiaryService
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

    public async Task<IReadOnlyList<Organisation>?> GetAsync(
        Guid organisationId,
        string service,
        CancellationToken cancellationToken
    )
    {
        if (!await OrganisationExistsAsync(organisationId, cancellationToken))
            return null;

        return await FindSubsidiariesAsync(organisationId, service, londonClock.Today, cancellationToken);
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

        var anItemIsChecked = subsidiaries.Any(subsidiary => !IsUnchanged(subsidiary, organisationId, currentLinks));
        var parentAsChildLinks = anItemIsChecked
            ? await FindParentAsChildLinksAsync(service, organisationId, cancellationToken)
            : [];
        var linksAsParent = anItemIsChecked
            ? await FindSubsidiaryAsParentLinksAsync(service, requestedIds, cancellationToken)
            : [];

        var conflicts = subsidiaries
            .Select(subsidiary =>
                ConflictOf(subsidiary, organisationId, subsidiaryLinks, currentLinks, parentAsChildLinks, linksAsParent)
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
            .Where(outcome => outcome.Status != SubsidiaryStatus.Unchanged)
            .SelectMany(outcome =>
                LinksThatOverlap(outcome.Link, subsidiaryLinks)
                    .Select(stored => (Stored: stored, JoinerDate: outcome.Link.ValidFrom))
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

    /// <summary>
    /// Created with no external id when there is no current link or it has another parent; unchanged
    /// when it has this parent and joiner date; otherwise updated with the current link's external id
    /// (spec 0016, Outcomes).
    /// </summary>
    private static AddedSubsidiary OutcomeOf(
        SubsidiaryToAdd subsidiary,
        Guid organisationId,
        string service,
        Dictionary<Guid, Subsidiary> currentLinks
    )
    {
        if (
            !currentLinks.TryGetValue(subsidiary.OrganisationId, out var current)
            || current.ParentOrganisationId != organisationId
        )
            return new AddedSubsidiary(NewLink(organisationId, service, subsidiary), SubsidiaryStatus.Created);

        if (current.ValidFrom == subsidiary.JoinerDate)
            return new AddedSubsidiary(current, SubsidiaryStatus.Unchanged);

        var replacement = NewLink(organisationId, service, subsidiary);
        replacement.ExternalSubsidiaryId = current.ExternalSubsidiaryId;

        return new AddedSubsidiary(replacement, SubsidiaryStatus.Updated);
    }

    private static IEnumerable<Subsidiary> LinksThatOverlap(
        Subsidiary newLink,
        IReadOnlyList<Subsidiary> subsidiaryLinks
    ) =>
        subsidiaryLinks.Where(link =>
            link.ChildOrganisationId == newLink.ChildOrganisationId && Overlaps(link, newLink.ValidFrom)
        );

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
        IReadOnlyList<Subsidiary> parentAsChildLinks,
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

        if (BlockingLink(parentAsChildLinks, subsidiary.JoinerDate) is { } parentOfTheParent)
            return new SubsidiaryConflict(
                childId,
                SubsidiaryConflictReason.ParentIsSubsidiary,
                parentOfTheParent.ParentOrganisationId
            );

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

    private static Subsidiary NewLink(Guid organisationId, string service, SubsidiaryToAdd subsidiary) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = organisationId,
            ChildOrganisationId = subsidiary.OrganisationId,
            Service = service,
            ValidFrom = subsidiary.JoinerDate,
        };

    /// <summary>
    /// The links of the service that cover a date: those with no <c>valid_to</c> and those whose
    /// <c>valid_from</c> is before their <c>valid_to</c>, read untracked.
    /// </summary>
    protected IQueryable<Subsidiary> LinksThatCoverADate(string service) =>
        context
            .Subsidiaries.AsNoTracking()
            .Where(link => link.Service == service && (link.ValidTo == null || link.ValidFrom < link.ValidTo));

    /// <summary>
    /// Reads <see cref="SubsidiaryLinks"/> in one query. <c>ux_subsidiary_current</c> allows at most
    /// one current link for each subsidiary.
    /// </summary>
    protected virtual Task<List<Subsidiary>> FindSubsidiaryLinksAsync(
        string service,
        IReadOnlyCollection<Guid> childIds,
        CancellationToken cancellationToken
    ) => SubsidiaryLinks(service, childIds).ToListAsync(cancellationToken);

    /// <summary>The links in the service of the given subsidiaries that cover a date, read untracked.</summary>
    protected IQueryable<Subsidiary> SubsidiaryLinks(string service, IReadOnlyCollection<Guid> childIds) =>
        LinksThatCoverADate(service).Where(link => childIds.Contains(link.ChildOrganisationId));

    /// <summary>Reads <see cref="SubsidiaryAsParentLinks"/> in one query.</summary>
    protected virtual Task<List<Subsidiary>> FindSubsidiaryAsParentLinksAsync(
        string service,
        IReadOnlyCollection<Guid> parentIds,
        CancellationToken cancellationToken
    ) => SubsidiaryAsParentLinks(service, parentIds).ToListAsync(cancellationToken);

    /// <summary>
    /// The links in the service whose parent is one of the given organisations and that cover a date,
    /// read untracked.
    /// </summary>
    protected IQueryable<Subsidiary> SubsidiaryAsParentLinks(string service, IReadOnlyCollection<Guid> parentIds) =>
        LinksThatCoverADate(service).Where(link => parentIds.Contains(link.ParentOrganisationId));

    /// <summary>Reads <see cref="ParentAsChildLinks"/> in one query.</summary>
    protected virtual Task<List<Subsidiary>> FindParentAsChildLinksAsync(
        string service,
        Guid organisationId,
        CancellationToken cancellationToken
    ) => ParentAsChildLinks(service, organisationId).ToListAsync(cancellationToken);

    /// <summary>
    /// The links in the service whose child is the given organisation and that cover a date, read
    /// untracked.
    /// </summary>
    protected IQueryable<Subsidiary> ParentAsChildLinks(string service, Guid organisationId) =>
        LinksThatCoverADate(service).Where(link => link.ChildOrganisationId == organisationId);

    /// <summary>
    /// Whether a link is active on the date: its <c>valid_from</c> is that date or earlier, and its
    /// <c>valid_to</c> is empty or later than that date (spec 0012, Which links are returned).
    /// </summary>
    protected static Expression<Func<Subsidiary, bool>> ActiveOn(DateOnly date) =>
        link => link.ValidFrom <= date && (link.ValidTo == null || link.ValidTo > date);

    /// <summary>
    /// The organisations that have a link with the parent in the service that is active on the date,
    /// untracked, each once however many links it has, in ascending order of id, with their
    /// organisation type and current addresses. <see cref="GetAsync"/> passes the London date
    /// (spec 0012, Which links are returned).
    /// </summary>
    protected IQueryable<Organisation> SubsidiariesOf(Guid parentId, string service, DateOnly date)
    {
        IQueryable<Subsidiary> activeLinks = context
            .Subsidiaries.Where(link => link.ParentOrganisationId == parentId && link.Service == service)
            .Where(ActiveOn(date));

        return context
            .Organisations.AsNoTracking()
            .Where(organisation => activeLinks.Any(link => link.ChildOrganisationId == organisation.Id))
            .OrderBy(organisation => organisation.Id)
            .WithTypeAndCurrentAddresses();
    }

    /// <summary>The subsidiaries of the parent in the service, in one query.</summary>
    protected virtual Task<List<Organisation>> FindSubsidiariesAsync(
        Guid parentId,
        string service,
        DateOnly date,
        CancellationToken cancellationToken
    ) => SubsidiariesOf(parentId, service, date).ToListAsync(cancellationToken);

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
