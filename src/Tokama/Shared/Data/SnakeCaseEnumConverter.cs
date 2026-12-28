using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Tokama.Shared.Data;

internal static class SnakeCaseEnumConverter
{
    /// <summary><c>AlreadyKnew</c> becomes <c>already_knew</c>.</summary>
    internal static string ToSnake(string name)
    {
        var result = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]))
            {
                if (i > 0)
                {
                    result.Append('_');
                }

                result.Append(char.ToLowerInvariant(name[i]));
            }
            else
            {
                result.Append(name[i]);
            }
        }

        return result.ToString();
    }

    internal static ValueConverter Create(Type enumType) =>
        (ValueConverter)Activator.CreateInstance(typeof(SnakeCaseEnumConverter<>).MakeGenericType(enumType))!;
}

internal sealed class SnakeCaseEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
    value => SnakeCaseEnumConverter.ToSnake(value.ToString()),
    text => Map.Reverse[text])
    where TEnum : struct, Enum
{
    private static class Map
    {
        internal static readonly Dictionary<string, TEnum> Reverse =
            Enum.GetValues<TEnum>().ToDictionary(v => SnakeCaseEnumConverter.ToSnake(v.ToString()));
    }
}
