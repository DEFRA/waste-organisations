using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

// The v2 bulk read against the Compose stack (spec 0018, Tests)
public class BulkGetOrganisationsTests : IntegrationTestBase
{
    [Fact]
    public async Task IdsInDescendingOrderOneRepeated_ShouldReturnEachOnceInIdOrder()
    {
        var inIdOrder = InPostgresUuidOrder(await CreateOrganisationAsync(), await CreateOrganisationAsync());

        var response = await BulkGetAsync(inIdOrder[1], inIdOrder[0], inIdOrder[1]);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK, content);
        var organisations = (
            await response.Content.ReadFromJsonAsync<BulkGetOrganisationsResponse>(
                TestContext.Current.CancellationToken
            )
        )!.Organisations;
        organisations.Select(organisation => organisation.Id).Should().Equal(inIdOrder);
        organisations
            .Should()
            .BeEquivalentTo(
                [await GetOrganisationAsync(inIdOrder[0]), await GetOrganisationAsync(inIdOrder[1])],
                options => options.WithStrictOrdering()
            );
    }

    [Fact]
    public async Task OneIdUnknown_ShouldBeValidationProblemAtItsPositionWithNoOrganisations()
    {
        var storedId = await CreateOrganisationAsync();

        var response = await BulkGetAsync(storedId, Guid.CreateVersion7());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        var body = JsonNode.Parse(content)!.AsObject();
        var errors = body["errors"]!.AsObject();
        errors.Select(error => error.Key).Should().Equal("organisationIds[1]");
        errors["organisationIds[1]"]!
            .AsArray()
            .Select(message => message!.GetValue<string>())
            .Should()
            .Equal("No organisation has this id.");
        body.Should().NotContainKey("organisations");
    }

    private static Task<HttpResponseMessage> BulkGetAsync(params Guid[] organisationIds) =>
        SendAsync(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.BulkGet(),
            JsonContent.Create(new { organisationIds })
        );

    private static async Task<OrganisationDetailsResponse> GetOrganisationAsync(Guid id)
    {
        var response = await SendAsync(HttpMethod.Get, Testing.Endpoints.Organisations.Get(id));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK, content);

        return (
            await response.Content.ReadFromJsonAsync<GetOrganisationDetailsResponse>(
                TestContext.Current.CancellationToken
            )
        )!
            .Organisations.Should()
            .ContainSingle()
            .Subject;
    }

    // Postgres orders uuid values by their bytes, which is the ordinal order of their lower-case text
    private static Guid[] InPostgresUuidOrder(params Guid[] ids) =>
        [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];
}
