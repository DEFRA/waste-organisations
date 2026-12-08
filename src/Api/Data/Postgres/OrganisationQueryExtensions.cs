using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Data.Postgres;

public static class OrganisationQueryExtensions
{
    /// <summary>
    /// The organisations with their organisation type and their current links. EF Core merges the
    /// two identical filtered includes into one filtered join.
    /// </summary>
    public static IQueryable<Organisation> WithTypeAndCurrentAddresses(this IQueryable<Organisation> organisations) =>
        organisations
            .Include(organisation => organisation.OrganisationType)
            .Include(organisation => organisation.Addresses.Where(link => link.ValidTo == null))
                .ThenInclude(link => link.Address)
            .Include(organisation => organisation.Addresses.Where(link => link.ValidTo == null))
                .ThenInclude(link => link.UsageType);
}
