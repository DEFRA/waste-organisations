using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Endpoints;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.OpenApi;

public class OpenApiTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    [Fact]
    public async Task OpenApi_VerifyAsExpected()
    {
        var client = CreateClient();

        var response = await client.GetStringAsync(Testing.Endpoints.OpenApi.V1, TestContext.Current.CancellationToken);

        await VerifyJson(response);
    }

    [Fact]
    public async Task OpenApiV2_VerifyAsExpected()
    {
        var client = CreateClient();

        var response = await client.GetStringAsync(Testing.Endpoints.OpenApi.V2, TestContext.Current.CancellationToken);

        await VerifyJson(response);
    }

    // The snapshots scrub every member named traceId, so the schema's own type and description are
    // checked here (spec 0011, OpenAPI)
    [Theory]
    [InlineData("ProblemDetails")]
    [InlineData("HttpValidationProblemDetails")]
    [InlineData("CreateOrganisationConflictResponse")]
    [InlineData("AddSubsidiariesConflictResponse")]
    public async Task OpenApiV2_ProblemDetailsSchema_ShouldDocumentTraceId(string schemaName)
    {
        var client = CreateClient();

        var document = JsonNode.Parse(
            await client.GetStringAsync(Testing.Endpoints.OpenApi.V2, TestContext.Current.CancellationToken)
        );
        var traceId = document?["components"]?["schemas"]?[schemaName]?["properties"]?["traceId"];

        (traceId?["type"]?.GetValue<string>()).Should().Be("string");
        (traceId?["description"]?.GetValue<string>()).Should().Be(ProblemDetailsTraceIdSchemaTransformer.Description);
    }
}
