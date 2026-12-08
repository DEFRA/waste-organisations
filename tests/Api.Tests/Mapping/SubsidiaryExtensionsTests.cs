using System.Text.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

public class SubsidiaryExtensionsTests
{
    private static readonly Guid FirstId = Guid.Parse("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid SecondId = Guid.Parse("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
    private static readonly Guid ThirdId = Guid.Parse("0199c0f6-3b4c-7e5f-9a6b-7d8e9f0a1b2c");
    private static readonly Guid OrganisationTypeId = Guid.NewGuid();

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
            new SubsidiaryConflict(ThirdId, SubsidiaryConflictReason.CircularRelationship, null),
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.HasAnotherParent, SecondId),
        ]);

        var responses = result.ToConflictResponses();

        responses
            .Should()
            .Equal(
                new SubsidiaryConflictResponse { OrganisationId = ThirdId, Reason = "CIRCULAR_RELATIONSHIP" },
                new SubsidiaryConflictResponse
                {
                    OrganisationId = FirstId,
                    Reason = "HAS_ANOTHER_PARENT",
                    ParentOrganisationId = SecondId,
                }
            );
    }

    [Fact]
    public void ToConflictResponses_WhenSerialised_WithNoParentOrganisationId_ShouldOmitIt()
    {
        var result = new SubsidiaryConflicts([
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.CircularRelationship, null),
        ]);

        var json = JsonSerializer.SerializeToElement(result.ToConflictResponses());

        var item = json[0];
        item.TryGetProperty("parentOrganisationId", out _).Should().BeFalse();
        item.GetProperty("organisationId").GetString().Should().Be(FirstId.ToString());
        item.GetProperty("reason").GetString().Should().Be("CIRCULAR_RELATIONSHIP");
    }

    [Fact]
    public void ToConflictResponses_WhenSerialised_WithAParentOrganisationId_ShouldGiveIt()
    {
        var result = new SubsidiaryConflicts([
            new SubsidiaryConflict(FirstId, SubsidiaryConflictReason.HasAnotherParent, SecondId),
        ]);

        var json = JsonSerializer.SerializeToElement(result.ToConflictResponses());

        var item = json[0];
        item.GetProperty("parentOrganisationId").GetString().Should().Be(SecondId.ToString());
        item.GetProperty("reason").GetString().Should().Be("HAS_ANOTHER_PARENT");
    }

    [Fact]
    public void ToSubsidiariesResponse_ShouldKeepTheOrderGiven()
    {
        var second = StoredOrganisation((StoredAddress("12 Harbour Road"), "REGISTERED"));
        var first = StoredOrganisation((StoredAddress("12A High Street"), "REGISTERED"));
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
        var withTwoAddresses = StoredOrganisation(
            (shared, "REGISTERED"),
            (StoredAddress("12 Harbour Road"), "CORRESPONDENCE"),
            (shared, "PRINCIPAL")
        );
        withTwoAddresses.TradingName = "Acme";
        var withNoAddress = StoredOrganisation();
        withNoAddress.Name = "Other Waste Ltd";
        withNoAddress.ValidTo = new DateTime(2026, 7, 2, 10, 15, 30, DateTimeKind.Utc);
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
            Service = "rpd",
            ValidFrom = validFrom,
        };

    private static Address StoredAddress(string addressLine1) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AddressLine1 = addressLine1,
            TownOrCity = "Testville",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
        };

    private static Organisation StoredOrganisation(params (Address Address, string UsageType)[] links)
    {
        var organisation = new Organisation
        {
            Id = Guid.CreateVersion7(),
            Name = "Acme Waste Ltd",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationTypeId = OrganisationTypeId,
            OrganisationType = new OrganisationType { Id = OrganisationTypeId, Code = "LTD" },
        };

        foreach (var (address, usageType) in links)
            organisation.Addresses.Add(
                new OrganisationAddress
                {
                    Id = Guid.CreateVersion7(),
                    Organisation = organisation,
                    Address = address,
                    AddressId = address.Id,
                    UsageType = new AddressUsageType { Id = Guid.NewGuid(), Name = usageType },
                }
            );

        return organisation;
    }
}
