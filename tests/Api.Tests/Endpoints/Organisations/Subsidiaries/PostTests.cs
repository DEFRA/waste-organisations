using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
    private static readonly Guid s_otherParentId = new("0199c0f5-8c7b-7a69-9d3c-2b1a0f9e8d7c");
    private static readonly Guid s_firstId = new("0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10");
    private static readonly Guid s_secondId = new("0199c0f6-2a3b-7d4e-8f5a-6c7d8e9f0a1b");
    private static readonly Guid s_thirdId = new("0199c0f6-3b4c-7e5f-9a6b-7d8e9f0a1b2c");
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
                WasteServiceCodes.Rpd,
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
    public async Task WhenLinksAreCreatedUnchangedAndUpdated_ShouldGiveEachStatus()
    {
        GivenTheServiceReturns(
            new SubsidiariesAdded([
                new AddedSubsidiary(Link(s_firstId, s_firstJoinerDate), SubsidiaryStatus.Created),
                new AddedSubsidiary(Link(s_secondId, s_secondJoinerDate), SubsidiaryStatus.Unchanged),
                new AddedSubsidiary(Link(s_thirdId, s_secondJoinerDate), SubsidiaryStatus.Updated),
            ])
        );

        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            new
            {
                subsidiaries = new[]
                {
                    new { organisationId = s_firstId.ToString(), joinerDate = "2026-09-01" },
                    new { organisationId = s_secondId.ToString(), joinerDate = "2026-10-15" },
                    new { organisationId = s_thirdId.ToString(), joinerDate = "2026-10-15" },
                },
            }
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var items = JsonNode.Parse(content)!["subsidiaries"]!.AsArray();
        items
            .Select(item => item!["organisationId"]!.GetValue<Guid>())
            .Should()
            .Equal(s_firstId, s_secondId, s_thirdId);
        items.Select(item => item!["status"]!.GetValue<string>()).Should().Equal("CREATED", "UNCHANGED", "UPDATED");
    }

    [Fact]
    public async Task WhenBodyHasUnknownMembers_ShouldBeCreated()
    {
        GivenTheServiceReturns(Added());

        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            new
            {
                subsidiaries = new[]
                {
                    new
                    {
                        organisationId = s_firstId.ToString(),
                        joinerDate = "2026-09-01",
                        companyName = "Unknown",
                    },
                },
                source = "Unknown",
            }
        );

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(
                s_parentId,
                WasteServiceCodes.Rpd,
                Arg.Is<IReadOnlyList<SubsidiaryToAdd>>(items =>
                    items.SequenceEqual(new[] { new SubsidiaryToAdd(s_firstId, s_firstJoinerDate) })
                ),
                Arg.Any<CancellationToken>()
            );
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
            .AddAsync(
                s_parentId,
                WasteServiceCodes.Rpd,
                Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(),
                Arg.Any<CancellationToken>()
            );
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
    public async Task WhenSubsidiaryConflicts_ShouldBeConflict()
    {
        GivenTheServiceReturns(
            new SubsidiaryConflicts([
                new SubsidiaryConflict(s_firstId, SubsidiaryConflictReason.ParentIsSubsidiary, s_otherParentId),
                new SubsidiaryConflict(s_secondId, SubsidiaryConflictReason.SubsidiaryIsParent, null),
            ])
        );

        var response = await SendPost(s_parentId.ToString(), "rpd", TwoSubsidiaries());
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        response.Headers.Location.Should().BeNull();
        await VerifyJson(content).DontScrubGuids();
    }

    [Theory]
    [InlineData("rpd")]
    [InlineData("RPD")]
    public async Task WhenServiceInAnyCase_ShouldAddInTheServiceCode(string service)
    {
        GivenTheServiceReturns(Added());

        var response = await SendPost(s_parentId.ToString(), service, TwoSubsidiaries());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(
                s_parentId,
                WasteServiceCodes.Rpd,
                Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task WhenBodyInvalid_ShouldBeValidationProblemAndNotCallTheService()
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            new { subsidiaries = new[] { new { organisationId = s_firstId.ToString(), joinerDate = "2026-13-01" } } }
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(
            TestContext.Current.CancellationToken
        );
        problem!.Errors.Keys.Should().BeEquivalentTo("subsidiaries[0].joinerDate");
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenOneHundredSubsidiaries_ShouldBeCreated()
    {
        GivenTheServiceReturns(Added());

        var response = await SendPost(s_parentId.ToString(), "rpd", SubsidiariesOfCount(100));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        await MockSubsidiaryService
            .Received(1)
            .AddAsync(
                s_parentId,
                WasteServiceCodes.Rpd,
                Arg.Is<IReadOnlyList<SubsidiaryToAdd>>(items => items.Count == 100),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task WhenOverOneHundredSubsidiaries_ShouldBeValidationProblemAndNotCallTheService()
    {
        var response = await SendPost(s_parentId.ToString(), "rpd", SubsidiariesOfCount(101));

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
                    ["subsidiaries"] = ["The subsidiaries field must hold at most 100 items."],
                }
            );
        await ShouldNotHaveCalledTheService();
    }

    [Theory]
    [InlineData("{\"subsidiaries\": ")]
    [InlineData(
        """{"subsidiaries":[{"organisationId":"0199c0f6-1f7a-7c8e-9f3a-5b2d8c4e7a10","joinerDate":20260901}]}"""
    )]
    [InlineData("")]
    public async Task WhenBodyUnreadable_ShouldBeBadRequestWithDetail(string body)
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            new StringContent(body, Encoding.UTF8, "application/json")
        );
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = JsonNode.Parse(content)!.AsObject();
        problem["detail"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        problem.ContainsKey("errors").Should().BeFalse();
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenContentTypeIsNotJson_ShouldBeUnsupportedMediaType()
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            new StringContent("subsidiaries", Encoding.UTF8, "text/plain")
        );

        response.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        await ShouldNotHaveCalledTheService();
    }

    [Fact]
    public async Task WhenNoCredentials_ShouldBeUnauthorizedWithEmptyBody()
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            TwoSubsidiaries(),
            CreateClient(addAuthorizationHeader: false)
        );

        await ShouldBeEmpty(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WhenReadOnlyCredentials_ShouldBeForbiddenWithEmptyBody()
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            TwoSubsidiaries(),
            CreateClient(testUser: TestUser.ReadOnly)
        );

        await ShouldBeEmpty(response, HttpStatusCode.Forbidden);
    }

    // v1 has no endpoint on this path, so routing matches nothing
    [Theory]
    [InlineData(null)]
    [InlineData($"{MediaType}; version=1")]
    public async Task WhenVersion2NotRequested_ShouldBeNotFoundWithEmptyBody(string? acceptHeaderValue)
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            TwoSubsidiaries(),
            acceptHeaderValue: acceptHeaderValue
        );

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenVersion3Requested_ShouldBeNotAcceptable()
    {
        var response = await SendPost(
            s_parentId.ToString(),
            "rpd",
            TwoSubsidiaries(),
            acceptHeaderValue: $"{MediaType}; version=3"
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotAcceptable);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem!.Detail.Should().Be("Unsupported API version");
        await ShouldNotHaveCalledTheService();
    }

    [Theory]
    [InlineData("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d", "dwt", true)]
    [InlineData("0199c0f5-9d8c-7b6a-8e4d-3c2b1a0f9e8d", "dwt", false)]
    [InlineData("not-a-guid", "rpd", true)]
    [InlineData("not-a-guid", "rpd", false)]
    public async Task WhenRouteDoesNotMatch_ShouldBeNotFoundWithEmptyBody(string id, string service, bool authenticated)
    {
        var response = await SendPost(
            id,
            service,
            TwoSubsidiaries(),
            CreateClient(addAuthorizationHeader: authenticated)
        );

        await ShouldBeEmpty(response, HttpStatusCode.NotFound);
    }

    private async Task ShouldBeEmpty(HttpResponseMessage response, HttpStatusCode statusCode)
    {
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(statusCode);
        content.Should().BeEmpty();
        await ShouldNotHaveCalledTheService();
    }

    private async Task ShouldNotHaveCalledTheService() =>
        await MockSubsidiaryService
            .DidNotReceive()
            .AddAsync(
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<SubsidiaryToAdd>>(),
                Arg.Any<CancellationToken>()
            );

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

    private static object SubsidiariesOfCount(int count) =>
        new
        {
            subsidiaries = Enumerable
                .Range(0, count)
                .Select(_ => new { organisationId = Guid.CreateVersion7().ToString(), joinerDate = "2026-09-01" })
                .ToArray(),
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
            Service = WasteServiceCodes.Rpd,
            ValidFrom = joinerDate,
        };

    private Task<HttpResponseMessage> SendPost(
        string id,
        string service,
        object body,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) => SendPost(id, service, JsonContent.Create(body), client, acceptHeaderValue);

    private Task<HttpResponseMessage> SendPost(
        string id,
        string service,
        HttpContent content,
        HttpClient? client = null,
        string? acceptHeaderValue = $"{MediaType}; version=2"
    ) =>
        SendAsync(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.SubsidiariesPost(id, service),
            content,
            client,
            acceptHeaderValue
        );
}
