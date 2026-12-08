using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Organisation = Defra.WasteOrganisations.Api.Data.Postgres.Entities.Organisation;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations;

// The service is a substitute, so these tests need no Postgres; the stored rows and the current
// links filter are covered by Api.IntegrationTests
public class GetDetailsTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly Guid s_id = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");

    private IPostgresOrganisationService MockPostgresOrganisationService { get; } =
        Substitute.For<IPostgresOrganisationService>();

    private IOrganisationService MockOrganisationService { get; } = Substitute.For<IOrganisationService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<IPostgresOrganisationService>(_ => MockPostgresOrganisationService);
        services.AddTransient<IOrganisationService>(_ => MockOrganisationService);
    }

    [Fact]
    public async Task WhenOrganisationFound_ShouldBeOk()
    {
        MockPostgresOrganisationService
            .GetAsync(s_id, Arg.Any<CancellationToken>())
            .Returns(OrganisationData.StoredOrganisation(s_id, "Acme Waste Ltd"));

        var response = await SendGet(s_id.ToString());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await VerifyJson(content).DontScrubGuids().DontScrubDateTimes();
    }

    [Fact]
    public async Task WhenOrganisationNotFound_ShouldBeNotFoundWithEmptyBody()
    {
        MockPostgresOrganisationService.GetAsync(s_id, Arg.Any<CancellationToken>()).Returns((Organisation?)null);

        var response = await SendGet(s_id.ToString());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await MockPostgresOrganisationService.Received(1).GetAsync(s_id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var response = await SendGet(s_id.ToString(), CreateClient(addAuthorizationHeader: false));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledThePostgresService();
    }

    [Fact]
    public async Task WhenWriteOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendGet(s_id.ToString(), CreateClient(testUser: TestUser.WriteOnly));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledThePostgresService();
    }

    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldCallTheV1Service(string? acceptHeaderValue)
    {
        var response = await SendGet(s_id.ToString(), acceptHeaderValue: acceptHeaderValue);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await MockOrganisationService.Received(1).Get(s_id, Arg.Any<CancellationToken>());
        await ShouldNotHaveCalledThePostgresService();
    }

    [Fact]
    public async Task WhenVersion3Requested_ShouldBeNotAcceptable()
    {
        var response = await SendGet(s_id.ToString(), acceptHeaderValue: $"{MediaType}; version=3");

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem!.Detail.Should().Be("Unsupported API version");
        await ShouldNotHaveCalledThePostgresService();
    }

    // The {id:guid} constraint means no endpoint matches, so routing answers before authentication
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenIdIsNotAGuid_ShouldBeNotFoundWithEmptyBody(bool addAuthorizationHeader)
    {
        var response = await SendGet("not-a-guid", CreateClient(addAuthorizationHeader: addAuthorizationHeader));
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledThePostgresService();
        await MockOrganisationService.DidNotReceive().Get(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private async Task ShouldNotHaveCalledThePostgresService() =>
        await MockPostgresOrganisationService.DidNotReceive().GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());

    private Task<HttpResponseMessage> SendGet(
        string id,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) =>
        SendAsync(
            HttpMethod.Get,
            Testing.Endpoints.Organisations.Get(id),
            client: client,
            acceptHeaderValue: acceptHeaderValue
        );
}
