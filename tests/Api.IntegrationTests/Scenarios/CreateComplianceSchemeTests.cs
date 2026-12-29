using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 create of a compliance scheme against the Compose stack, checked through the response and
// the stored row (spec 0017, Tests). Every test creates its own operator through the v2 POST
public class CreateComplianceSchemeTests : IntegrationTestBase
{
    [Fact]
    public async Task NewScheme_ShouldBeCreatedAndStored()
    {
        var operatorId = await CreateOrganisationAsync();
        var body = new
        {
            complianceScheme = new
            {
                name = "  Packaging Scheme  ",
                operatorOrganisationId = operatorId,
                service = "rpd",
                regulatorNation = "gb-eng",
            },
        };

        var todayBefore = TodayInLondon();
        var response = await PostSchemeAsync(body);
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
