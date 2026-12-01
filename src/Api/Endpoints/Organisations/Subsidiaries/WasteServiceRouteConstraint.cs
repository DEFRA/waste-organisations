using System.Globalization;
using Defra.WasteOrganisations.Api.Data.Postgres;

namespace Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;

/// <summary>
/// The inline route constraint <c>wasteService</c>: matches a value that is a code in
/// <see cref="WasteServiceCodes.All"/> without regard to case, so any other service gets the
/// empty 404 of an unmatched route.
/// </summary>
public sealed class WasteServiceRouteConstraint : IRouteConstraint
{
    public const string Name = "wasteService";

    public bool Match(
        HttpContext? httpContext,
        IRouter? route,
        string routeKey,
        RouteValueDictionary values,
        RouteDirection routeDirection
    ) =>
        values.TryGetValue(routeKey, out var value)
        && WasteServiceCodes.Find(Convert.ToString(value, CultureInfo.InvariantCulture)) is not null;
}
