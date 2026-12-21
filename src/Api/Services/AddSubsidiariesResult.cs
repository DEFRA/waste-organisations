using System.Text.Json.Serialization;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// The outcome of <see cref="ISubsidiaryService.AddAsync"/>: the links of the request, an unknown
/// parent, the request's organisation ids that no organisation has, or the request items that
/// cannot be added (spec 0010, Persistence).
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
/// The request items that cannot be added, in request order. Nothing is stored.
/// </summary>
public sealed record SubsidiaryConflicts(IReadOnlyList<SubsidiaryConflict> Conflicts) : AddSubsidiariesResult;

/// <summary>
/// One request item that cannot be added, and why.
/// </summary>
/// <param name="OrganisationId">The organisation id of the request item.</param>
/// <param name="Reason">Why the item cannot be added.</param>
/// <param name="ParentOrganisationId">
/// The parent of the blocking link: the other parent of the subsidiary for
/// <see cref="SubsidiaryConflictReason.HasAnotherParent"/> (<c>HAS_ANOTHER_PARENT</c>), or the parent
/// of the parent for <see cref="SubsidiaryConflictReason.ParentIsSubsidiary"/>
/// (<c>PARENT_IS_SUBSIDIARY</c>); otherwise null.
/// </param>
public sealed record SubsidiaryConflict(
    Guid OrganisationId,
    SubsidiaryConflictReason Reason,
    Guid? ParentOrganisationId
);

/// <summary>
/// Why a request item cannot be added to the parent.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SubsidiaryConflictReason
{
    /// <summary>
    /// The subsidiary has a link to another parent in the service that overlaps the joiner date.
    /// </summary>
    [JsonStringEnumMemberName("HAS_ANOTHER_PARENT")]
    HasAnotherParent,

    /// <summary>
    /// The parent has a link as a subsidiary in the service that overlaps the joiner date.
    /// </summary>
    [JsonStringEnumMemberName("PARENT_IS_SUBSIDIARY")]
    ParentIsSubsidiary,

    /// <summary>
    /// The subsidiary has a link as a parent in the service that overlaps the joiner date.
    /// </summary>
    [JsonStringEnumMemberName("SUBSIDIARY_IS_PARENT")]
    SubsidiaryIsParent,
}

/// <summary>
/// What <see cref="ISubsidiaryService.AddAsync"/> did to the link of one request item.
/// </summary>
public enum SubsidiaryStatus
{
    /// <summary>
    /// A new link was stored: there was no current link, or the current link had another parent and
    /// was ended.
    /// </summary>
    Created,

    /// <summary>
    /// The current link already has this parent and joiner date, so nothing was stored.
    /// </summary>
    Unchanged,

    /// <summary>
    /// The current link had this parent and another joiner date: it was ended and a new link was
    /// stored.
    /// </summary>
    Updated,
}
