namespace PaperTrade.Api.Config;

public static class DotEnv
{
    public static string? Load(string contentRoot)
    {
        if (Environment.GetEnvironmentVariable("NODE_ENV") == "production")
        {
            return null;
        }
        var file = ResolveFile(contentRoot);
        if (file is null)
        {
            return null;
        }
        foreach (var (key, value) in Parse(File.ReadAllLines(file)))
        {
            if (Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
        return file;
    }

    private static string? ResolveFile(string contentRoot)
    {
        var explicitFile = Environment.GetEnvironmentVariable("ENV_FILE");
        if (!string.IsNullOrEmpty(explicitFile))
        {
            return File.Exists(explicitFile) ? Path.GetFullPath(explicitFile) : null;
        }
        string[] candidates =
        [
            Path.Combine(contentRoot, ".env"),
            Path.Combine(contentRoot, "..", "..", "server", ".env"),
        ];
        return candidates.Where(File.Exists).Select(Path.GetFullPath).FirstOrDefault();
    }

    public static IEnumerable<(string Key, string Value)> Parse(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line["export ".Length..].TrimStart();
            }
            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'' || value[0] == '`'))
            {
                var quote = value[0];
                var close = value.IndexOf(quote, 1);
                value = close > 0 ? value[1..close] : value[1..];
                if (quote == '"')
                {
                    value = value.Replace("\\n", "\n").Replace("\\r", "\r");
                }
            }
            else
            {
                var hash = value.IndexOf(" #", StringComparison.Ordinal);
                if (hash >= 0)
                {
                    value = value[..hash].TrimEnd();
                }
            }
            yield return (key, value);
        }
    }
}
