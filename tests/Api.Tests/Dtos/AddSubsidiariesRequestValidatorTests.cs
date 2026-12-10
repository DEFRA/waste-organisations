using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Dtos.Validation;

namespace Defra.WasteOrganisations.Api.Tests.Dtos;

// The rules are tested through the validator the endpoint uses, so each test also pins the JSON
// path a client sees as the error key
public class AddSubsidiariesRequestValidatorTests
{
    private static readonly Guid ParentId = Guid.Parse("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d");
    private const string FirstId = "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10";
    private const string SecondId = "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b";

    private static SubsidiaryRequest Subsidiary(string? organisationId = FirstId, string? joinerDate = "2026-09-01") =>
        new() { OrganisationId = organisationId, JoinerDate = joinerDate };

    private static Dictionary<string, string[]> Validate(params SubsidiaryRequest[] subsidiaries) =>
        AddSubsidiariesRequestValidator.Validate(
            new AddSubsidiariesRequest { Subsidiaries = [.. subsidiaries] },
            ParentId
        );

    private static SubsidiaryRequest[] ValidSubsidiaries(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Subsidiary(Guid.CreateVersion7().ToString(), "2026-09-01"))];

    private static readonly Dictionary<string, string[]> LimitError = new()
    {
        ["subsidiaries"] = ["The subsidiaries field must hold at most 100 items."],
    };

    [Fact]
    public void Validate_OneHundredValidItems_ShouldHaveNoErrors()
    {
        Validate(ValidSubsidiaries(100)).Should().BeEmpty();
    }

    [Fact]
    public void Validate_OneHundredAndOneValidItems_ShouldReportTheLimitOnly()
    {
        Validate(ValidSubsidiaries(101)).Should().BeEquivalentTo(LimitError);
    }

    [Fact]
    public void Validate_OneHundredAndOneInvalidItems_ShouldReportTheLimitOnly()
    {
        SubsidiaryRequest?[] invalidItems =
        [
            Subsidiary(organisationId: "not-a-guid"),
            Subsidiary(joinerDate: null),
            Subsidiary(FirstId),
            Subsidiary(ParentId.ToString()),
            null,
        ];
        // One item is null on purpose: a JSON null binds as null although the list type does not allow it
        var subsidiaries = Enumerable.Range(0, 101).Select(index => invalidItems[index % invalidItems.Length]!);

        Validate([.. subsidiaries]).Should().BeEquivalentTo(LimitError);
    }

    [Fact]
    public void Validate_OneHundredItemsWithOneInvalid_ShouldReportThatItemOnly()
    {
        var subsidiaries = ValidSubsidiaries(100);
        subsidiaries[99] = subsidiaries[99] with { JoinerDate = "2026-13-01" };

        Validate(subsidiaries)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries[99].joinerDate"] = ["The joinerDate field must be a date in the form YYYY-MM-DD."],
                }
            );
    }

    [Fact]
    public void Validate_TwoValidItems_ShouldHaveNoErrors()
    {
        Validate(Subsidiary(FirstId, "2026-09-01"), Subsidiary(SecondId, "2026-10-15")).Should().BeEmpty();
    }

    [Fact]
    public void Validate_SubsidiariesMissingEmptyOrHoldingNull_ShouldReportTheMember()
    {
        AddSubsidiariesRequestValidator
            .Validate(new AddSubsidiariesRequest(), ParentId)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]> { ["subsidiaries"] = ["The subsidiaries field is required."] }
            );
        Validate()
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries"] = ["The subsidiaries field must hold at least one item."],
                }
            );
        // A JSON null item binds as null although the list type does not allow it
        AddSubsidiariesRequestValidator
            .Validate(new AddSubsidiariesRequest { Subsidiaries = [null!] }, ParentId)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]> { ["subsidiaries[0]"] = ["The subsidiary must not be null."] }
            );
    }

    // Whitespace counts as missing for the Required attribute, so a blank id gets one message
    [Theory]
    [InlineData(null, "The organisationId field is required.")]
    [InlineData(" ", "The organisationId field is required.")]
    [InlineData("not-a-guid", "The organisationId field must be a GUID.")]
    public void Validate_OrganisationIdMissingBlankOrNotAGuid_ShouldReportOneMessage(
        string? organisationId,
        string message
    )
    {
        Validate(Subsidiary(organisationId: organisationId))
            .Should()
            .BeEquivalentTo(new Dictionary<string, string[]> { ["subsidiaries[0].organisationId"] = [message] });
    }

    [Fact]
    public void Validate_OrganisationIdOfTheParent_ShouldReportTheItem()
    {
        Validate(Subsidiary(FirstId), Subsidiary(ParentId.ToString()))
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries[1].organisationId"] =
                    [
                        "The organisationId field must not be the id of the parent organisation.",
                    ],
                }
            );
    }

    // The ids are compared as GUIDs, so another written form of an earlier id repeats it
    [Theory]
    [InlineData(FirstId)]
    [InlineData("0199C0F6-1F7A-7C8E-9F3A-5B2D8C4E7A10")]
    [InlineData("0199c0f61f7a7c8e9f3a5b2d8c4e7a10")]
    public void Validate_OrganisationIdRepeated_ShouldReportTheLaterItemOnly(string repeat)
    {
        Validate(Subsidiary(FirstId), Subsidiary(SecondId), Subsidiary(repeat))
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries[2].organisationId"] = ["The organisationId field must not repeat an earlier item."],
                }
            );
    }

    [Theory]
    [InlineData(null, "The joinerDate field is required.")]
    [InlineData(" ", "The joinerDate field is required.")]
    [InlineData("2026-13-01", "The joinerDate field must be a date in the form YYYY-MM-DD.")]
    [InlineData("01/09/2026", "The joinerDate field must be a date in the form YYYY-MM-DD.")]
    [InlineData("2026-09-01T00:00:00Z", "The joinerDate field must be a date in the form YYYY-MM-DD.")]
    public void Validate_JoinerDateMissingOrNotADate_ShouldReportOneMessage(string? joinerDate, string message)
    {
        Validate(Subsidiary(joinerDate: joinerDate))
            .Should()
            .BeEquivalentTo(new Dictionary<string, string[]> { ["subsidiaries[0].joinerDate"] = [message] });
    }

    [Fact]
    public void Validate_FailuresInTwoItems_ShouldReportEveryKey()
    {
        var errors = Validate(
            Subsidiary(organisationId: null, joinerDate: "2026-13-01"),
            Subsidiary(FirstId),
            Subsidiary(SecondId, joinerDate: null)
        );

        errors
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries[0].organisationId"] = ["The organisationId field is required."],
                    ["subsidiaries[0].joinerDate"] = ["The joinerDate field must be a date in the form YYYY-MM-DD."],
                    ["subsidiaries[2].joinerDate"] = ["The joinerDate field is required."],
                }
            );
    }

    [Theory]
    [InlineData("0199C0F6-1F7A-7C8E-9F3A-5B2D8C4E7A10")]
    [InlineData("0199c0f61f7a7c8e9f3a5b2d8c4e7a10")]
    public void Validate_OrganisationIdInUpperCaseOrWithoutHyphens_ShouldBeAccepted(string organisationId)
    {
        Validate(Subsidiary(organisationId: organisationId)).Should().BeEmpty();
    }

    [Fact]
    public void Validate_ValuesWithOuterSpaces_ShouldBeAccepted()
    {
        Validate(Subsidiary($" {FirstId} ", " 2026-09-01 ")).Should().BeEmpty();
    }
}
