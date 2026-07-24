namespace AspNetJsonEngine.Services;

public sealed class UrlPatternMatcher : IUrlPatternMatcher
{
    public bool IsMatch(string? path, string? whitelist)
    {
        var normalizedPath = Normalize(path);
        return (whitelist ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(pattern => Matches(normalizedPath, Normalize(pattern)));
    }

    private static bool Matches(string path, string pattern) => pattern == "*"
        || (pattern.EndsWith("/*", StringComparison.Ordinal) && path.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase))
        || string.Equals(path, pattern, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string? value)
    {
        var path = (value ?? "/").Split('?', 2)[0].Trim();
        if (!path.StartsWith('/')) path = "/" + path;
        return path.Length > 1 ? path.TrimEnd('/') : path;
    }
}
