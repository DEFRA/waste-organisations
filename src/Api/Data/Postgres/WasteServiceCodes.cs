namespace Defra.WasteOrganisations.Api.Data.Postgres;

/// <summary>
/// Every waste service a subsidiary link or a compliance scheme may belong to, stored in upper
/// case (spec 0017, Decisions). The check constraints <c>ck_subsidiary_service</c> on the
/// <c>subsidiary</c> table and <c>ck_compliance_scheme_service</c> on the
/// <c>compliance_scheme</c> table hold the same values, so adding a service is one entry here and
/// one changeset for both checks (spec 0010, Decisions).
/// </summary>
public static class WasteServiceCodes
{
    public const string Rpd = "RPD";

    public static readonly IReadOnlyList<string> All = [Rpd];

    /// <summary>
    /// The stored code that equals <paramref name="value"/> without regard to case, or null when
    /// no code does.
    /// </summary>
    public static string? Find(string? value) =>
        All.FirstOrDefault(code => string.Equals(code, value, StringComparison.OrdinalIgnoreCase));
}
