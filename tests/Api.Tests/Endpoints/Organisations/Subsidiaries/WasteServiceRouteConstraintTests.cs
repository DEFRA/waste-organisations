using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Endpoints.Organisations.Subsidiaries;
using Microsoft.AspNetCore.Routing;

namespace Defra.WasteOrganisations.Api.Tests.Endpoints.Organisations.Subsidiaries;

public class WasteServiceRouteConstraintTests
{
    private const string RouteKey = "service";

    private static bool Match(RouteValueDictionary values) =>
        new WasteServiceRouteConstraint().Match(null, null, RouteKey, values, RouteDirection.IncomingRequest);

    [Theory]
    [InlineData("rpd")]
    [InlineData("RPD")]
    public void Match_WithAServiceCodeInAnyCase_ShouldMatch(string service)
    {
        Match(new RouteValueDictionary { [RouteKey] = service }).Should().BeTrue();
    }

    [Fact]
    public void Match_WithAnotherService_ShouldNotMatch()
    {
        Match(new RouteValueDictionary { [RouteKey] = "dwt" }).Should().BeFalse();
    }

    [Fact]
    public void Match_WithoutTheRouteValue_ShouldNotMatch()
    {
        Match(new RouteValueDictionary { ["id"] = "rpd" }).Should().BeFalse();
    }
}
