using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Defra.WasteOrganisations.Api.Extensions;

public static class DbUpdateExceptionExtensions
{
    public static bool IsUniqueViolationOf(this DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgresException
        && postgresException.ConstraintName == constraintName;
}
