using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.AspNetCore.Http;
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
