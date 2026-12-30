using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Dtos.Validation;

namespace Defra.WasteOrganisations.Api.Tests.Dtos;

// The rules are tested through the validator the endpoint uses, so each test also pins the JSON
// path a client sees as the error key
public class BulkGetOrganisationsRequestValidatorTests
{
    private const string FirstId = "0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10";
    private const string SecondId = "0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b";

    private static Dictionary<string, string[]> Validate(params string?[] organisationIds) =>
        BulkGetOrganisationsRequestValidator.Validate(
            new BulkGetOrganisationsRequest { OrganisationIds = [.. organisationIds] }
        );

    private static string?[] ValidIds(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7().ToString())];

    private static readonly Dictionary<string, string[]> LimitError = new()
    {
        ["organisationIds"] = ["The organisationIds field must hold at most 100 items."],
    };

    private static string?[] InvalidIds(int count)
    {
        string?[] invalidItems = [null, " ", "not-a-guid"];
        return [.. Enumerable.Range(0, count).Select(index => invalidItems[index % invalidItems.Length])];
    }

    public static TheoryData<string?[]> AcceptedIds =>
        new(
            [FirstId, SecondId],
            ValidIds(100),
            ["0199C0F6-1F7A-7C8E-9F3A-5B2D8C4E7A10"],
            ["0199c0f61f7a7c8e9f3a5b2d8c4e7a10"],
            [" 0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10 "],
            [FirstId, SecondId, FirstId.ToUpperInvariant()]
        );

    public static TheoryData<string?[]> OneHundredAndOneIds => new(ValidIds(101), InvalidIds(101));

    [Theory]
    [MemberData(nameof(AcceptedIds))]
    public void Validate_AcceptedIds_ShouldHaveNoErrors(string?[] organisationIds)
    {
        Validate(organisationIds).Should().BeEmpty();
    }

    [Fact]
    public void Validate_OrganisationIdsMissing_ShouldReportTheMember()
    {
        BulkGetOrganisationsRequestValidator
            .Validate(new BulkGetOrganisationsRequest())
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]> { ["organisationIds"] = ["The organisationIds field is required."] }
            );
    }

    [Fact]
    public void Validate_OrganisationIdsEmpty_ShouldReportTheMember()
    {
        Validate()
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["organisationIds"] = ["The organisationIds field must hold at least one item."],
                }
            );
    }

    [Theory]
    [InlineData(null, "The organisation id is required.")]
    [InlineData("", "The organisation id is required.")]
    [InlineData(" ", "The organisation id is required.")]
    [InlineData("not-a-guid", "The organisation id must be a GUID.")]
    public void Validate_ItemNullBlankOrNotAGuid_ShouldReportOneMessage(string? organisationId, string message)
    {
        Validate(FirstId, organisationId)
            .Should()
            .BeEquivalentTo(new Dictionary<string, string[]> { ["organisationIds[1]"] = [message] });
    }

    [Fact]
    public void Validate_FailuresInTwoItems_ShouldReportEveryKey()
    {
        Validate(null, FirstId, "not-a-guid")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["organisationIds[0]"] = ["The organisation id is required."],
                    ["organisationIds[2]"] = ["The organisation id must be a GUID."],
                }
            );
    }

    [Theory]
    [MemberData(nameof(OneHundredAndOneIds))]
    public void Validate_OneHundredAndOneIds_ShouldReportTheLimitOnly(string?[] organisationIds)
    {
        Validate(organisationIds).Should().BeEquivalentTo(LimitError);
    }

    [Fact]
    public void ParseOrganisationIds_AcceptedRequest_ShouldReturnTheIdsInTheOrderSent()
    {
        var request = new BulkGetOrganisationsRequest
        {
            OrganisationIds = [SecondId, $" {FirstId.ToUpperInvariant()} ", SecondId.Replace("-", "")],
        };

        request.ParseOrganisationIds().Should().Equal(Guid.Parse(SecondId), Guid.Parse(FirstId), Guid.Parse(SecondId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    public void ParseOrganisationIds_ItemNotAGuid_ShouldThrow(string? organisationId)
    {
        var request = new BulkGetOrganisationsRequest { OrganisationIds = [FirstId, organisationId] };

        request.Invoking(r => r.ParseOrganisationIds()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ParseOrganisationIds_OrganisationIdsMissing_ShouldThrow()
    {
        new BulkGetOrganisationsRequest()
            .Invoking(r => r.ParseOrganisationIds())
            .Should()
            .Throw<InvalidOperationException>();
    }
}
