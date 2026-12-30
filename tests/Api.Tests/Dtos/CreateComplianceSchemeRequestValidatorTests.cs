using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Dtos.Validation;

namespace Defra.WasteOrganisations.Api.Tests.Dtos;

// The rules are tested through the validator the endpoint uses, so each test also pins the JSON
// path a client sees as the error key
public class CreateComplianceSchemeRequestValidatorTests
{
    private static ComplianceSchemeRequest Scheme() =>
        new()
        {
            Name = "Acme Compliance Scheme",
            OperatorOrganisationId = "0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d",
            Service = "RPD",
            RegulatorNation = "GB-ENG",
        };

    private static Dictionary<string, string[]> Validate(ComplianceSchemeRequest scheme) =>
        CreateComplianceSchemeRequestValidator.Validate(
            new CreateComplianceSchemeRequest { ComplianceScheme = scheme }
        );

    private static ComplianceSchemeRequest SchemeWith(string member, string? value) =>
        member switch
        {
            "name" => Scheme() with { Name = value },
            "operatorOrganisationId" => Scheme() with { OperatorOrganisationId = value },
            "service" => Scheme() with { Service = value },
            "regulatorNation" => Scheme() with { RegulatorNation = value },
            _ => throw new ArgumentOutOfRangeException(nameof(member), member, null),
        };

    [Fact]
    public void Validate_ValidScheme_ShouldHaveNoErrors()
    {
        Validate(Scheme()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(" 0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d ", " rpd ", " gb-eng ")]
    [InlineData("0199C0F5-9D8C-7B6A-8E4D-3C2B1A0F9E8D", "Rpd", "Gb-Eng")]
    [InlineData("0199c0f59d8c7b6a8e4d3c2b1a0f9e8d", "RPD", "GB-ENG")]
    public void Validate_ValuesInAnotherFormOrCase_ShouldBeAccepted(
        string operatorOrganisationId,
        string service,
        string regulatorNation
    )
    {
        var scheme = Scheme() with
        {
            OperatorOrganisationId = operatorOrganisationId,
            Service = service,
            RegulatorNation = regulatorNation,
        };

        Validate(scheme).Should().BeEmpty();
    }

    [Fact]
    public void Validate_NameOf100And101Characters_ShouldRefuseOnly101()
    {
        Validate(Scheme() with { Name = new string('a', 100) }).Should().BeEmpty();
        Validate(Scheme() with { Name = new string('a', 101) })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["complianceScheme.name"] = ["The name field must be at most 100 characters."],
                }
            );
    }

    [Fact]
    public void Validate_WithoutComplianceScheme_ShouldReportTheMember()
    {
        CreateComplianceSchemeRequestValidator
            .Validate(new CreateComplianceSchemeRequest())
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]> { ["complianceScheme"] = ["The complianceScheme field is required."] }
            );
    }

    // Whitespace counts as missing for the Required attribute, so a blank value gets one message
    [Theory]
    [InlineData("name", null, "The name field is required.")]
    [InlineData("name", " ", "The name field is required.")]
    [InlineData("name", "Acme\0Scheme", "The name field must not contain a null character.")]
    [InlineData("operatorOrganisationId", null, "The operatorOrganisationId field is required.")]
    [InlineData("operatorOrganisationId", " ", "The operatorOrganisationId field is required.")]
    [InlineData("operatorOrganisationId", "not-a-guid", "The operatorOrganisationId field must be a GUID.")]
    [InlineData("service", null, "The service field is required.")]
    [InlineData("service", "dwt", "The service field must be one of RPD.")]
    [InlineData("regulatorNation", null, "The regulatorNation field is required.")]
    [InlineData(
        "regulatorNation",
        "GB-XXX",
        "The regulatorNation field must be one of GB-ENG, GB-SCT, GB-WLS, GB-NIR."
    )]
    public void Validate_OneBrokenRule_ShouldReportItsKeyAndMessage(string member, string? value, string message)
    {
        Validate(SchemeWith(member, value))
            .Should()
            .BeEquivalentTo(new Dictionary<string, string[]> { [$"complianceScheme.{member}"] = [message] });
    }

    [Fact]
    public void Validate_EveryMemberMissing_ShouldReportEveryKey()
    {
        Validate(new ComplianceSchemeRequest())
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["complianceScheme.name"] = ["The name field is required."],
                    ["complianceScheme.operatorOrganisationId"] = ["The operatorOrganisationId field is required."],
                    ["complianceScheme.service"] = ["The service field is required."],
                    ["complianceScheme.regulatorNation"] = ["The regulatorNation field is required."],
                }
            );
    }
}
