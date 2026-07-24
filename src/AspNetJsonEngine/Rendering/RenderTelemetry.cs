using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AspNetJsonEngine.Rendering;

internal static class RenderTelemetry
{
    public static readonly ActivitySource ActivitySource =
        new("AspNetJsonEngine.RenderApi");

    private static readonly Meter Meter = new("AspNetJsonEngine.RenderApi");
    public static readonly Counter<long> Calls = Meter.CreateCounter<long>("renderapi.calls");
    public static readonly Histogram<double> Duration =
        Meter.CreateHistogram<double>("renderapi.duration", "ms");
    public static readonly Histogram<double> ZoneDuration =
        Meter.CreateHistogram<double>("renderapi.zone.duration", "ms");
    public static readonly Histogram<long> ZoneCharacters =
        Meter.CreateHistogram<long>("renderapi.zone.characters", "{character}");
    public static readonly Histogram<long> RequestBytes =
        Meter.CreateHistogram<long>("renderapi.request.bytes", "By");
}
