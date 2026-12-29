using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Microsoft.EntityFrameworkCore;

namespace Defra.WasteOrganisations.Api.Services;

/// <summary>
/// Stores a compliance scheme through the request's <see cref="PostgresDbContext"/> when an
/// organisation has its operator id, read untracked, in one save with no explicit transaction
/// (spec 0017, Persistence).
/// </summary>
public sealed class ComplianceSchemeService(PostgresDbContext context, ILogger<ComplianceSchemeService> logger)
    : IComplianceSchemeService
{
    public async Task<CreateComplianceSchemeResult> CreateAsync(
        ComplianceScheme scheme,
        CancellationToken cancellationToken
    )
    {
        var operatorExists = await context
            .Organisations.AsNoTracking()
            .AnyAsync(organisation => organisation.Id == scheme.OperatorOrganisationId, cancellationToken);
        if (!operatorExists)
            return new OperatorOrganisationNotFound();

        context.ComplianceSchemes.Add(scheme);
        await context.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created compliance scheme with id '{ComplianceSchemeId}'", scheme.Id);

        return new ComplianceSchemeCreated(scheme);
    }
}
