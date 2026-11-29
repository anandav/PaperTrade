using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Common;

public static partial class Js
{
    [GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?\z")]
    private static partial Regex DecimalLiteral();

    [GeneratedRegex(@"^0([xX][0-9a-fA-F]+|[oO][0-7]+|[bB][01]+)\z")]
    private static partial Regex RadixLiteral();

    public static bool Truthy(BsonValue? value) => value switch
    {
        null => false,
        { IsBsonNull: true } or { IsBsonUndefined: true } => false,
        { IsBoolean: true } => value.AsBoolean,
        { IsString: true } => value.AsString.Length > 0,
        { IsNumeric: true } => value.ToDouble() is var d && d != 0 && !double.IsNaN(d),
        _ => true,
    };

    public static BsonValue? Or(BsonValue? left, BsonValue? right) => Truthy(left) ? left : right;

    public static string ToString(BsonValue? value) => value switch
    {
        null or { IsBsonUndefined: true } => "undefined",
        { IsBsonNull: true } => "null",
        { IsString: true } => value.AsString,
        { IsBoolean: true } => value.AsBoolean ? "true" : "false",
        { IsNumeric: true } => JsNumber.ToString(value.ToDouble()),
        { IsObjectId: true } => value.AsObjectId.ToString(),
        BsonArray array => string.Join(",", array.Select(v => v.IsBsonNull || v.IsBsonUndefined ? "" : ToString(v))),
        _ => "[object Object]",
    };

    public static double ToNumber(BsonValue? value) => value switch
    {
        null or { IsBsonUndefined: true } => double.NaN,
        { IsBsonNull: true } => 0,
        { IsBoolean: true } => value.AsBoolean ? 1 : 0,
        { IsNumeric: true } => value.ToDouble(),
        { IsString: true } => StringToNumber(value.AsString),
        BsonArray => StringToNumber(ToString(value)),
        _ => double.NaN,
    };

    public static double StringToNumber(string text)
    {
        var s = Trim(text);
        if (s.Length == 0)
        {
            return 0;
        }
        switch (s)
        {
            case "Infinity" or "+Infinity":
                return double.PositiveInfinity;
            case "-Infinity":
                return double.NegativeInfinity;
        }
        if (RadixLiteral().IsMatch(s))
        {
            var radix = char.ToLowerInvariant(s[1]) switch { 'x' => 16, 'o' => 8, _ => 2 };
            var result = BigInteger.Zero;
            foreach (var c in s[2..])
            {
                result = result * radix + Convert.ToInt32(c.ToString(), 16);
            }
            return (double)result;
        }
        if (DecimalLiteral().IsMatch(s))
        {
            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        return double.NaN;
    }

    public static bool IsJsWhiteSpace(char c) => c switch
    {
        '\t' or '\n' or '\v' or '\f' or '\r' or ' ' => true,
        _ => (int)c is 0xA0 or 0x1680 or 0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000 or 0xFEFF or (>= 0x2000 and <= 0x200A),
    };

    public static string Trim(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && IsJsWhiteSpace(text[start]))
        {
            start++;
        }
        while (end > start && IsJsWhiteSpace(text[end - 1]))
        {
            end--;
        }
        return text[start..end];
    }

    public static string ToUpperCase(string text)
    {
        var upper = text.ToUpperInvariant();
        if (upper.All(char.IsAscii))
        {
            return upper;
        }
        var builder = new StringBuilder(upper.Length);
        foreach (var c in upper)
        {
            builder.Append(c switch
            {
                'ß' => "SS",
                'ﬀ' => "FF",
                'ﬁ' => "FI",
                'ﬂ' => "FL",
                'ﬃ' => "FFI",
                'ﬄ' => "FFL",
                'ﬅ' or 'ﬆ' => "ST",
                _ => c.ToString(),
            });
        }
        return builder.ToString();
    }

    public static BsonValue Number(double value) => JsNumber.ToBson(value);

    public static bool LooseEqualsString(BsonValue? value, string target) => value switch
    {
        { IsString: true } s => s.AsString == target,
        BsonArray => ToString(value) == target,
        _ => false,
    };

    public static string EncodeUriComponent(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var sb = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '!' or '~' or '*' or '\'' or '(' or ')'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }
}
