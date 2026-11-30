using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Defra.WasteOrganisations.Api.IntegrationTests.Scenarios;

public class SubsidiarySchemaTests : IntegrationTestBase
{
    private static readonly DateOnly JoinerDate = new(2026, 4, 1);

    public static TheoryData<string> ServiceCodes => new(WasteServiceCodes.All);

    // valid_from is the joiner date the caller gives, not the time of the save: TimestampInterceptor
    // sets created_at and updated_at from the clock and leaves valid_from as given
    [Fact]
    public async Task Subsidiary_WithGivenValidFrom_RoundTrips()
    {
        var saved = new DateTimeOffset(2026, 10, 19, 9, 30, 0, TimeSpan.Zero);
        await using var provider = BuildServiceProvider(new FakeTimeProvider(saved));
        var parent = NewOrganisation();
        var child = NewOrganisation();
        await SaveOrganisationAsync(provider, parent);
        await SaveOrganisationAsync(provider, child);

        var subsidiary = NewSubsidiary(parent.Id, child.Id);
        await SaveSubsidiaryAsync(provider, subsidiary);

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var read = await context.Subsidiaries.SingleAsync(
            s => s.Id == subsidiary.Id,
            TestContext.Current.CancellationToken
        );

        read.ParentOrganisationId.Should().Be(parent.Id);
        read.ChildOrganisationId.Should().Be(child.Id);
        read.Service.Should().Be(WasteServiceCodes.Rpd);
        read.ExternalSubsidiaryId.Should().BeNull();
        read.CreatedAt.Should().Be(saved.UtcDateTime);
        read.UpdatedAt.Should().Be(saved.UtcDateTime);
        read.ValidFrom.Should().Be(JoinerDate);
        read.ValidTo.Should().BeNull();
    }

    // ux_subsidiary_current allows one current (valid_to IS NULL) link per child and service: a
    // second current link for the child is rejected until the first has a valid_to
    [Fact]
    public async Task SecondCurrentLinkForAChild_IsRejectedThenAcceptedWhenFirstEnded()
    {
        await using var provider = BuildServiceProvider();
        var firstParent = NewOrganisation();
        var secondParent = NewOrganisation();
        var child = NewOrganisation();
        await SaveOrganisationAsync(provider, firstParent);
        await SaveOrganisationAsync(provider, secondParent);
        await SaveOrganisationAsync(provider, child);
        var firstLink = NewSubsidiary(firstParent.Id, child.Id);
        await SaveSubsidiaryAsync(provider, firstLink);

        await using (var failScope = provider.CreateAsyncScope())
        {
            var context = failScope.ServiceProvider.GetRequiredService<PostgresDbContext>();
            context.Subsidiaries.Add(NewSubsidiary(secondParent.Id, child.Id));
            var save = async () => await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            await ShouldViolateAsync(save, "ux_subsidiary_current");
        }

        await using (var endScope = provider.CreateAsyncScope())
        {
            var context = endScope.ServiceProvider.GetRequiredService<PostgresDbContext>();
            var current = await context.Subsidiaries.SingleAsync(
                s => s.Id == firstLink.Id,
                TestContext.Current.CancellationToken
            );
            current.ValidTo = JoinerDate.AddDays(30);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var acceptScope = provider.CreateAsyncScope())
        {
            var context = acceptScope.ServiceProvider.GetRequiredService<PostgresDbContext>();
            context.Subsidiaries.Add(NewSubsidiary(secondParent.Id, child.Id));
            var save = async () => await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            await save.Should().NotThrowAsync();
        }
    }

    // ON DELETE RESTRICT keeps an organisation that is the parent or the child of a link from being deleted
    [Theory]
    [InlineData(true, "fk_subsidiary_parent_organisation")]
    [InlineData(false, "fk_subsidiary_child_organisation")]
    public async Task DeletingOrganisationWithALink_IsRejectedByRestrict(bool deleteParent, string constraintName)
    {
        await using var provider = BuildServiceProvider();
        var parent = NewOrganisation();
        var child = NewOrganisation();
        await SaveOrganisationAsync(provider, parent);
        await SaveOrganisationAsync(provider, child);
        await SaveSubsidiaryAsync(provider, NewSubsidiary(parent.Id, child.Id));

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        var toDeleteId = deleteParent ? parent.Id : child.Id;
        var toDelete = await context.Organisations.SingleAsync(
            o => o.Id == toDeleteId,
            TestContext.Current.CancellationToken
        );
        context.Organisations.Remove(toDelete);

        var save = async () => await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await ShouldViolateAsync(save, constraintName);
    }

    // ck_subsidiary_not_self rejects a link whose parent is its own child
    [Fact]
    public async Task Subsidiary_WithParentAsChild_IsRejectedByCheckConstraint()
    {
        await using var provider = BuildServiceProvider();
        var organisation = NewOrganisation();
        await SaveOrganisationAsync(provider, organisation);

        var save = () => SaveSubsidiaryAsync(provider, NewSubsidiary(organisation.Id, organisation.Id));
        await ShouldViolateAsync(save, "ck_subsidiary_not_self");
    }

    // ck_subsidiary_valid_to rejects a link whose valid_to is earlier than its valid_from
    [Fact]
    public async Task Subsidiary_WithValidToBeforeValidFrom_IsRejectedByCheckConstraint()
    {
        await using var provider = BuildServiceProvider();
        var (parent, child) = await SaveParentAndChildAsync(provider);
        var subsidiary = NewSubsidiary(parent.Id, child.Id);
        subsidiary.ValidTo = subsidiary.ValidFrom.AddDays(-1);

        var save = () => SaveSubsidiaryAsync(provider, subsidiary);
        await ShouldViolateAsync(save, "ck_subsidiary_valid_to");
    }

    // A link replaced by an earlier joiner date ends on its own valid_from, so equal dates are valid
    // (spec 0010, Decisions, "Dates on the link")
    [Fact]
    public async Task Subsidiary_WithValidToEqualToValidFrom_IsAccepted()
    {
        await using var provider = BuildServiceProvider();
        var (parent, child) = await SaveParentAndChildAsync(provider);
        var subsidiary = NewSubsidiary(parent.Id, child.Id);
        subsidiary.ValidTo = subsidiary.ValidFrom;

        var save = () => SaveSubsidiaryAsync(provider, subsidiary);
        await save.Should().NotThrowAsync();
    }

    // ck_subsidiary_service holds the same codes as WasteServiceCodes.All
    [Theory]
    [MemberData(nameof(ServiceCodes))]
    public async Task Subsidiary_WithServiceInWasteServiceCodes_IsAccepted(string service)
    {
        await using var provider = BuildServiceProvider();
        var (parent, child) = await SaveParentAndChildAsync(provider);
        var subsidiary = NewSubsidiary(parent.Id, child.Id);
        subsidiary.Service = service;

        var save = () => SaveSubsidiaryAsync(provider, subsidiary);
        await save.Should().NotThrowAsync();
    }

    // dwt is a waste service this story does not support, so ck_subsidiary_service rejects it
    [Fact]
    public async Task Subsidiary_WithServiceDwt_IsRejectedByCheckConstraint()
    {
        await using var provider = BuildServiceProvider();
        var (parent, child) = await SaveParentAndChildAsync(provider);
        var subsidiary = NewSubsidiary(parent.Id, child.Id);
        subsidiary.Service = "dwt";

        var save = () => SaveSubsidiaryAsync(provider, subsidiary);
        await ShouldViolateAsync(save, "ck_subsidiary_service");
    }

    // Clears the tables partway through a run. Safe only while every Postgres test class is in the
    // "Integration Tests" collection, so no other test is running (spec 0009, "Tests")
    [Fact]
    public async Task ClearAsync_AfterALinkIsStored_ShouldEmptySubsidiary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var provider = BuildServiceProvider();
        var (parent, child) = await SaveParentAndChildAsync(provider);
        await SaveSubsidiaryAsync(provider, NewSubsidiary(parent.Id, child.Id));
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        (await context.Subsidiaries.AnyAsync(cancellationToken)).Should().BeTrue();

        await PostgresTestDataFixture.ClearAsync(context, cancellationToken);

        (await context.Subsidiaries.AnyAsync(cancellationToken)).Should().BeFalse();
    }

    private static async Task<(Organisation Parent, Organisation Child)> SaveParentAndChildAsync(
        ServiceProvider provider
    )
    {
        var parent = NewOrganisation();
        var child = NewOrganisation();
        await SaveOrganisationAsync(provider, parent);
        await SaveOrganisationAsync(provider, child);
        return (parent, child);
    }

    private static async Task SaveOrganisationAsync(ServiceProvider provider, Organisation organisation)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        context.Organisations.Add(organisation);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SaveSubsidiaryAsync(ServiceProvider provider, Subsidiary subsidiary)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
        context.Subsidiaries.Add(subsidiary);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static Organisation NewOrganisation() =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Name = "Acme Waste Ltd",
            RegulatorNation = "GB-ENG",
        };

    private static Subsidiary NewSubsidiary(Guid parentOrganisationId, Guid childOrganisationId) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ParentOrganisationId = parentOrganisationId,
            ChildOrganisationId = childOrganisationId,
            Service = WasteServiceCodes.Rpd,
            ValidFrom = JoinerDate,
        };

    // Naming the constraint keeps a test from passing because another constraint rejected the row first
    private static async Task ShouldViolateAsync(Func<Task> save, string constraintName)
    {
        var thrown = await save.Should().ThrowAsync<DbUpdateException>();
        thrown
            .Which.InnerException.Should()
            .BeOfType<PostgresException>()
            .Which.ConstraintName.Should()
            .Be(constraintName);
    }
}
