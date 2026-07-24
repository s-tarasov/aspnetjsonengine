using AspNetJsonEngine.Services;

namespace AspNetJsonEngine.Tests;
public class UrlPatternMatcherTests
{
    private readonly IUrlPatternMatcher _matcher = new UrlPatternMatcher();
    [Theory]
    [InlineData("/anything", "*", true)]
    [InlineData("/about", "/about", true)]
    [InlineData("/about/", "/ABOUT", true)]
    [InlineData("/about?source=nav", "/about", true)]
    [InlineData("/catalog/item", "/catalog/*", true)]
    [InlineData("/catalog", "/catalog/*", false)]
    [InlineData("/contacts", "/about; /contacts ;/other", true)]
    [InlineData("/contact", "/contacts", false)]
    public void Matches_supported_whitelist_patterns(string path, string patterns, bool expected) => Assert.Equal(expected, _matcher.IsMatch(path, patterns));
}
