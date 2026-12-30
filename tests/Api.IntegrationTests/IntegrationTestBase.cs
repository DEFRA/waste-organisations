using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests;

[Trait("Category", "IntegrationTests")]
[Collection("Integration Tests")]
public abstract class IntegrationTestBase
{
    protected const string AcceptV2 = "application/vnd.defra.waste-organisations+json; version=2";

    internal static ServiceProvider BuildServiceProvider(TimeProvider? timeProvider = null)
    {
        // The Postgres section of src/Api/appsettings.Development.json, which compose.yml matches
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Postgres:DefaultHost"] = "127.0.0.1",
                    ["Postgres:Port"] = "5432",
                    ["Postgres:DatabaseName"] = "waste_organisations",
                    ["Postgres:User"] = "postgres",
                    ["Postgres:Password"] = "postgres",
                    ["Postgres:UseIamAuthentication"] = "false",
                }
            )
            .Build();

        var services = new ServiceCollection();
        // Registered first, so the TryAdd in AddPostgres keeps it
        if (timeProvider is not null)
            services.AddSingleton(timeProvider);

        return services.AddPostgres(configuration).BuildServiceProvider();
    }

    // See compose.yml for configuration of IntegrationTest client, which has read and write
    protected static HttpClient CreateClient() => CreateClient("IntegrationTest");

    // A client named in compose.yml's Acl__Clients, or no Authorization header when null
    protected static HttpClient CreateClient(string? clientId)
    {
        var client = new HttpClient { BaseAddress = new Uri("http://localhost:8085") };

        if (clientId is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                JwtAuthenticationHandler.SchemeName,
                GenerateJwt(clientId)
            );

        return client;
    }

    // Unique per test and per run, so a test never meets an address row another stored
    protected static string NewSuffix() => Guid.NewGuid().ToString("N")[..12];

    protected static object Address(string suffix, params string[] addressTypes) =>
        new
        {
            addressTypes,
            addressLine1 = $"12 High Street {suffix}",
            townOrCity = "Testville",
            postcode = "AB1 2CD",
            countryIso = "GB",
        };

    protected static Task<HttpResponseMessage> PostAsync(object body, HttpClient? client = null) =>
        SendAsync(HttpMethod.Post, Testing.Endpoints.Organisations.Post(), JsonContent.Create(body), client: client);

    protected static async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content = null,
        string? accept = AcceptV2,
        HttpClient? client = null
    )
    {
        using var defaultClient = CreateClient();
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (accept is not null)
            request.Headers.TryAddWithoutValidation("Accept", accept);

        return await (client ?? defaultClient).SendAsync(request, TestContext.Current.CancellationToken);
    }

    protected static async Task<Guid> CreateOrganisationAsync()
    {
        var body = new
        {
            organisation = new
            {
                name = "Acme Waste Ltd",
                companiesHouseNumber = CompaniesHouseNumbers.Generate(),
                regulatorNation = "GB-ENG",
                organisationType = "LTD",
                addresses = new[] { Address(NewSuffix(), "REGISTERED") },
            },
        };
        var response = await PostAsync(body);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created, content);

        var created = await response.Content.ReadFromJsonAsync<CreateOrganisationResponse>(
            TestContext.Current.CancellationToken
        );

        return created!.Organisation.Id;
    }

    protected static async Task<OrganisationDetailsResponse> GetOrganisationAsync(Guid id)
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
    protected static Guid[] InPostgresUuidOrder(params Guid[] ids) =>
        [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];

    private static string GenerateJwt(string clientId)
    {
        var claims = new[] { new Claim(Claims.ClientId, clientId) };

        return Jwt.GenerateJwt(claims);
    }
}
