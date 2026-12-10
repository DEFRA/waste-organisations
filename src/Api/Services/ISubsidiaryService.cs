using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// One request item of <see cref="ISubsidiaryService.AddAsync"/>: the organisation to link and
/// its joiner date.
/// </summary>
public sealed record SubsidiaryToAdd(Guid OrganisationId, DateOnly JoinerDate);

/// <summary>
/// Links stored organisations to a parent organisation in a service, in Postgres (spec 0010,
/// Persistence), and reads the subsidiaries of a parent in a service (spec 0012, Persistence).
/// </summary>
public interface ISubsidiaryService
{
    /// <summary>
    /// Returns <see cref="ParentOrganisationNotFound"/> when no organisation has
    /// <paramref name="organisationId"/>, and <see cref="SubsidiaryOrganisationsNotFound"/> when
    /// any item names an unknown organisation, and <see cref="SubsidiaryConflicts"/> when any item
    /// cannot be added; all three store nothing. Otherwise stores each new or replaced link and
    /// returns <see cref="SubsidiariesAdded"/>. When a concurrent request stores a current link of
    /// an item first, evaluates the request once more against the committed rows.
    /// </summary>
    Task<AddSubsidiariesResult> AddAsync(
        Guid organisationId,
        string service,
        IReadOnlyList<SubsidiaryToAdd> subsidiaries,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Returns null when no organisation has <paramref name="organisationId"/>. Otherwise returns
    /// the organisations linked to it as subsidiaries in <paramref name="service"/>, each once,
    /// with its organisation type and current addresses, in ascending order of id; the list may be
    /// empty. Only links active on today's date in London count (spec 0012, Which links are
    /// returned).
    /// </summary>
    Task<IReadOnlyList<Organisation>?> GetAsync(
        Guid organisationId,
        string service,
        CancellationToken cancellationToken
    );
}
