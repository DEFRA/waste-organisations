using System.ComponentModel.DataAnnotations;
using Defra.WasteOrganisations.Api.Data.Postgres;

namespace Defra.WasteOrganisations.Api.Dtos.Attributes;

/// <summary>
/// Accepts a string that, once trimmed, <see cref="WasteServiceCodes.Find"/> resolves to one of the
/// codes in <see cref="WasteServiceCodes.All"/>, so case is ignored (spec 0017, Decisions). A null
/// passes, so that <see cref="RequiredAttribute"/> alone reports a missing value.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class WasteServiceCodeAttribute()
    : ValidationAttribute(() => $"The {{0}} field must be one of {string.Join(", ", WasteServiceCodes.All)}.")
{
    public override bool IsValid(object? value) =>
        value is null || (value is string s && WasteServiceCodes.Find(s.Trim()) is not null);
}
