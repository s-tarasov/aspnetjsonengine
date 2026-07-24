using System.Globalization;
using System.Text.Json;
using AspNetJsonEngine.Rendering;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;

[MemoryDiagnoser]
[SimpleJob(RunStrategy.Throughput, warmupCount: 3, iterationCount: 5)]
public class ZoneTransportBenchmarks
{
    private readonly ActionContext _actionContext = new(
        new DefaultHttpContext(),
        new RouteData(),
        new ActionDescriptor());
    private readonly RenderApiOptions _options = new()
    {
        BaseAddress = "http://renderapi",
        MaxZoneChars = 2_000_000,
        MaxSourceDescriptors = 8_192,
        MaxRequestBytes = 16 * 1024 * 1024
    };
    private string _html = "";
    private ZoneRenderPlan[] _zones = [];

    [Params(10_000, 100_000, 1_000_000)]
    public int CharacterCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        const string fragment = "<div class=\"widget\">Привет & \\\"JSON\\\"</div>";
        _html = string.Concat(Enumerable.Repeat(
            fragment,
            (CharacterCount / fragment.Length) + 1))[..CharacterCount];
        _zones =
        [
            new ZoneRenderPlan("Seo", "/unused.cshtml", ""),
            new ZoneRenderPlan("Header", "/unused.cshtml", _html),
            new ZoneRenderPlan("AfterContent", "/unused.cshtml", "")
        ];
    }

    [Benchmark(Baseline = true)]
    public async Task MaterializedDictionary()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        output.Write(_html.AsSpan());
        var request = new MaterializedRequest(
            default,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Seo"] = "",
                ["Header"] = output.ToString(),
                ["AfterContent"] = ""
            });
        await JsonSerializer.SerializeAsync(Stream.Null, request);
    }

    [Benchmark]
    public async Task SegmentedV2Transport()
    {
        using var content = new RazorRenderHttpContent<EmptyPageData>(
            "benchmark",
            default,
            RenderJsonContext.Default.EmptyPageData,
            _zones,
            PassthroughRenderer.Instance,
            _actionContext,
            _options);
        await content.CopyToAsync(Stream.Null, CancellationToken.None);
    }

    private sealed record MaterializedRequest(
        EmptyPageData Data,
        Dictionary<string, string> Zones);

    private sealed class PassthroughRenderer : IRazorZoneRenderer
    {
        public static readonly PassthroughRenderer Instance = new();

        public Task RenderAsync(
            ActionContext actionContext,
            ZoneRenderPlan zone,
            TextWriter output,
            CancellationToken cancellationToken)
        {
            output.Write((string)zone.Model);
            return Task.CompletedTask;
        }
    }
}
