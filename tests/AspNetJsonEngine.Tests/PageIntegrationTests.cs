using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;

namespace AspNetJsonEngine.Tests;
public class PageIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    public PageIntegrationTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Theory]
    [InlineData("/", "Главная — Json Engine", "Главная страница Json Engine", "Общее объявление", "Виджет «О нас»", "Как нас найти")]
    [InlineData("/about", "О нас — Json Engine", "Информация о Json Engine", "Виджет «О нас»", "Как нас найти", "")]
    [InlineData("/contacts", "Контакты — Json Engine", "Контактная информация Json Engine", "Как нас найти", "Виджет «О нас»", "")]
    public async Task Public_pages_render_layout_seo_and_only_matching_widgets(string path, string title, string description, string expected, string absent, string alsoAbsent)
    {
        var html = await _client.GetStringAsync(path);
        var decodedHtml = WebUtility.HtmlDecode(html);
        Assert.Contains($"<title>{title}</title>", decodedHtml);
        Assert.Contains($"<meta name=\"description\" content=\"{description}\"", decodedHtml);
        Assert.Contains("Общее объявление", decodedHtml);
        Assert.Contains(expected, decodedHtml);
        if (!string.IsNullOrEmpty(absent)) Assert.DoesNotContain(absent, decodedHtml);
        if (!string.IsNullOrEmpty(alsoAbsent)) Assert.DoesNotContain(alsoAbsent, decodedHtml);
    }
}
