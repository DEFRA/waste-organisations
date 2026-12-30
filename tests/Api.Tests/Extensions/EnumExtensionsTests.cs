using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Dtos;
using Defra.WasteOrganisations.Api.Extensions;

namespace Defra.WasteOrganisations.Api.Tests.Extensions;

public class EnumExtensionsTests
{
    [Fact]
    public void ToJsonString_AsExpected()
    {
        RegistrationType.LargeProducer.ToJsonValue().Should().Be("LARGE_PRODUCER");
    }

    [Fact]
    public void ToJsonString_WhenNoAttribute_ShouldFallbackToValue()
    {
        FixtureType.Value1.ToJsonValue().Should().Be("Value1");
    }

    [Fact]
    public void FromJsonValue_AsExpected()
    {
        "LARGE_PRODUCER".FromJsonValue<RegistrationType>().Should().Be(RegistrationType.LargeProducer);
    }

    [Fact]
    public void FromJsonValue_WhenInvalid_ShouldThrow()
    {
        var act = () => "INVALID".FromJsonValue<RegistrationType>();

        act.Should().Throw<JsonException>();
    }

    [Theory]
    [InlineData("gb-eng", "GB-ENG")]
    [InlineData("GB-ENG", "GB-ENG")]
    [InlineData("Gb-Eng", "GB-ENG")]
    [InlineData("GB-XXX", null)]
    [InlineData("England", null)]
    [InlineData("0", null)]
    [InlineData(" gb-eng ", null)]
    public void FindJsonValue_ShouldGiveTheJsonValueInAnyCaseOrNull(string value, string? expected)
    {
        value.FindJsonValue<RegulatorNation>().Should().Be(expected);
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    private enum FixtureType
    {
        Value1,
    }
}
