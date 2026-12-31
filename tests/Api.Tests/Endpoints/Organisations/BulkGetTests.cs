using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations;

// The service is a substitute, so these tests need no Postgres; the query and its order are covered
// by Api.IntegrationTests, and the body rules by BulkGetOrganisationsRequestValidatorTests
public class BulkGetTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly Guid s_firstId = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid s_secondId = new("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");

    private IPostgresOrganisationService MockPostgresOrganisationService { get; } =
        Substitute.For<IPostgresOrganisationService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<IPostgresOrganisationService>(_ => MockPostgresOrganisationService);
    }

    [Fact]
    public async Task WhenOrganisationsFound_ShouldBeOk()
    {
        GivenTheServiceReturns(
            new OrganisationsFound([
                OrganisationData.WithFullDetails(s_firstId, "Acme Waste Ltd"),
                OrganisationData.WithFullDetails(s_secondId, "Beta Recycling Ltd"),
            ])
        );

        var response = await SendPost(TwoIds());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/json");
        await MockPostgresOrganisationService
            .Received(1)
            .BulkGetAsync(
                Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { s_firstId, s_secondId })),
                Arg.Any<CancellationToken>()
            );
        await VerifyJson(content).DontScrubGuids().DontScrubDateTimes();
    }

    [Fact]
    public async Task WhenOrganisationsNotFound_ShouldBeValidationProblemForTheMissingItemsOnly()
    {
        GivenTheServiceReturns(new OrganisationsNotFound([s_secondId]));

        var response = await SendPost(TwoIds());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = JsonNode.Parse(content)!.AsObject();
        problem.ContainsKey("organisations").Should().BeFalse();
        problem["errors"]
            .Deserialize<Dictionary<string, string[]>>()
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]> { ["organisationIds[1]"] = ["No organisation has this id."] }
            );
    }

    [Fact]
    public async Task WhenBodyInvalid_ShouldBeValidationProblemAndNotCallTheService()
    {
        var response = await SendPost(new { organisationIds = new[] { "abc" } });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(
            TestContext.Current.CancellationToken
        );
        problem!.Errors.Keys.Should().BeEquivalentTo("organisationIds[0]");
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenItemIsAJsonNumber_ShouldBeBadRequestWithDetail()
    {
        var response = await SendPost(
            new StringContent("""{"organisationIds":[123]}""", Encoding.UTF8, "application/json")
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = JsonNode.Parse(content)!.AsObject();
        problem["detail"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        problem.ContainsKey("errors").Should().BeFalse();
        await ShouldNotHaveCalledTheService();
    }

    [Theory]
    [InlineData($"{MediaType}; version=2")]
    [InlineData($"{MediaType}; version=99")]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody(string acceptHeaderValue)
    {
        var response = await SendPost(
            TwoIds(),
            CreateClient(addAuthorizationHeader: false),
            acceptHeaderValue: acceptHeaderValue
        );

        await ShouldBeEmpty(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WhenWriteOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendPost(TwoIds(), CreateClient(testUser: TestUser.WriteOnly));

        await ShouldBeEmpty(response, HttpStatusCode.Forbidden);
    }

    // v1 has no endpoint on this path, so routing matches nothing
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldBeNotFoundWithEmptyBody(string? acceptHeaderValue)
    {
        var response = await SendPost(TwoIds(), acceptHeaderValue: acceptHeaderValue);

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData($"{MediaType}; version=99")]
    [InlineData($"{MediaType}; version=abc")]
    public async Task WhenVersionUnsupported_ShouldBeNotAcceptable(string acceptHeaderValue)
    {
        var response = await SendPost(TwoIds(), acceptHeaderValue: acceptHeaderValue);

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem!.Detail.Should().Be("Unsupported API version");
        await ShouldNotHaveCalledTheService();
    }

    private async Task ShouldBeEmpty(HttpResponseMessage response, HttpStatusCode statusCode)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(statusCode);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledTheService();
    }

    private async Task ShouldNotHaveCalledTheService() =>
        await MockPostgresOrganisationService
            .DidNotReceive()
            .BulkGetAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());

    private void GivenTheServiceReturns(BulkGetOrganisationsResult result) =>
        MockPostgresOrganisationService
            .BulkGetAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(result);

    private static object TwoIds() => new { organisationIds = new[] { s_firstId.ToString(), s_secondId.ToString() } };

    private Task<HttpResponseMessage> SendPost(
        object body,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) => SendPost(JsonContent.Create(body), client, acceptHeaderValue);

    private Task<HttpResponseMessage> SendPost(
        HttpContent content,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) => SendAsync(HttpMethod.Post, Testing.Endpoints.Organisations.BulkGet(), content, client, acceptHeaderValue);
}
