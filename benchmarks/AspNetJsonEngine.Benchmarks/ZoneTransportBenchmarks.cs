using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AspNetJsonEngine.Rendering;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;

[MemoryDiagnoser]
[SimpleJob(RunStrategy.Throughput, warmupCount: 3, iterationCount: 5)]
public class ZoneTransportBenchmarks
{
    private string _html = "";

    [Params(10_000, 100_000, 1_000_000)]
    public int CharacterCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        const string fragment = "<div class=\"widget\">Привет & \\\"JSON\\\"</div>";
        _html = string.Concat(Enumerable.Repeat(
            fragment,
            (CharacterCount / fragment.Length) + 1))[..CharacterCount];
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
    public async Task JsonContentV3Transport()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        output.Write(_html.AsSpan());
        var request = new RenderApiRequest<EmptyPageData>(
            default,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Seo"] = "",
                ["Header"] = output.ToString(),
                ["AfterContent"] = ""
            });
        using var content = JsonContent.Create(request, options: RenderJson.Options);
        await content.CopyToAsync(Stream.Null, CancellationToken.None);
    }

    private sealed record MaterializedRequest(
        EmptyPageData Data,
        Dictionary<string, string> Zones);
}
