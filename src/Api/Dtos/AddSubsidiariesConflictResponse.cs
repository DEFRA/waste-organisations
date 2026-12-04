using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// Problem details that list every request item that cannot be added as a subsidiary.
/// </summary>
/// <remarks>
/// A type of its own, rather than an extension of <see cref="ProblemDetails"/>, so that the v2
/// OpenAPI document describes <c>subsidiaries</c> (spec 0010, Decisions, "Typed <c>409</c> bodies").
/// </remarks>
public class AddSubsidiariesConflictResponse : ProblemDetails
{
    /// <summary>The request items that cannot be added, in request order, each with its reason.</summary>
    [JsonPropertyName("subsidiaries")]
    public required SubsidiaryConflictResponse[] Subsidiaries { get; init; }
}
