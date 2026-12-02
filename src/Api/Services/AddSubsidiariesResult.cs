using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// The outcome of <see cref="ISubsidiaryService.AddAsync"/>: the links of the request, an unknown
/// parent, or the request's organisation ids that no organisation has (spec 0010, Persistence).
/// </summary>
public abstract record AddSubsidiariesResult
{
    // Only this assembly can derive, so the records below are the whole set
    private protected AddSubsidiariesResult() { }
}

/// <summary>
/// One <see cref="AddedSubsidiary"/> for each request item, in request order.
/// </summary>
public sealed record SubsidiariesAdded(IReadOnlyList<AddedSubsidiary> Subsidiaries) : AddSubsidiariesResult;

/// <summary>
/// The current link of one request item, and what the call did to it.
/// </summary>
public sealed record AddedSubsidiary(Subsidiary Link, SubsidiaryStatus Status);

/// <summary>
/// No organisation has the parent id of the path. Nothing is stored.
/// </summary>
public sealed record ParentOrganisationNotFound : AddSubsidiariesResult;

/// <summary>
/// The organisation ids of the request that no organisation has, in request order. Nothing is
/// stored.
/// </summary>
public sealed record SubsidiaryOrganisationsNotFound(IReadOnlyList<Guid> OrganisationIds) : AddSubsidiariesResult;

/// <summary>
/// What <see cref="ISubsidiaryService.AddAsync"/> did to the link of one request item.
/// </summary>
public enum SubsidiaryStatus
{
    /// <summary>
    /// A new link was stored.
    /// </summary>
    Created,
}
