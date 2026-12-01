using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Data.Postgres;

namespace Defra.WasteOrganisations.Api.Tests.Data;

public class WasteServiceCodesTests
{
    [Fact]
    public void All_ShouldHoldRpdOnly()
    {
        WasteServiceCodes.All.Should().Equal("rpd");
    }
}
