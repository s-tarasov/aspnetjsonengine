using AspNetJsonEngine.Models;
using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetJsonEngine.Tests;

public sealed class RazorZoneRendererTests(RenderApiWebApplicationFactory factory)
    : IClassFixture<RenderApiWebApplicationFactory>
{
    [Fact]
    public async Task Seo_is_encoded_and_header_view_component_preserves_trusted_widgets()
    {
        using var scope = factory.Services.CreateScope();
        var renderer = scope.ServiceProvider.GetRequiredService<IRazorZoneRenderer>();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor());

        using var seoOutput = new StringWriter();
        await renderer.RenderAsync(
            actionContext,
            new ZoneRenderPlan(
                "Seo",
                "/Views/Zones/_Seo.cshtml",
                new SeoZoneViewModel("<b>&", "\"quoted\"")),
            seoOutput,
            CancellationToken.None);
        Assert.Contains("<title>&lt;b&gt;&amp;</title>", seoOutput.ToString());
        Assert.Contains("content=\"&quot;quoted&quot;\"", seoOutput.ToString());

        using var widgetOutput = new StringWriter();
        await renderer.RenderAsync(
            actionContext,
            new ZoneRenderPlan(
                "Header",
                "/Views/Zones/_Header.cshtml",
                new WidgetZoneViewModel(
                [
                    new HtmlWidget { Html = "<script>trusted()</script>" }
                ])),
            widgetOutput,
            CancellationToken.None);
        Assert.Contains("<script>trusted()</script>", widgetOutput.ToString());
        Assert.DoesNotContain("&lt;script&gt;", widgetOutput.ToString());
    }

    [Fact]
    public async Task Empty_widget_list_produces_empty_zone()
    {
        using var scope = factory.Services.CreateScope();
        var renderer = scope.ServiceProvider.GetRequiredService<IRazorZoneRenderer>();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider
        };
        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor());
        using var output = new StringWriter();

        await renderer.RenderAsync(
            actionContext,
            new ZoneRenderPlan(
                "AfterContent",
                "/Views/Zones/_AfterContent.cshtml",
                new WidgetZoneViewModel([])),
            output,
            CancellationToken.None);

        Assert.Equal(string.Empty, output.ToString());
    }
}
