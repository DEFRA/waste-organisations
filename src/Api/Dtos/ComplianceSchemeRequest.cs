using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Defra.WasteOrganisations.Api.Dtos.Attributes;

namespace Defra.WasteOrganisations.Api.Dtos;

/// <summary>
/// A compliance scheme to create. Every member is required and bound as a string, and every string
/// is trimmed before it is validated and stored, so a value in the wrong format is a validation
/// error under its JSON path and not an unreadable body. The one exception is the length of
/// <c>name</c>, which counts the value as sent, before it is trimmed.
/// </summary>
public record ComplianceSchemeRequest : IValidatableObject
{
    // The JSON member names, shared by the attributes and the validation rules so an error key or
    // message cannot name a member the wire does not have
    internal const string NameMember = "name";
    internal const string OperatorOrganisationIdMember = "operatorOrganisationId";
    internal const string ServiceMember = "service";
    internal const string RegulatorNationMember = "regulatorNation";

    internal const int MaxNameLength = 100;

    /// <summary>
    /// The name of the scheme. Must not be blank or hold a null character, and at most 100 characters.
    /// </summary>
    [JsonPropertyName(NameMember)]
    [Required]
    [MaxLength(MaxNameLength, ErrorMessage = "The {0} field must be at most {1} characters.")]
    public string? Name { get; init; }

    /// <summary>The id of the stored organisation that operates the scheme, as a GUID.</summary>
    [JsonPropertyName(OperatorOrganisationIdMember)]
    [Required]
    public string? OperatorOrganisationId { get; init; }

    /// <summary>
    /// The waste service the scheme is for, one of the service codes, today <c>RPD</c>, in any case.
    /// </summary>
    [JsonPropertyName(ServiceMember)]
    [Required]
    [WasteServiceCode]
    public string? Service { get; init; }

    /// <summary>
    /// The nation whose regulator the scheme deals with, in any case: <c>GB-ENG</c>,
    /// <c>GB-SCT</c>, <c>GB-WLS</c> or <c>GB-NIR</c>.
    /// </summary>
    [JsonPropertyName(RegulatorNationMember)]
    [Required]
    [JsonEnumValue<RegulatorNation>]
    public string? RegulatorNation { get; init; }

    internal Guid? ParseOperatorOrganisationId() =>
        Guid.TryParse(OperatorOrganisationId?.Trim(), out var id) ? id : null;

    // A missing or blank value is already reported by its Required attribute
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Postgres cannot store a null character in text, so the save would fail with a 500
        // (spec 0017, Decisions, "Null character in name")
        if (Name?.Contains('\0') == true)
            yield return new ValidationResult(
                $"The {NameMember} field must not contain a null character.",
                [NameMember]
            );

        if (!string.IsNullOrWhiteSpace(OperatorOrganisationId) && ParseOperatorOrganisationId() is null)
            yield return new ValidationResult(
                $"The {OperatorOrganisationIdMember} field must be a GUID.",
                [OperatorOrganisationIdMember]
            );
    }
}
