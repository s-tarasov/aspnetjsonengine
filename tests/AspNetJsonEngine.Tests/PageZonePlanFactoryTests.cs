using AspNetJsonEngine.Models;
using AspNetJsonEngine.Rendering;
using AspNetJsonEngine.Services;
using Microsoft.AspNetCore.Http;

namespace AspNetJsonEngine.Tests;

public sealed class PageZonePlanFactoryTests
{
    [Fact]
    public async Task Creates_reserved_zones_in_order_and_uses_fallback_title()
    {
        var content = new StubContentService();
        var factory = new PageZonePlanFactory(content);
        using var cancellation = new CancellationTokenSource();

        var zones = await factory.CreateAsync(
            new PathString("/missing"),
            "Fallback",
            cancellation.Token);

        Assert.Equal(["Seo", "Header", "AfterContent"], zones.Select(zone => zone.Name));
        Assert.Equal("Fallback", Assert.IsType<SeoZoneViewModel>(zones[0].Model).Title);
        Assert.Single(Assert.IsType<WidgetZoneViewModel>(zones[1].Model).Widgets);
        Assert.Empty(Assert.IsType<WidgetZoneViewModel>(zones[2].Model).Widgets);
        Assert.All(content.ObservedTokens, token => Assert.Equal(cancellation.Token, token));
    }

    private sealed class StubContentService : IContentService
    {
        public List<CancellationToken> ObservedTokens { get; } = [];

        public Task<IReadOnlyList<HtmlWidget>> GetWidgetsAsync(
            string zone,
            string path,
            CancellationToken cancellationToken = default)
        {
            ObservedTokens.Add(cancellationToken);
            IReadOnlyList<HtmlWidget> widgets = zone == "Header"
                ? [new HtmlWidget { Html = "header" }]
                : [];
            return Task.FromResult(widgets);
        }

        public Task<SeoRecord?> GetSeoAsync(
            string path,
            CancellationToken cancellationToken = default)
        {
            ObservedTokens.Add(cancellationToken);
            return Task.FromResult<SeoRecord?>(null);
        }
    }
}
