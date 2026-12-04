using System.Linq.Expressions;
using System.Net.Http.Json;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

public abstract class AddSubsidiariesTestBase : IntegrationTestBase
{
    protected static Task<HttpResponseMessage> AddAsync(
        Guid parentId,
        string service,
        object body,
        string? accept = AcceptV2,
        HttpClient? client = null
    ) =>
        SendAsync(
            HttpMethod.Post,
            Testing.Endpoints.Organisations.SubsidiariesPost(parentId.ToString(), service),
            JsonContent.Create(body),
            accept,
            client
        );

    protected static object Subsidiaries(params (Guid OrganisationId, string JoinerDate)[] items) =>
        new
        {
            subsidiaries = items
                .Select(item => new { organisationId = item.OrganisationId, joinerDate = item.JoinerDate })
                .ToArray(),
        };

    protected static Task<List<Subsidiary>> StoredLinksOfParentAsync(Guid parentId) =>
        StoredLinksAsync(link => link.ParentOrganisationId == parentId);

    protected static Task<List<Subsidiary>> StoredLinksOfChildAsync(Guid childId) =>
        StoredLinksAsync(link => link.ChildOrganisationId == childId);

    protected static async Task<List<Subsidiary>> StoredLinksAsync(Expression<Func<Subsidiary, bool>> predicate)
    {
        await using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();

        return await context
            .Subsidiaries.AsNoTracking()
            .Where(predicate)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
