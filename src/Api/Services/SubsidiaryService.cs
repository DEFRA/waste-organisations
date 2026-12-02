using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Links stored organisations to a parent organisation through the request's
/// <see cref="PostgresDbContext"/> (spec 0010, Persistence). Every request item becomes a new
/// link; a subsidiary that already has a current link in the service fails the save on
/// <c>ux_subsidiary_current</c>.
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

        var links = subsidiaries
            .Select(subsidiary => new Subsidiary
            {
                Id = Guid.CreateVersion7(),
                ParentOrganisationId = organisationId,
                ChildOrganisationId = subsidiary.OrganisationId,
                Service = service,
                ValidFrom = subsidiary.JoinerDate,
            })
            .ToList();

        context.Subsidiaries.AddRange(links);
        await context.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Added {SubsidiaryCount} subsidiaries to organisation '{OrganisationId}' in service '{Service}'",
            links.Count,
            organisationId,
            service
        );

        return new SubsidiariesAdded(
            links.Select(link => new AddedSubsidiary(link, SubsidiaryStatus.Created)).ToList()
        );
    }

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
