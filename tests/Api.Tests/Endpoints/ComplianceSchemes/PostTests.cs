using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.ComplianceSchemes;

// The service is a substitute, so these tests need no Postgres; the stored row is covered by
// Api.IntegrationTests
public class PostTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly Guid s_operatorId = new("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d");
    private static readonly DateOnly s_today = new(2026, 7, 1);

    private IComplianceSchemeService MockComplianceSchemeService { get; } = Substitute.For<IComplianceSchemeService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<IComplianceSchemeService>(_ => MockComplianceSchemeService);

        var londonClock = Substitute.For<ILondonClock>();
        londonClock.Today.Returns(s_today);
        services.AddSingleton(londonClock);
    }

    [Fact]
    public async Task WhenSchemeCreated_ShouldBeCreatedWithLocation()
    {
        MockComplianceSchemeService
            .CreateAsync(Arg.Any<ComplianceScheme>(), Arg.Any<CancellationToken>())
            .Returns(args => new ComplianceSchemeCreated((ComplianceScheme)args[0]));

        var response = await SendPost(Scheme(name: "  Packaging Scheme  ", service: "rpd", regulatorNation: "gb-eng"));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var received = (ComplianceScheme)
            MockComplianceSchemeService
                .ReceivedCalls()
                .Single(call => call.GetMethodInfo().Name == nameof(IComplianceSchemeService.CreateAsync))
                .GetArguments()[0]!;
        response.Headers.Location.Should().Be($"/compliance-schemes/{received.Id}");
        received.ValidFrom.Should().Be(s_today);
        await VerifyJson(content);
    }

    [Fact]
    public async Task WhenOperatorOrganisationNotFound_ShouldBeValidationProblemUnderTheOperatorKey()
    {
        MockComplianceSchemeService
            .CreateAsync(Arg.Any<ComplianceScheme>(), Arg.Any<CancellationToken>())
            .Returns(new OperatorOrganisationNotFound());

        var response = await SendPost(Scheme());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(
            TestContext.Current.CancellationToken
        );
        problem!
            .Errors.Should()
            .BeEquivalentTo(
                new Dictionary<string, string[]>
                {
                    ["complianceScheme.operatorOrganisationId"] = ["No organisation has this id."],
                }
            );
    }

    [Fact]
    public async Task WhenSchemeAlreadyExists_ShouldBeConflictWithTheExistingId()
    {
        var existingId = new Guid("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
        MockComplianceSchemeService
            .CreateAsync(Arg.Any<ComplianceScheme>(), Arg.Any<CancellationToken>())
            .Returns(new ComplianceSchemeAlreadyExists(existingId));

        var response = await SendPost(Scheme());
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        response.Headers.Location.Should().Be($"/compliance-schemes/{existingId}");
        problem["type"]!.GetValue<string>().Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem["title"]!.GetValue<string>().Should().Be("Compliance scheme already exists");
        problem["status"]!.GetValue<int>().Should().Be(409);
        problem["detail"]!
            .GetValue<string>()
            .Should()
            .Be(
                "A compliance scheme with this operatorOrganisationId, service, regulatorNation and name already exists."
            );
        problem["complianceSchemeId"]!.GetValue<Guid>().Should().Be(existingId);
        problem["traceId"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task WhenBodyInvalid_ShouldBeValidationProblemAndNotCallTheService()
    {
        var response = await SendPost(Scheme(service: "dwt"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(
            TestContext.Current.CancellationToken
        );
        problem!.Errors.Keys.Should().BeEquivalentTo("complianceScheme.service");
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var response = await SendPost(Scheme(), CreateClient(addAuthorizationHeader: false));

        await ShouldBeEmpty(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WhenReadOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendPost(Scheme(), CreateClient(testUser: TestUser.ReadOnly));

        await ShouldBeEmpty(response, HttpStatusCode.Forbidden);
    }

    // v1 has no endpoint on this path, so routing matches nothing
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldBeNotFoundWithEmptyBody(string? acceptHeaderValue)
    {
        var response = await SendPost(Scheme(), acceptHeaderValue: acceptHeaderValue);

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenVersion3Requested_ShouldBeNotAcceptable()
    {
        var response = await SendPost(Scheme(), acceptHeaderValue: $"{MediaType}; version=3");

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
        await MockComplianceSchemeService
            .DidNotReceive()
            .CreateAsync(Arg.Any<ComplianceScheme>(), Arg.Any<CancellationToken>());

    private static object Scheme(
        string name = "Packaging Scheme",
        string service = "RPD",
        string regulatorNation = "GB-ENG"
    ) =>
        new
        {
            complianceScheme = new
            {
                name,
                operatorOrganisationId = s_operatorId.ToString(),
                service,
                regulatorNation,
            },
        };

    private Task<HttpResponseMessage> SendPost(
        object body,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) =>
        SendAsync(
            HttpMethod.Post,
            Testing.Endpoints.ComplianceSchemes.Post(),
            JsonContent.Create(body),
            client,
            acceptHeaderValue
        );
}
