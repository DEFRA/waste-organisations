using System.Text.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Mapping;
using Defra.WasteOrganisations.Api.Services;

namespace Defra.WasteOrganisations.Api.Tests.Mapping;

public class ComplianceSchemeExtensionsTests
{
    private static readonly Guid OperatorId = Guid.Parse("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d");
    private static readonly DateOnly ValidFrom = new(2026, 12, 29);

    private static ComplianceSchemeRequest Scheme() =>
        new()
        {
            Name = "Acme Compliance Scheme",
            OperatorOrganisationId = OperatorId.ToString(),
            Service = "RPD",
            RegulatorNation = "GB-ENG",
        };

    private static CreateComplianceSchemeRequest RequestWith(string member, string? value) =>
        new()
        {
            ComplianceScheme = member switch
            {
                "complianceScheme" => null,
                "name" => Scheme() with { Name = value },
                "operatorOrganisationId" => Scheme() with { OperatorOrganisationId = value },
                "service" => Scheme() with { Service = value },
                "regulatorNation" => Scheme() with { RegulatorNation = value },
                _ => throw new ArgumentOutOfRangeException(nameof(member), member, null),
            },
        };

    [Fact]
    public void ToEntity_ShouldTrimTheNameAndStoreTheCodesInUpperCase()
    {
        var request = new CreateComplianceSchemeRequest
        {
            ComplianceScheme = new ComplianceSchemeRequest
            {
                Name = "  Acme Compliance Scheme  ",
                OperatorOrganisationId = $" {OperatorId} ",
                Service = " rpd ",
                RegulatorNation = " gb-eng ",
            },
        };

        var scheme = request.ToEntity(ValidFrom);

        scheme.Id.Version.Should().Be(7);
        scheme.Name.Should().Be("Acme Compliance Scheme");
        scheme.OperatorOrganisationId.Should().Be(OperatorId);
        scheme.Service.Should().Be(WasteServiceCodes.Rpd);
        scheme.RegulatorNation.Should().Be("GB-ENG");
        scheme.ValidFrom.Should().Be(ValidFrom);
        scheme.ValidTo.Should().BeNull();
    }

    [Theory]
    [InlineData("complianceScheme", null)]
    [InlineData("name", null)]
    [InlineData("operatorOrganisationId", "not-a-guid")]
    [InlineData("service", "dwt")]
    [InlineData("regulatorNation", "GB-XXX")]
    public void ToEntity_WithAnUnvalidatedRequest_ShouldThrow(string member, string? value)
    {
        var request = RequestWith(member, value);

        var act = () => request.ToEntity(ValidFrom);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ToResponse_ShouldGiveTheFiveMembers()
    {
        var scheme = new ComplianceScheme
        {
            Id = Guid.Parse("0199c0f5-9d8c-7b6a-8e4d-000000000001"),
            Name = "Acme Compliance Scheme",
            OperatorOrganisationId = OperatorId,
            Service = WasteServiceCodes.Rpd,
            RegulatorNation = "GB-SCT",
            ValidFrom = ValidFrom,
            ValidTo = ValidFrom.AddDays(1),
            CreatedAt = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc),
        };

        var json = JsonSerializer.SerializeToElement(scheme.ToResponse());

        json.EnumerateObject().Select(member => member.Name).Should().Equal("complianceScheme");
        var body = json.GetProperty("complianceScheme");
        body.EnumerateObject()
            .Select(member => member.Name)
            .Should()
            .Equal("id", "name", "operatorOrganisationId", "service", "regulatorNation");
        body.GetProperty("id").GetString().Should().Be(scheme.Id.ToString());
        body.GetProperty("name").GetString().Should().Be("Acme Compliance Scheme");
        body.GetProperty("operatorOrganisationId").GetString().Should().Be(OperatorId.ToString());
        body.GetProperty("service").GetString().Should().Be("RPD");
        body.GetProperty("regulatorNation").GetString().Should().Be("GB-SCT");
    }

    [Fact]
    public void ToNotFoundErrors_ShouldNameTheOperatorMember()
    {
        var errors = new OperatorOrganisationNotFound().ToNotFoundErrors();

        errors
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["complianceScheme.operatorOrganisationId"] = ["No organisation has this id."],
                }
            );
    }
}
