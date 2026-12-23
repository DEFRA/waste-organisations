using System.Text.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using static Defra.WasteOrganisations.Api.Tests.Mapping.StoredOrganisations;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

public class SubsidiaryExtensionsTests
{
    private static readonly Guid FirstId = Guid.Parse("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid SecondId = Guid.Parse("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
    private static readonly Guid ThirdId = Guid.Parse("0199c0f6-3b4c-7e5f-9a6b-7d8e9f0a1b2c");

    [Fact]
    public void ToSubsidiariesToAdd_ShouldKeepRequestOrder()
    {
        var request = Request(
            (SecondId.ToString(), "2026-10-15"),
            (FirstId.ToString(), "2026-09-01"),
            (ThirdId.ToString(), "2027-01-31")
        );

        var subsidiaries = request.ToSubsidiariesToAdd();

        subsidiaries
            .Should()
            .Equal(
                new SubsidiaryToAdd(SecondId, new DateOnly(2026, 10, 15)),
                new SubsidiaryToAdd(FirstId, new DateOnly(2026, 9, 1)),
                new SubsidiaryToAdd(ThirdId, new DateOnly(2027, 1, 31))
            );
    }

    [Fact]
    public void ToSubsidiariesToAdd_WithOuterSpaces_ShouldParseBothValues()
    {
        var request = Request(($"  {FirstId}  ", " 2026-09-01 "));

        var subsidiaries = request.ToSubsidiariesToAdd();

        subsidiaries.Should().Equal(new SubsidiaryToAdd(FirstId, new DateOnly(2026, 9, 1)));
    }

    [Fact]
    public void ToSubsidiariesToAdd_WithNoSubsidiaries_ShouldThrow()
    {
        var request = new AddSubsidiariesRequest { Subsidiaries = null };

        var act = () => request.ToSubsidiariesToAdd();

        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("not-a-guid", "2026-09-01")]
    [InlineData("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10", "01/09/2026")]
    public void ToSubsidiariesToAdd_WithAnUnparsableItem_ShouldThrow(string organisationId, string joinerDate)
    {
        var request = Request((organisationId, joinerDate));

        var act = () => request.ToSubsidiariesToAdd();

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ToResponse_ShouldKeepOrderAndGiveTheJoinerDateAndStatusOfEachLink()
    {
        var result = new SubsidiariesAdded([
            new AddedSubsidiary(Link(SecondId, new DateOnly(2026, 10, 15)), SubsidiaryStatus.Created),
            new AddedSubsidiary(Link(FirstId, new DateOnly(2026, 9, 1)), SubsidiaryStatus.Created),
        ]);

        var response = result.ToResponse();

        response
            .Subsidiaries.Should()
            .Equal(
                new SubsidiaryResponse
                {
                    OrganisationId = SecondId,
                    JoinerDate = new DateOnly(2026, 10, 15),
                    Status = "CREATED",
                },
                new SubsidiaryResponse
                {
                    OrganisationId = FirstId,
                    JoinerDate = new DateOnly(2026, 9, 1),
                    Status = "CREATED",
                }
            );
    }

    [Fact]
    public void ToResponse_WhenSerialised_WithNoExternalSubsidiaryId_ShouldOmitIt()
    {
        var result = new SubsidiariesAdded([
            new AddedSubsidiary(Link(FirstId, new DateOnly(2026, 9, 1)), SubsidiaryStatus.Created),
        ]);

        var json = JsonSerializer.SerializeToElement(result.ToResponse());

        var item = json.GetProperty("subsidiaries")[0];
        item.TryGetProperty("externalSubsidiaryId", out _).Should().BeFalse();
        item.GetProperty("organisationId").GetString().Should().Be(FirstId.ToString());
        item.GetProperty("joinerDate").GetString().Should().Be("2026-09-01");
        item.GetProperty("status").GetString().Should().Be("CREATED");
    }

    [Fact]
    public void ToResponse_WhenSerialised_WithAnExternalSubsidiaryId_ShouldGiveIt()
    {
        var link = Link(FirstId, new DateOnly(2026, 9, 1));
        link.ExternalSubsidiaryId = "EXT-001";
        var result = new SubsidiariesAdded([new AddedSubsidiary(link, SubsidiaryStatus.Created)]);

        var json = JsonSerializer.SerializeToElement(result.ToResponse());

        json.GetProperty("subsidiaries")[0].GetProperty("externalSubsidiaryId").GetString().Should().Be("EXT-001");
    }

    [Fact]
    public void ToNotFoundErrors_ShouldKeyOnlyTheItemsOfTheMissingIds()
    {
        var subsidiaries = new[]
        {
            new SubsidiaryToAdd(FirstId, new DateOnly(2026, 9, 1)),
            new SubsidiaryToAdd(SecondId, new DateOnly(2026, 9, 1)),
            new SubsidiaryToAdd(ThirdId, new DateOnly(2026, 9, 1)),
        };
        var result = new SubsidiaryOrganisationsNotFound([FirstId, ThirdId]);

        var errors = result.ToNotFoundErrors(subsidiaries);

        errors
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["subsidiaries[0].organisationId"] = ["No organisation has this id."],
                    ["subsidiaries[2].organisationId"] = ["No organisation has this id."],
                }
            );
    }

    [Fact]
    public void ToConflictResponses_ShouldKeepOrderAndGiveTheWireValueOfEachReason()
    {
        var result = new SubsidiaryConflicts([
            new SubsidiaryConflict(ThirdId, SubsidiaryConflictReason.SubsidiaryIsParent, null),
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.ParentIsSubsidiary, SecondId),
            new SubsidiaryConflict(SecondId, SubsidiaryConflictReason.ParentIsSubsidiary, ThirdId),
        ]);

        var responses = result.ToConflictResponses();

        responses
            .Should()
            .Equal(
                new SubsidiaryConflictResponse { OrganisationId = ThirdId, Reason = "SUBSIDIARY_IS_PARENT" },
                new SubsidiaryConflictResponse
                {
                    OrganisationId = FirstId,
                    Reason = "PARENT_IS_SUBSIDIARY",
                    ParentOrganisationId = SecondId,
                },
                new SubsidiaryConflictResponse
                {
                    OrganisationId = SecondId,
                    Reason = "PARENT_IS_SUBSIDIARY",
                    ParentOrganisationId = ThirdId,
                }
            );
    }

    [Fact]
    public void ToConflictResponses_WhenSerialised_WithNoParentOrganisationId_ShouldOmitIt()
    {
        var result = new SubsidiaryConflicts([
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.SubsidiaryIsParent, null),
        ]);

        var json = JsonSerializer.SerializeToElement(result.ToConflictResponses());

        var item = json[0];
        item.TryGetProperty("parentOrganisationId", out _).Should().BeFalse();
        item.GetProperty("organisationId").GetString().Should().Be(FirstId.ToString());
        item.GetProperty("reason").GetString().Should().Be("SUBSIDIARY_IS_PARENT");
    }

    [Fact]
    public void ToConflictResponses_WhenSerialised_WithAParentOrganisationId_ShouldGiveIt()
    {
        var result = new SubsidiaryConflicts([
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.ParentIsSubsidiary, SecondId),
        ]);

        var json = JsonSerializer.SerializeToElement(result.ToConflictResponses());

        var item = json[0];
        item.GetProperty("parentOrganisationId").GetString().Should().Be(SecondId.ToString());
        item.GetProperty("reason").GetString().Should().Be("PARENT_IS_SUBSIDIARY");
    }

    [Fact]
    public void ToSubsidiariesResponse_ShouldKeepTheOrderGiven()
    {
        var second = OrganisationWithAddresses((StoredAddress("12 Harbour Road"), "REGISTERED"));
        var first = OrganisationWithAddresses((StoredAddress("12A High Street"), "REGISTERED"));
        second.Id = SecondId;
        first.Id = FirstId;

        var response = new[] { second, first }.ToSubsidiariesResponse();

        response.Subsidiaries.Select(item => item.Id).Should().Equal(SecondId, FirstId);
    }

    [Fact]
    public void ToSubsidiariesResponse_WithNoOrganisations_ShouldGiveAnEmptyArray()
    {
        var response = Array.Empty<Organisation>().ToSubsidiariesResponse();

        response.Subsidiaries.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void ToSubsidiariesResponse_ShouldGiveTheDetailsItemOfEachOrganisation()
    {
        var shared = StoredAddress("12A High Street");
        var withTwoAddresses = OrganisationWithAddresses(
            (shared, "REGISTERED"),
            (StoredAddress("12 Harbour Road"), "CORRESPONDENCE"),
            (shared, "PRINCIPAL")
        );
        withTwoAddresses.TradingName = "Acme";
        var withNoAddress = OrganisationWithAddresses();
        withNoAddress.Name = "Other Waste Ltd";
        withNoAddress.ValidTo = new DateOnly(2026, 7, 2);
        var organisations = new[] { withTwoAddresses, withNoAddress };

        var response = organisations.ToSubsidiariesResponse();

        response.Subsidiaries.Should().HaveCount(2);
        response.Subsidiaries[0].Should().BeEquivalentTo(withTwoAddresses.ToDetailsItem());
        response.Subsidiaries[1].Should().BeEquivalentTo(withNoAddress.ToDetailsItem());
    }

    private static AddSubsidiariesRequest Request(params (string OrganisationId, string JoinerDate)[] items) =>
        new()
        {
            Subsidiaries = items
                .Select(item => new SubsidiaryRequest
                {
                    OrganisationId = item.OrganisationId,
                    JoinerDate = item.JoinerDate,
                })
                .ToList(),
        };

    private static Subsidiary Link(Guid childOrganisationId, DateOnly validFrom) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = Guid.CreateVersion7(),
            ChildOrganisationId = childOrganisationId,
            Service = WasteServiceCodes.Rpd,
            ValidFrom = validFrom,
        };
}
