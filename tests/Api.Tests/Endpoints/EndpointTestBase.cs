using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Defra.WasteOrganisations.Api.Authentication;
using Defra.WasteOrganisations.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints;

public class EndpointTestBase : IClassFixture<ApiWebApplicationFactory>
{
    private readonly ApiWebApplicationFactory _factory;

    protected EndpointTestBase(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    {
        _factory = factory;
        _factory.OutputHelper = outputHelper;
    }

    /// <summary>
    /// Use this to override DI services.
    /// </summary>
    /// <param name="services"></param>
    protected virtual void ConfigureTestServices(IServiceCollection services) { }

    protected HttpClient CreateClient(
        bool addAuthorizationHeader = true,
        TestUser testUser = TestUser.ReadWrite,
        AclOptions.ClientType clientType = AclOptions.ClientType.ApiKey
    )
    {
        var builder = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(ConfigureTestServices);
        });

        var client = builder.CreateClient();

        if (!addAuthorizationHeader)
            return client;

        var clientName = GenerateClientName(testUser, clientType);

        // See appsettings.IntegrationTests.json for the client configuration below

        client.DefaultRequestHeaders.Authorization = clientType switch
        {
            AclOptions.ClientType.ApiKey => new AuthenticationHeaderValue(
                BasicAuthenticationHandler.SchemeName,
                Convert.ToBase64String(
                    testUser switch
                    {
                        TestUser.ReadOnly => Encoding.UTF8.GetBytes($"{clientName}:integration-test-read"),
                        TestUser.WriteOnly => Encoding.UTF8.GetBytes($"{clientName}:integration-test-write"),
                        _ => Encoding.UTF8.GetBytes($"{clientName}:integration-test-readwrite"),
                    }
                )
            ),
            AclOptions.ClientType.OAuth => new AuthenticationHeaderValue(
                JwtAuthenticationHandler.SchemeName,
                GenerateJwt(clientName)
            ),
            _ => client.DefaultRequestHeaders.Authorization,
        };

        return client;
    }

    protected async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content = null,
        HttpClient? client = null,
        string? acceptHeaderValue = null
    )
    {
        client ??= CreateClient();
        var request = new HttpRequestMessage(method, path) { Content = content };

        if (acceptHeaderValue is not null)
            request.Headers.TryAddWithoutValidation("Accept", acceptHeaderValue);

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string GenerateClientName(TestUser testUser, AclOptions.ClientType clientType)
    {
        const string prefix = "IntegrationTest";

        return testUser switch
        {
            TestUser.ReadOnly => $"{prefix}-{clientType}-Read",
            TestUser.WriteOnly => $"{prefix}-{clientType}-Write",
            _ => $"{prefix}-{clientType}-ReadWrite",
        };
    }

    private static string GenerateJwt(string clientId)
    {
        var claims = new[] { new Claim(Claims.ClientId, clientId) };

        return Jwt.GenerateJwt(claims);
    }

    protected enum TestUser
    {
        ReadWrite,
        ReadOnly,
        WriteOnly,
    }
}
