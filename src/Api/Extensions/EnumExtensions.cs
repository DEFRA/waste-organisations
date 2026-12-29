using System.Text.Json;

namespace Defra.WasteOrganisations.Api.Extensions;

public static class EnumExtensions
{
    public static string ToJsonValue<TEnum>(this TEnum value)
        where TEnum : struct, Enum => JsonSerializer.Serialize(value).Trim('"');

    public static TEnum FromJsonValue<TEnum>(this string value)
        where TEnum : struct, Enum => JsonSerializer.Deserialize<TEnum>($"\"{value}\"");

    /// <summary>
    /// The JSON value of the <typeparamref name="TEnum"/> member that equals
    /// <paramref name="value"/> without regard to case, or null when no member does
    /// (spec 0017, Decisions).
    /// </summary>
    public static string? FindJsonValue<TEnum>(this string value)
        where TEnum : struct, Enum =>
        Enum.GetValues<TEnum>()
            .Select(member => member.ToJsonValue())
            .FirstOrDefault(jsonValue => string.Equals(jsonValue, value, StringComparison.OrdinalIgnoreCase));
}
