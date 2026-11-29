using System.Globalization;
using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public static class JsNumber
{
    public static BsonValue ToBson(double value)
    {
        if (double.IsInteger(value) && value >= int.MinValue && value <= int.MaxValue && !(value == 0 && double.IsNegative(value)))
        {
            return new BsonInt32((int)value);
        }
        return new BsonDouble(value);
    }

    public static BsonValue ToBson(long value) =>
        value >= int.MinValue && value <= int.MaxValue ? new BsonInt32((int)value) : new BsonDouble(value);

    public static bool TryParse(string text, out double value)
    {
        var s = text.Trim();
        if (s.Length == 0)
        {
            value = 0;
            return true;
        }
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(s[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
        {
            value = hex;
            return true;
        }
        switch (s)
        {
            case "Infinity" or "+Infinity":
                value = double.PositiveInfinity;
                return true;
            case "-Infinity":
                value = double.NegativeInfinity;
                return true;
        }
        return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value);
    }

    public static string ToString(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }
        if (double.IsPositiveInfinity(value))
        {
            return "Infinity";
        }
        if (double.IsNegativeInfinity(value))
        {
            return "-Infinity";
        }
        if (value == 0)
        {
            return "0";
        }
        if (double.IsInteger(value) && Math.Abs(value) < 1e21)
        {
            return value.ToString("F0", CultureInfo.InvariantCulture);
        }
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        var e = text.IndexOf('E');
        if (e < 0)
        {
            return text;
        }
        var mantissa = text[..e];
        var exponent = int.Parse(text[(e + 1)..], CultureInfo.InvariantCulture);
        if (exponent >= -6 && exponent < 21)
        {
            return ((decimal)value).ToString(CultureInfo.InvariantCulture);
        }
        return $"{mantissa}e{(exponent >= 0 ? "+" : "-")}{Math.Abs(exponent)}";
    }
}

public static class JsDate
{
    private static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static BsonValue FromMilliseconds(double ms)
    {
        if (double.IsNaN(ms) || double.IsInfinity(ms))
        {
            return BsonNull.Value;
        }
        return new BsonDateTime((long)Math.Truncate(ms));
    }

    public static bool TryParse(string text, out DateTime value)
    {
        var styles = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, styles, out var parsed))
        {
            value = Schemas.TruncateToMilliseconds(DateTime.SpecifyKind(parsed, DateTimeKind.Utc));
            return true;
        }
        value = Epoch;
        return false;
    }

    public static string ToIsoString(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string ToDateString(DateTime value) =>
        value.ToUniversalTime().ToString("ddd MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture) + " GMT+0000 (Coordinated Universal Time)";
}
