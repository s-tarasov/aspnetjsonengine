using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AspNetJsonEngine.Tests;

public sealed class PageIntegrationTests : IClassFixture<RenderApiWebApplicationFactory>
{
    private readonly HttpClient _client;

    public PageIntegrationTests(RenderApiWebApplicationFactory factory) =>
        _client = factory.CreateClient();

    [Theory]
    [InlineData("/", "home", "Главная — Json Engine", "Главная страница Json Engine", "Общее объявление", "Виджет «О нас»", "Как нас найти")]
    [InlineData("/about", "about", "О нас — Json Engine", "Информация о Json Engine", "Виджет «О нас»", "Как нас найти", "")]
    [InlineData("/contacts", "contacts", "Контакты — Json Engine", "Контактная информация Json Engine", "Как нас найти", "Виджет «О нас»", "")]
    public async Task Public_pages_are_rendered_through_RenderAPI(
        string path,
        string page,
        string title,
        string description,
        string expected,
        string absent,
        string alsoAbsent)
    {
        var html = await _client.GetStringAsync(path);
        var decodedHtml = WebUtility.HtmlDecode(html);

        Assert.Contains($"<render-page>{page}</render-page>", decodedHtml);
        Assert.Contains($"<title>{title}</title>", decodedHtml);
        Assert.Contains($"<meta name=\"description\" content=\"{description}\"", decodedHtml);
        Assert.Contains("Общее объявление", decodedHtml);
        Assert.Contains(expected, decodedHtml);
        if (!string.IsNullOrEmpty(absent)) Assert.DoesNotContain(absent, decodedHtml);
        if (!string.IsNullOrEmpty(alsoAbsent)) Assert.DoesNotContain(alsoAbsent, decodedHtml);
        Assert.DoesNotContain("<main>", decodedHtml);
    }
}

public sealed class RenderApiWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRenderApiClient>();
            services.AddSingleton<IRenderApiClient, TemplateRenderApiClient>();
        });
    }
}

internal sealed class TemplateRenderApiClient : IRenderApiClient
{
    public async Task<HttpResponseMessage> SendAsync(
        string pageName,
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var requestBody = new MemoryStream();
        await content.CopyToAsync(requestBody, cancellationToken);
        using var document = JsonDocument.Parse(requestBody.ToArray());
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.GetProperty("data").ValueKind);
        var zones = root.GetProperty("zones");
        Assert.Equal(["Seo", "Header", "AfterContent"],
            zones.EnumerateObject().Select(property => property.Name));

        var html = $"<html><render-page>{pageName}</render-page><head>" +
            zones.GetProperty("Seo").GetString() + "</head><body>" +
            zones.GetProperty("Header").GetString() +
            zones.GetProperty("AfterContent").GetString() + "</body></html>";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        };
    }
}
