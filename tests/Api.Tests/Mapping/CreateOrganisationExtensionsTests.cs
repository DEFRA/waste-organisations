using System.Text.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using static Defra.WasteOrganisations.Api.Tests.Mapping.StoredOrganisations;
using Address = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Address;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

// An address is stored once and shared (spec 0005, Shared addresses), so the mapping merges request
// items holding the same six normalised parts into one Address and the response splits the
// organisation's links back into one item per Address
public class CreateOrganisationExtensionsTests
{
    private static readonly Guid OrganisationTypeId = Guid.NewGuid();

    private static readonly Dictionary<AddressType, Guid> UsageTypeIds = Enum.GetValues<AddressType>()
        .ToDictionary(kind => kind, _ => Guid.NewGuid());

    private static readonly DateOnly GivenValidFrom = new(2026, 7, 1);

    [Fact]
    public void ToEntity_ShouldGenerateVersion7Ids()
    {
        var organisation = Request(Item([AddressType.Registered]))
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Id.Version.Should().Be(7);
        organisation.Addresses.Should().ContainSingle().Which.Id.Version.Should().Be(7);
        organisation.Addresses[0].Address.Id.Version.Should().Be(7);
    }

    [Fact]
    public void ToEntity_ShouldSetTheOrganisationTypeAndUsageTypeIds()
    {
        var organisation = Request(Item([AddressType.Registered, AddressType.Audit]))
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.OrganisationTypeId.Should().Be(OrganisationTypeId);
        organisation
            .Addresses.Select(link => link.UsageTypeId)
            .Should()
            .Equal(UsageTypeIds[AddressType.Registered], UsageTypeIds[AddressType.Audit]);
        organisation.Addresses.Should().AllSatisfy(link => link.OrganisationId.Should().Be(organisation.Id));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public void ToEntity_ShouldSetTheGivenValidFromOnTheOrganisationAndEveryLink(int addresses, int kindsEach)
    {
        var kinds = new[] { AddressType.Registered, AddressType.Principal };
        var items = Enumerable
            .Range(0, addresses)
            .Select(index => Item([.. kinds.Take(kindsEach)]) with { AddressLine1 = $"{index + 1} High Street" })
            .ToArray();

        var organisation = Request(items).ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.ValidFrom.Should().Be(GivenValidFrom);
        organisation.Addresses.Should().HaveCount(addresses * kindsEach);
        organisation.Addresses.Should().AllSatisfy(link => link.ValidFrom.Should().Be(GivenValidFrom));
    }

    [Fact]
    public void ToEntity_WithTwoItemsHoldingTheSameAddress_ShouldGiveOneAddressAndTheLinksOfBoth()
    {
        var organisation = Request(
                Item([AddressType.Registered, AddressType.Principal]),
                Item([AddressType.Correspondence]),
                Item([AddressType.Audit])
            )
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Addresses.Should().HaveCount(4);
        organisation.Addresses.Select(link => link.Address).Distinct().Should().ContainSingle();
        organisation
            .Addresses.Should()
            .AllSatisfy(link => link.AddressId.Should().Be(organisation.Addresses[0].Address.Id));
        organisation
            .Addresses.Select(link => link.UsageTypeId)
            .Should()
            .Equal(
                UsageTypeIds[AddressType.Registered],
                UsageTypeIds[AddressType.Principal],
                UsageTypeIds[AddressType.Correspondence],
                UsageTypeIds[AddressType.Audit]
            );
    }

    [Fact]
    public void ToEntity_WithBlankAndAbsentAddressLine2AndCounty_ShouldGiveOneAddress()
    {
        var organisation = Request(
                Item([AddressType.Registered]) with
                {
                    AddressLine2 = "   ",
                    County = "",
                },
                Item([AddressType.Correspondence]) with
                {
                    AddressLine2 = null,
                    County = null,
                }
            )
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        var address = organisation.Addresses.Select(link => link.Address).Distinct().Should().ContainSingle().Subject;
        address.AddressLine2.Should().BeNull();
        address.County.Should().BeNull();
    }

    [Fact]
    public void ToEntity_WithWhitespaceOrCaseDifferingInOnePart_ShouldMergeOnlyTheTrimmedEqualOnes()
    {
        var organisation = Request(
                Item([AddressType.Registered]),
                Item([AddressType.Principal]) with
                {
                    AddressLine1 = "  12A High Street  ",
                },
                Item([AddressType.Correspondence]) with
                {
                    AddressLine1 = "12A HIGH STREET",
                }
            )
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        // Trimming makes the first two the same; case is part of the address (spec 0005, Address
        // equality), so the third is another address
        var addresses = organisation.Addresses.Select(link => link.Address).Distinct().ToList();
        addresses.Should().HaveCount(2);
        addresses.Select(a => a.AddressLine1).Should().Equal("12A High Street", "12A HIGH STREET");
    }

    [Theory]
    [InlineData(nameof(AddressRequest.AddressLine1))]
    [InlineData(nameof(AddressRequest.AddressLine2))]
    [InlineData(nameof(AddressRequest.TownOrCity))]
    [InlineData(nameof(AddressRequest.County))]
    [InlineData(nameof(AddressRequest.Postcode))]
    [InlineData(nameof(AddressRequest.CountryIso))]
    public void ToEntity_WithItemsDifferingInOnePart_ShouldGiveTwoAddresses(string part)
    {
        var first = Item([AddressType.Registered]);
        var second = Item([AddressType.Correspondence]);
        second = part switch
        {
            nameof(AddressRequest.AddressLine1) => second with { AddressLine1 = "12 Harbour Road" },
            nameof(AddressRequest.AddressLine2) => second with { AddressLine2 = "Mill Lane" },
            nameof(AddressRequest.TownOrCity) => second with { TownOrCity = "Otherville" },
            nameof(AddressRequest.County) => second with { County = "Testshire" },
            nameof(AddressRequest.Postcode) => second with { Postcode = "AB1 2CE" },
            nameof(AddressRequest.CountryIso) => second with { CountryIso = "IE" },
            _ => throw new ArgumentOutOfRangeException(nameof(part), part, null),
        };

        var organisation = Request(first, second).ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Addresses.Select(link => link.Address).Distinct().Should().HaveCount(2);
    }

    // The postcode alone is normalised (spec 0007, Postcodes), so it merges where the other parts
    // would not
    [Fact]
    public void ToEntity_WithPostcodesDifferingOnlyInCaseOrSpacing_ShouldMergeThem()
    {
        var organisation = Request(
                Item([AddressType.Registered]) with
                {
                    Postcode = "ab12cd",
                },
                Item([AddressType.Principal]) with
                {
                    Postcode = "AB1 2CD",
                }
            )
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        var address = organisation.Addresses.Select(link => link.Address).Distinct().Should().ContainSingle().Subject;
        address.Postcode.Should().Be("AB1 2CD");
    }

    [Fact]
    public void ToEntity_WithNonUkPostcode_ShouldKeepPunctuationAndUpperCase()
    {
        var organisation = Request(Item([AddressType.Registered]) with { CountryIso = "IE", Postcode = " d02  x-285 " })
            .ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Addresses[0].Address.Postcode.Should().Be("D02 X-285");
    }

    [Fact]
    public void ToEntity_ShouldTrimEveryStringAndUpperCaseTheNumberCountryAndPostcode()
    {
        var request = Request(
            new AddressRequest
            {
                AddressTypes = [AddressType.Registered],
                AddressLine1 = " 12A High Street ",
                AddressLine2 = " Mill Lane ",
                TownOrCity = " Testville ",
                County = " Testshire ",
                Postcode = " ab1-2cd ",
                CountryIso = " gb ",
            }
        ) with
        {
            Name = " Acme Waste Ltd ",
            TradingName = " Acme ",
            CompaniesHouseNumber = " sc123456 ",
            RegulatorNation = " GB-SCT ",
        };

        var organisation = request.ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Name.Should().Be("Acme Waste Ltd");
        organisation.TradingName.Should().Be("Acme");
        organisation.CompaniesHouseNumber.Should().Be("SC123456");
        organisation.RegulatorNation.Should().Be("GB-SCT");

        // The expected address leaves the eight old properties null, so the comparison proves
        // nothing is written to them
        var address = organisation.Addresses[0].Address;
        address
            .Should()
            .BeEquivalentTo(
                new Address
                {
                    Id = address.Id,
                    AddressLine1 = "12A High Street",
                    AddressLine2 = "Mill Lane",
                    TownOrCity = "Testville",
                    County = "Testshire",
                    Postcode = "AB1 2CD",
                    CountryIso = "GB",
                }
            );
    }

    [Fact]
    public void ToEntity_WithRegulatorNationInLowerCase_ShouldStoreTheUpperCaseCode()
    {
        var request = Request(Item([AddressType.Registered])) with { RegulatorNation = "gb-wls" };

        var organisation = request.ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.RegulatorNation.Should().Be("GB-WLS");
    }

    [Fact]
    public void ToEntity_ShouldStoreBlankOptionalPartsAsNull()
    {
        var request = Request(Item([AddressType.Principal]) with { AddressLine2 = " ", County = "\t" }) with
        {
            Name = null,
            TradingName = "Acme",
            CompaniesHouseNumber = null,
        };

        var organisation = request.ToEntity(OrganisationTypeId, UsageTypeIds, GivenValidFrom);

        organisation.Name.Should().BeNull();
        organisation.CompaniesHouseNumber.Should().BeNull();

        var address = organisation.Addresses[0].Address;
        address
            .Should()
            .BeEquivalentTo(
                new Address
                {
                    Id = address.Id,
                    AddressLine1 = "12A High Street",
                    TownOrCity = "Testville",
                    Postcode = "AB1 2CD",
                    CountryIso = "GB",
                }
            );
    }

    [Fact]
    public void ToEntity_WithAKindThatHasNoUsageTypeId_ShouldThrow()
    {
        var usageTypeIds = UsageTypeIds
            .Where(pair => pair.Key != AddressType.Audit)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        var act = () => Request(Item([AddressType.Audit])).ToEntity(OrganisationTypeId, usageTypeIds, GivenValidFrom);

        act.Should().Throw<InvalidOperationException>().WithMessage("*AUDIT*");
    }

    [Fact]
    public void ToResponse_WithTwoLinksToOneAddress_ShouldGiveOneItemWithBothKindsInOrder()
    {
        var shared = StoredAddress("12A High Street");
        var other = StoredAddress("12 Harbour Road");
        var organisation = OrganisationWithAddresses(
            (shared, "REGISTERED"),
            (other, "CORRESPONDENCE"),
            (shared, "PRINCIPAL")
        );

        var addresses = organisation.ToResponse().Organisation.Addresses;

        addresses.Should().HaveCount(2);
        addresses[0].AddressTypes.Should().Equal(AddressType.Registered, AddressType.Principal);
        addresses[0].AddressLine1.Should().Be("12A High Street");
        addresses[1].AddressTypes.Should().Equal(AddressType.Correspondence);
        addresses[1].AddressLine1.Should().Be("12 Harbour Road");
    }

    [Fact]
    public void ToResponse_ShouldMapTheOrganisationAndTheGdsAddress()
    {
        var createdAt = new DateTime(2026, 11, 2, 10, 15, 30, 123, DateTimeKind.Utc);
        var stored = StoredAddress("12A High Street");
        stored.AddressLine2 = "Mill Lane";
        stored.County = "Testshire";
        var validFrom = new DateOnly(2026, 11, 2);
        var organisation = OrganisationWithAddresses((stored, "REGISTERED"));
        organisation.ValidFrom = validFrom;
        organisation.CreatedAt = createdAt;
        organisation.UpdatedAt = createdAt;

        var response = organisation.ToResponse().Organisation;

        response.Id.Should().Be(organisation.Id);
        response.Name.Should().Be("Acme Waste Ltd");
        response.CompaniesHouseNumber.Should().Be("12345678");
        response.RegulatorNation.Should().Be(RegulatorNation.England);
        response.OrganisationType.Should().Be("LTD");
        response.ValidFrom.Should().Be(validFrom);
        response.ValidTo.Should().BeNull();
        response.CreatedAt.Should().Be(new DateTimeOffset(createdAt));
        response.UpdatedAt.Should().Be(new DateTimeOffset(createdAt));
        response
            .Addresses.Should()
            .ContainSingle()
            .Which.Should()
            .BeEquivalentTo(
                new AddressResponse
                {
                    AddressTypes = [AddressType.Registered],
                    AddressLine1 = "12A High Street",
                    AddressLine2 = "Mill Lane",
                    TownOrCity = "Testville",
                    County = "Testshire",
                    Postcode = "AB1 2CD",
                    CountryIso = "GB",
                }
            );
    }

    [Fact]
    public void ToResponse_WithAValidTo_ShouldCopyTheDate()
    {
        var validTo = new DateOnly(2026, 12, 31);
        var organisation = OrganisationWithAddresses((StoredAddress("12A High Street"), "REGISTERED"));
        organisation.ValidTo = validTo;

        organisation.ToResponse().Organisation.ValidTo.Should().Be(validTo);
    }

    [Fact]
    public void ToResponse_WithAnUnspecifiedKind_ShouldTreatTheTimestampAsUtc()
    {
        var organisation = OrganisationWithAddresses((StoredAddress("12A High Street"), "REGISTERED"));
        organisation.CreatedAt = new DateTime(2026, 11, 2, 10, 15, 30, DateTimeKind.Unspecified);

        organisation
            .ToResponse()
            .Organisation.CreatedAt.Should()
            .Be(new DateTimeOffset(2026, 11, 2, 10, 15, 30, TimeSpan.Zero));
    }

    [Fact]
    public void ToResponse_WithoutTheOrganisationType_ShouldThrow()
    {
        var organisation = OrganisationWithAddresses((StoredAddress("12A High Street"), "REGISTERED"));
        organisation.OrganisationType = null;

        var act = () => organisation.ToResponse();

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ToResponse_WhenSerialised_ShouldOmitNullMembers()
    {
        var organisation = OrganisationWithAddresses((StoredAddress("12 Harbour Road"), "PRINCIPAL"));
        organisation.Name = null;
        organisation.CompaniesHouseNumber = null;
        organisation.TradingName = "Acme";

        var json = JsonSerializer.SerializeToElement(organisation.ToResponse());

        var body = json.GetProperty("organisation");
        body.TryGetProperty("name", out _).Should().BeFalse();
        body.TryGetProperty("companiesHouseNumber", out _).Should().BeFalse();
        body.TryGetProperty("validTo", out _).Should().BeFalse();
        body.GetProperty("tradingName").GetString().Should().Be("Acme");
        body.GetProperty("regulatorNation").GetString().Should().Be("GB-ENG");

        var address = body.GetProperty("addresses")[0];
        foreach (var absent in new[] { "addressLine", "addressLine2", "county" })
            address.TryGetProperty(absent, out _).Should().BeFalse(absent);
        address.GetProperty("addressTypes")[0].GetString().Should().Be("PRINCIPAL");
        address.GetProperty("addressLine1").GetString().Should().Be("12 Harbour Road");
        address.GetProperty("townOrCity").GetString().Should().Be("Testville");
        address.GetProperty("postcode").GetString().Should().Be("AB1 2CD");
        address.GetProperty("countryIso").GetString().Should().Be("GB");
    }

    private static OrganisationRequest Request(params AddressRequest[] items) =>
        new()
        {
            Name = "Acme Waste Ltd",
            CompaniesHouseNumber = "12345678",
            RegulatorNation = "GB-ENG",
            OrganisationType = "LTD",
            Addresses = [.. items],
        };

    private static AddressRequest Item(List<AddressType> addressTypes) =>
        new()
        {
            AddressTypes = addressTypes,
            AddressLine1 = "12A High Street",
            TownOrCity = "Testville",
            Postcode = "AB1 2CD",
            CountryIso = "GB",
        };
}
