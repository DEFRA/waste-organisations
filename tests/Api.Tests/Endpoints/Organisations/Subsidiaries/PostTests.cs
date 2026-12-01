using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations.Subsidiaries;

// The service is a substitute, so these tests need no Postgres; the stored rows are covered by
// Api.IntegrationTests
public class PostTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const string MediaType = "application/vnd.defra.waste-organisations+json";
    private static readonly Guid s_parentId = new("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d");
    private static readonly Guid s_firstId = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid s_secondId = new("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
    private static readonly DateOnly s_firstJoinerDate = new(2026, 9, 1);
    private static readonly DateOnly s_secondJoinerDate = new(2026, 10, 15);

    private ISubsidiaryService MockSubsidiaryService { get; } = Substitute.For<ISubsidiaryService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);

        services.AddTransient<ISubsidiaryService>(_ => MockSubsidiaryService);
    }

    [Fact]
    public async Task WhenSubsidiariesAdded_ShouldBeCreated()
    {
        GivenTheServiceReturns(Added());

        var response = await SendPost(s_parentId.ToString(), "rpd", TwoSubsidiaries());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location.Should().BeNull();
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/json");
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(
                s_parentId,
                "rpd",
                Arg.Is<IReadOnlyList<SubsidiaryToAdd>>(items =>
                    items.SequenceEqual(
                        new[]
                        {
                            new SubsidiaryToAdd(s_firstId, s_firstJoinerDate),
                            new SubsidiaryToAdd(s_secondId, s_secondJoinerDate),
                        }
                    )
                ),
                Arg.Any<CancellationToken>()
            );
        await VerifyJson(content).DontScrubGuids().DontScrubDateTimes();
    }

    [Fact]
    public async Task WhenParentOrganisationNotFound_ShouldBeNotFoundWithEmptyBody()
    {
        GivenTheServiceReturns(new ParentOrganisationNotFound());

        var response = await SendPost(s_parentId.ToString(), "rpd", TwoSubsidiaries());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        content.Should().BeEmpty();
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(s_parentId, "rpd", Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenSubsidiaryOrganisationsNotFound_ShouldBeValidationProblemForTheMissingItemsOnly()
    {
        GivenTheServiceReturns(new SubsidiaryOrganisationsNotFound([s_secondId]));

        var response = await SendPost(s_parentId.ToString(), "rpd", TwoSubsidiaries());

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
                    ["subsidiaries[1].organisationId"] = ["No organisation has this id."],
                }
            );
    }

    [Fact]
    public async Task WhenServiceInUpperCase_ShouldAddInTheServiceCode()
    {
        GivenTheServiceReturns(Added());

        var response = await SendPost(s_parentId.ToString(), "RPD", TwoSubsidiaries());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(s_parentId, "rpd", Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(), Arg.Any<CancellationToken>());
    }

    private void GivenTheServiceReturns(AddSubsidiariesResult result) =>
        MockSubsidiaryService
            .AddAsync(
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(result);

    private static object TwoSubsidiaries() =>
        new
        {
            subsidiaries = new[]
            {
                new { organisationId = s_firstId.ToString(), joinerDate = "2026-09-01" },
                new { organisationId = s_secondId.ToString(), joinerDate = "2026-10-15" },
            },
        };

    private static SubsidiariesAdded Added() =>
        new([
            new AddedSubsidiary(Link(s_firstId, s_firstJoinerDate), SubsidiaryStatus.Created),
            new AddedSubsidiary(Link(s_secondId, s_secondJoinerDate), SubsidiaryStatus.Created),
        ]);

    private static Subsidiary Link(Guid childId, DateOnly joinerDate) =>
        new()
        {
            Id = Guid.NewGuid(),
            ParentOrganisationId = s_parentId,
            ChildOrganisationId = childId,
            Service = "rpd",
            ValidFrom = joinerDate,
        };

    private async Task<HttpResponseMessage> SendPost(
        string id,
        string service,
        object body,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    )
    {
        client ??= CreateClient();
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.SubsidiariesPost(id, service)
        )
        {
            Content = JsonContent.Create(body),
        };

        if (acceptHeaderValue is not null)
            request.Headers.TryAddWithoutValidation("Accept", acceptHeaderValue);

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
