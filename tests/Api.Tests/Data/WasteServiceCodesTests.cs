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

    [Theory]
    [InlineData("rpd")]
    [InlineData("RPD")]
    [InlineData("Rpd")]
    public void Find_WithACodeInAnyCase_ShouldGiveTheStoredCode(string value)
    {
        WasteServiceCodes.Find(value).Should().Be("rpd");
    }

    [Theory]
    [InlineData("dwt")]
    [InlineData("")]
    [InlineData(null)]
    public void Find_WithAnotherValue_ShouldGiveNull(string? value)
    {
        WasteServiceCodes.Find(value).Should().BeNull();
    }
}
