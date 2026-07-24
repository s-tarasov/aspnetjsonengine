namespace AspNetJsonEngine.Services;
public interface IUrlPatternMatcher { bool IsMatch(string? path, string? whitelist); }
