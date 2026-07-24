using AspNetJsonEngine.Models;
using AspNetJsonEngine.Services;
using Microsoft.AspNetCore.Http;

namespace AspNetJsonEngine.Rendering;

public sealed record ZoneRenderPlan(string Name, string PartialPath, object Model);
public sealed record SeoZoneViewModel(string Title, string? Description);
public sealed record WidgetZoneViewModel(IReadOnlyList<HtmlWidget> Widgets);

public interface IPageZonePlanFactory
{
    Task<IReadOnlyList<ZoneRenderPlan>> CreateAsync(
        PathString requestPath,
        string defaultTitle,
        CancellationToken cancellationToken);
}

internal sealed class PageZonePlanFactory(IContentService contentService) : IPageZonePlanFactory
{
    public async Task<IReadOnlyList<ZoneRenderPlan>> CreateAsync(
        PathString requestPath,
        string defaultTitle,
        CancellationToken cancellationToken)
    {
        var path = requestPath.Value ?? "/";
        var seo = await contentService.GetSeoAsync(path, cancellationToken);
        var header = await contentService.GetWidgetsAsync("Header", path, cancellationToken);
        var afterContent = await contentService.GetWidgetsAsync("AfterContent", path, cancellationToken);

        return
        [
            new("Seo", "/Views/Zones/_Seo.cshtml",
                new SeoZoneViewModel(seo?.Title ?? defaultTitle, seo?.Description)),
            new("Header", "/Views/Zones/_Header.cshtml", new WidgetZoneViewModel(header)),
            new("AfterContent", "/Views/Zones/_AfterContent.cshtml", new WidgetZoneViewModel(afterContent))
        ];
    }
}
