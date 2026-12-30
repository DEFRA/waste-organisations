using Defra.WasteOrganisations.Api.Data;
using Defra.WasteOrganisations.Api.Data.Postgres.Entities;
using Defra.WasteOrganisations.Api.Extensions;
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
    private const string IdentityIndex = "ux_compliance_scheme_identity";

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

        if (await FindSchemeIdAsync(scheme, cancellationToken) is { } existingId)
            return AlreadyExists(existingId);

        context.ComplianceSchemes.Add(scheme);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolationOf(IdentityIndex))
        {
            // A clashing scheme can never be stored, so the save is not retried (spec 0017, Persistence)
            context.ChangeTracker.Clear();

            if (await FindSchemeIdAsync(scheme, cancellationToken) is not { } holderId)
                throw;

            return AlreadyExists(holderId);
        }

        logger.LogInformation("Created compliance scheme with id '{ComplianceSchemeId}'", scheme.Id);

        return new ComplianceSchemeCreated(scheme);
    }

    private Task<Guid?> FindSchemeIdAsync(ComplianceScheme scheme, CancellationToken cancellationToken) =>
        context
            .ComplianceSchemes.AsNoTracking()
            .Where(stored =>
                stored.OperatorOrganisationId == scheme.OperatorOrganisationId
                && stored.Service == scheme.Service
                && stored.RegulatorNation == scheme.RegulatorNation
                && stored.Name.ToLower() == EF.Parameter(scheme.Name).ToLower()
            )
            .Select(stored => (Guid?)stored.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private ComplianceSchemeAlreadyExists AlreadyExists(Guid existingId)
    {
        logger.LogInformation(
            "Create refused: compliance scheme '{ComplianceSchemeId}' already holds these values",
            existingId
        );

        return new ComplianceSchemeAlreadyExists(existingId);
    }
}
