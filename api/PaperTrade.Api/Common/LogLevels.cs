namespace PaperTrade.Api.Common;

public static class LogLevels
{
    public static string Normalize(string? value)
    {
        var name = (value ?? "info").Trim().ToLowerInvariant();
        return name is "error" or "warn" or "info" or "debug" ? name : "info";
    }

    public static LogLevel ToLogLevel(string? value) => Normalize(value) switch
    {
        "error" => LogLevel.Error,
        "warn" => LogLevel.Warning,
        "debug" => LogLevel.Debug,
        _ => LogLevel.Information,
    };
}
