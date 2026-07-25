using System.Text.Json;
using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;

namespace AspNetJsonEngine.Tests;

public sealed class RazorRenderHttpContentTests
{
    [Fact]
    public async Task Produces_segmented_zone_strings_that_round_trip()
    {
        var boundaryText = new string('a', 2_047)
            + "😀"
            + new string('b', 40_000)
            + "\\\"\r\nПривет\u0301";
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Seo"] = boundaryText,
            ["Header"] = "<strong>trusted</strong>",
            ["AfterContent"] = ""
        };
        using var content = CreateContent(values);
        await using var stream = new MemoryStream();

        await content.CopyToAsync(stream, CancellationToken.None);
        using var document = JsonDocument.Parse(stream.ToArray());
        Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("data").ValueKind);
        var zones = document.RootElement.GetProperty("zones");
        Assert.Equal(boundaryText, zones.GetProperty("Seo").GetString());
        Assert.Equal("<strong>trusted</strong>", zones.GetProperty("Header").GetString());
        Assert.Equal("", zones.GetProperty("AfterContent").GetString());
    }

    [Fact]
    public async Task Is_single_use_and_has_no_computed_content_length()
    {
        using var content = CreateContent(new Dictionary<string, string>
        {
            ["Seo"] = "",
            ["Header"] = "",
            ["AfterContent"] = ""
        });

        await content.CopyToAsync(new MemoryStream(), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            content.CopyToAsync(new MemoryStream(), CancellationToken.None));
        Assert.Null(content.Headers.ContentLength);
        Assert.Equal("application/json", content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", content.Headers.ContentType.CharSet);
    }

    [Fact]
    public async Task Enforces_request_byte_limit()
    {
        var values = new Dictionary<string, string>
        {
            ["Seo"] = new string('x', 100),
            ["Header"] = "",
            ["AfterContent"] = ""
        };
        using var content = CreateContent(values, maxRequestBytes: 32);

        var exception = await Assert.ThrowsAsync<RenderPayloadTooLargeException>(() =>
            content.CopyToAsync(new MemoryStream(), CancellationToken.None));
        Assert.Equal(nameof(RenderApiOptions.MaxRequestBytes), exception.LimitKind);
    }

    private static RazorRenderHttpContent<EmptyPageData> CreateContent(
        IReadOnlyDictionary<string, string> values,
        long maxRequestBytes = 1_000_000)
    {
        var context = new ActionContext(
            new DefaultHttpContext(),
            new RouteData(),
            new ActionDescriptor());
        var zones = values.Select(pair =>
            new ZoneRenderPlan(pair.Key, "/unused.cshtml", pair.Value)).ToArray();
        return new RazorRenderHttpContent<EmptyPageData>(
            "test",
            default,
            RenderJsonContext.Default.EmptyPageData,
            zones,
            new DictionaryZoneRenderer(values),
            context,
            new RenderApiOptions
            {
                BaseAddress = "http://renderapi",
                MaxZoneChars = 1_000_000,
                MaxSourceDescriptors = 100,
                MaxRequestBytes = maxRequestBytes
            });
    }

    private sealed class DictionaryZoneRenderer(IReadOnlyDictionary<string, string> values)
        : IRazorZoneRenderer
    {
        public Task RenderAsync(
            ActionContext actionContext,
            ZoneRenderPlan zone,
            TextWriter output,
            CancellationToken cancellationToken)
        {
            output.Write(values[zone.Name]);
            return Task.CompletedTask;
        }
    }
}
