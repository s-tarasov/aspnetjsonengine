using System.Net.Http.Json;
using System.Text.Json;
using AspNetJsonEngine.Rendering;

namespace AspNetJsonEngine.Tests;

public sealed class RenderJsonContentTests
{
    [Fact]
    public async Task Zone_strings_round_trip_through_JsonContent()
    {
        var boundaryText = new string('a', 2_047)
            + "😀"
            + new string('b', 40_000)
            + "\\\"\r\nПривет\u0301";
        var zones = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Seo"] = boundaryText,
            ["Header"] = "<strong>trusted</strong>",
            ["AfterContent"] = ""
        };
        var payload = new RenderApiRequest<EmptyPageData>(default, zones);
        using var content = JsonContent.Create(payload, options: RenderJson.Options);
        await using var stream = new MemoryStream();

        await content.CopyToAsync(stream, CancellationToken.None);

        stream.Position = 0;
        using var document = await JsonDocument.ParseAsync(stream);
        Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("data").ValueKind);
        var serializedZones = document.RootElement.GetProperty("zones");
        Assert.Equal(boundaryText, serializedZones.GetProperty("Seo").GetString());
        Assert.Equal("<strong>trusted</strong>", serializedZones.GetProperty("Header").GetString());
        Assert.Equal("", serializedZones.GetProperty("AfterContent").GetString());
    }

    [Fact]
    public void Uses_json_utf8_content_type()
    {
        var payload = new RenderApiRequest<EmptyPageData>(
            default,
            new Dictionary<string, string>(StringComparer.Ordinal));
        using var content = JsonContent.Create(payload, options: RenderJson.Options);

        Assert.Equal("application/json", content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", content.Headers.ContentType.CharSet);
    }
}
