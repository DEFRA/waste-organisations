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

// The v2 create refusing a stored compliance scheme (spec 0017, What counts as a duplicate), against the Compose stack
public class DuplicateComplianceSchemeTests : IntegrationTestBase
{
    [Fact]
    public async Task SameRequestTwice_ShouldBeConflictAndStoreNothing()
    {
        var operatorId = await CreateOrganisationAsync();
        var body = Scheme(operatorId);
        var createdId = await CreateSchemeAsync(body);

        var before = await StoredSchemesAsync(operatorId);
        var second = await PostSchemeAsync(body);
        var after = await StoredSchemesAsync(operatorId);

        await ShouldBeConflictAsync(second, createdId);
        before.Should().ContainSingle().Which.Id.Should().Be(createdId);
        after.Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData(" packaging compliance scheme ", "RPD", "GB-ENG")]
    [InlineData("Packaging Compliance Scheme", "rpd", "GB-ENG")]
    [InlineData("Packaging Compliance Scheme", "RPD", "gb-eng")]
    public async Task SameSchemeInAnotherForm_ShouldBeConflict(string name, string service, string regulatorNation)
    {
        var operatorId = await CreateOrganisationAsync();
        var createdId = await CreateSchemeAsync(Scheme(operatorId));

        var response = await PostSchemeAsync(Scheme(operatorId, name, service, regulatorNation));

        await ShouldBeConflictAsync(response, createdId);
    }

    [Theory]
    [InlineData("nation")]
    [InlineData("name")]
    [InlineData("inner spaces")]
    [InlineData("operator")]
    public async Task SchemeThatDiffersInOneValue_ShouldBeCreatedWithItsOwnId(string difference)
    {
        var operatorId = await CreateOrganisationAsync();
        var firstId = await CreateSchemeAsync(Scheme(operatorId));

        var body = difference switch
        {
            "nation" => Scheme(operatorId, regulatorNation: "GB-SCT"),
            "name" => Scheme(operatorId, name: "Other Compliance Scheme"),
            "inner spaces" => Scheme(operatorId, name: "Packaging  Compliance Scheme"),
            "operator" => Scheme(await CreateOrganisationAsync()),
            _ => throw new ArgumentOutOfRangeException(nameof(difference), difference, null),
        };
        var secondId = await CreateSchemeAsync(body);

        secondId.Should().NotBe(firstId);
    }

    [Fact]
    public async Task TenConcurrentIdenticalRequests_ShouldCreateOne()
    {
        var operatorId = await CreateOrganisationAsync();
        var body = Scheme(operatorId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostSchemeAsync(body)));

        var created = responses
            .Should()
            .ContainSingle(response => response.StatusCode == HttpStatusCode.Created)
            .Subject;
        var createdId = await ReadSchemeIdAsync(created);
        var refused = responses.Where(response => response != created).ToArray();
        refused.Should().HaveCount(9);
        foreach (var response in refused)
            await ShouldBeConflictAsync(response, createdId);
        (await StoredSchemesAsync(operatorId)).Should().ContainSingle().Which.Id.Should().Be(createdId);
    }

    [Fact]
    public async Task InvalidRequestThatNamesAStoredScheme_ShouldBeValidationProblem()
    {
        var operatorId = await CreateOrganisationAsync();
        var createdId = await CreateSchemeAsync(Scheme(operatorId));

        // Trimmed it is the stored name; as sent it breaks the 100 character rule
        var response = await PostSchemeAsync(Scheme(operatorId, name: "Packaging Compliance Scheme".PadRight(101)));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, content);
        JsonNode.Parse(content)!["errors"]!
            .AsObject()
            .Select(error => error.Key)
            .Should()
            .Equal("complianceScheme.name");
        (await StoredSchemesAsync(operatorId)).Should().ContainSingle().Which.Id.Should().Be(createdId);
    }

    [Fact]
    public async Task ReadOnlyClientWithAStoredScheme_ShouldBeForbiddenWithEmptyBody()
    {
        var operatorId = await CreateOrganisationAsync();
        var body = Scheme(operatorId);
        await CreateSchemeAsync(body);
        // See compose.yml: an OAuth client with the read scope only
        using var readOnly = CreateClient("ReadOnlyOAuth");

        var response = await PostSchemeAsync(body, readOnly);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        content.Should().BeEmpty();
    }

    private static async Task<Guid> CreateSchemeAsync(object body)
    {
        var response = await PostSchemeAsync(body);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created, content);

        return await ReadSchemeIdAsync(response);
    }

    private static async Task<Guid> ReadSchemeIdAsync(HttpResponseMessage response)
    {
        var created = await response.Content.ReadFromJsonAsync<CreateComplianceSchemeResponse>(
            TestContext.Current.CancellationToken
        );

        return created!.ComplianceScheme.Id;
    }

    private static async Task ShouldBeConflictAsync(HttpResponseMessage response, Guid existingId)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var problem = JsonNode.Parse(content)!;

        response.StatusCode.Should().Be(HttpStatusCode.Conflict, content);
        response.Headers.Location.Should().Be($"/compliance-schemes/{existingId}");
        problem["title"]!.GetValue<string>().Should().Be("Compliance scheme already exists");
        problem["status"]!.GetValue<int>().Should().Be(409);
        problem["detail"]!
            .GetValue<string>()
            .Should()
            .Be(
                "A compliance scheme with this operatorOrganisationId, service, regulatorNation and name already exists."
            );
        problem["complianceSchemeId"]!.GetValue<Guid>().Should().Be(existingId);
    }

    private static object Scheme(
        Guid operatorOrganisationId,
        string name = "Packaging Compliance Scheme",
        string service = "RPD",
        string regulatorNation = "GB-ENG"
    ) =>
        new
        {
            complianceScheme = new
            {
                name,
                operatorOrganisationId,
                service,
                regulatorNation,
            },
        };

    private static Task<HttpResponseMessage> PostSchemeAsync(object body, HttpClient? client = null) =>
        SendAsync(
            HttpMethod.Post,
            Testing.Endpoints.ComplianceSchemes.Post(),
            JsonContent.Create(body),
            client: client
        );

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
