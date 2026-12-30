using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using static Defra.WasteOrganisations.Api.Tests.Mapping.StoredOrganisations;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

public class BulkGetOrganisationsExtensionsTests
{
    private static readonly Guid FoundId = Guid.Parse("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid UnknownId = Guid.Parse("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");

    [Fact]
    public void ToBulkGetResponse_ShouldGiveTheDetailsItemOfEachOrganisationInTheOrderGiven()
    {
        var second = OrganisationWithAddresses((StoredAddress("12 Harbour Road"), "REGISTERED"));
        var first = OrganisationWithAddresses((StoredAddress("12A High Street"), "REGISTERED"));
        second.Id = UnknownId;
        first.Id = FoundId;

        var response = new[] { second, first }.ToBulkGetResponse();

        response.Organisations.Select(item => item.Id).Should().Equal(UnknownId, FoundId);
        response.Organisations[0].Should().BeEquivalentTo(second.ToDetailsItem());
        response.Organisations[1].Should().BeEquivalentTo(first.ToDetailsItem());
    }

    [Fact]
    public void ToNotFoundErrors_WithAnUnknownIdSentTwice_ShouldKeyEveryPositionOfItAndNoOther()
    {
        var organisationIds = new BulkGetOrganisationsRequest
        {
            OrganisationIds = [UnknownId.ToString(), FoundId.ToString(), UnknownId.ToString().ToUpperInvariant()],
        }.ParseOrganisationIds();
        var result = new OrganisationsNotFound([UnknownId]);

        var errors = result.ToNotFoundErrors(organisationIds);

        errors
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["organisationIds[0]"] = ["No organisation has this id."],
                    ["organisationIds[2]"] = ["No organisation has this id."],
                }
            );
    }
}
