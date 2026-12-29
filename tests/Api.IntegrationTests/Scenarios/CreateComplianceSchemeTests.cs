using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 create of a compliance scheme against the Compose stack, checked through the response and
// the stored row (spec 0017, Tests). Every test that needs an operator creates its own through the v2 POST
public class CreateComplianceSchemeTests : IntegrationTestBase
{
    [Fact]
    public async Task NewScheme_ShouldBeCreatedAndStored()
    {
        var operatorId = await CreateOrganisationAsync();

        var todayBefore = TodayInLondon();
        var response = await PostSchemeAsync(Scheme(operatorId, name: "  Packaging Scheme  "));
        var todayAfter = TodayInLondon();
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created, content);
        var item = JsonNode.Parse(content)!["complianceScheme"]!.AsObject();
        item.Select(member => member.Key)
            .Should()
            .BeEquivalentTo("id", "name", "operatorOrganisationId", "service", "regulatorNation");
        var created = (
            await response.Content.ReadFromJsonAsync<CreateComplianceSchemeResponse>(
                TestContext.Current.CancellationToken
            )
        )!.ComplianceScheme;
        created.Name.Should().Be("Packaging Scheme");
        created.OperatorOrganisationId.Should().Be(operatorId);
        created.Service.Should().Be("RPD");
        item["regulatorNation"]!.GetValue<string>().Should().Be("GB-ENG");
        response.Headers.Location.Should().Be($"/compliance-schemes/{created.Id}");

        var stored = (await StoredSchemesAsync(operatorId)).Should().ContainSingle().Subject;
        stored.Id.Should().Be(created.Id);
        stored.Id.Version.Should().Be(7);
        stored.Name.Should().Be("Packaging Scheme");
        stored.OperatorOrganisationId.Should().Be(operatorId);
        stored.Service.Should().Be("RPD");
        stored.RegulatorNation.Should().Be("GB-ENG");
        stored.ValidFrom.Should().BeOneOf(todayBefore, todayAfter);
        stored.ValidTo.Should().BeNull();
        stored.CreatedAt.Should().NotBe(default);
        stored.UpdatedAt.Should().Be(stored.CreatedAt);
    }

    [Fact]
    public async Task UnknownOperator_ShouldBeBadRequestUnderItsKeyAndStoreNothing()
    {
        var unknownOperatorId = Guid.CreateVersion7();

        var response = await PostSchemeAsync(Scheme(unknownOperatorId));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        var errors = JsonNode.Parse(content)!["errors"]!.AsObject();
        errors.Select(error => error.Key).Should().Equal("complianceScheme.operatorOrganisationId");
        errors["complianceScheme.operatorOrganisationId"]!
            .AsArray()
            .Select(message => message!.GetValue<string>())
            .Should()
            .Equal("No organisation has this id.");
        (await StoredSchemesAsync(unknownOperatorId)).Should().BeEmpty();
    }

    [Fact]
    public async Task ServiceNotKnown_ShouldBeBadRequestUnderItsKeyAndStoreNothing()
    {
        var operatorId = await CreateOrganisationAsync();

        var response = await PostSchemeAsync(Scheme(operatorId, service: "dwt"));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        JsonNode.Parse(content)!["errors"]!
            .AsObject()
            .Select(error => error.Key)
            .Should()
            .Equal("complianceScheme.service");
        (await StoredSchemesAsync(operatorId)).Should().BeEmpty();
    }

    // Read either side of the request, so a run across London midnight still matches
    private static DateOnly TodayInLondon() => new LondonClock(TimeProvider.System).Today;

    private static object Scheme(
        Guid operatorOrganisationId,
        string name = "Packaging Scheme",
        string service = "rpd"
    ) =>
        new
        {
            complianceScheme = new
            {
                name,
                operatorOrganisationId,
                service,
                regulatorNation = "gb-eng",
            },
        };

    private static Task<HttpResponseMessage> PostSchemeAsync(object body) =>
        SendAsync(HttpMethod.Post, Testing.Endpoints.ComplianceSchemes.Post(), JsonContent.Create(body));

    private static async Task<List<ComplianceScheme>> StoredSchemesAsync(Guid operatorOrganisationId)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();

        return await context
            .ComplianceSchemes.AsNoTracking()
            .Where(scheme => scheme.OperatorOrganisationId == operatorOrganisationId)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
