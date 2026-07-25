using System.IO.Pipelines;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AspNetJsonEngine.Rendering;

internal sealed class RazorRenderHttpContent<TModel> : HttpContent
{
    private const int PipeFlushThreshold = 32 * 1024;
    private readonly string _pageName;
    private readonly TModel _data;
    private readonly JsonTypeInfo<TModel> _jsonTypeInfo;
    private readonly IReadOnlyList<ZoneRenderPlan> _zones;
    private readonly IRazorZoneRenderer _renderer;
    private readonly ActionContext _actionContext;
    private readonly RenderApiOptions _options;
    private readonly ILogger _logger;
    private int _serializationStarted;

    public RazorRenderHttpContent(
        string pageName,
        TModel data,
        JsonTypeInfo<TModel> jsonTypeInfo,
        IReadOnlyList<ZoneRenderPlan> zones,
        IRazorZoneRenderer renderer,
        ActionContext actionContext,
        IOptions<RenderApiOptions> options)
        : this(pageName, data, jsonTypeInfo, zones, renderer, actionContext, options.Value, null)
    {
    }

    internal RazorRenderHttpContent(
        string pageName,
        TModel data,
        JsonTypeInfo<TModel> jsonTypeInfo,
        IReadOnlyList<ZoneRenderPlan> zones,
        IRazorZoneRenderer renderer,
        ActionContext actionContext,
        RenderApiOptions options,
        ILogger? logger = null)
    {
        _pageName = pageName;
        _data = data;
        _jsonTypeInfo = jsonTypeInfo;
        _zones = zones;
        _renderer = renderer;
        _actionContext = actionContext;
        _options = options;
        _logger = logger ?? NullLogger.Instance;
        Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeCoreAsync(stream, CancellationToken.None);

    protected override Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context,
        CancellationToken cancellationToken) =>
        SerializeCoreAsync(stream, cancellationToken);

    private async Task SerializeCoreAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _serializationStarted, 1) != 0)
            throw new InvalidOperationException("Render request content can only be serialized once.");

        cancellationToken.ThrowIfCancellationRequested();
        var pipe = PipeWriter.Create(stream, new StreamPipeWriterOptions(
            minimumBufferSize: 4 * 1024,
            leaveOpen: true));
        var writer = new Utf8JsonWriter(pipe, new JsonWriterOptions
        {
            Indented = false,
            SkipValidation = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        Exception? failure = null;
        try
        {
            writer.WriteStartObject();
            writer.WritePropertyName("data");
            JsonSerializer.Serialize(writer, _data, _jsonTypeInfo);
            CheckRequestLimit(writer, null);
            if (pipe.UnflushedBytes + writer.BytesPending >= PipeFlushThreshold)
            {
                writer.Flush();
                await FlushPipeAsync(pipe, cancellationToken);
            }

            writer.WriteStartObject("zones");
            foreach (var zone in _zones)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var zoneStarted = Stopwatch.GetTimestamp();
                using var buffer = new ZoneRenderBuffer(
                    cancellationToken,
                    _options.MaxZoneChars,
                    _options.MaxSourceDescriptors,
                    _pageName,
                    zone.Name);

                try
                {
                    await _renderer.RenderAsync(_actionContext, zone, buffer, cancellationToken);
                }
                catch (RenderPayloadTooLargeException)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    throw new ZoneRenderingException(_pageName, zone.Name, exception);
                }

                RenderTelemetry.ZoneDuration.Record(
                    Stopwatch.GetElapsedTime(zoneStarted).TotalMilliseconds,
                    new KeyValuePair<string, object?>("render.zone", zone.Name));
                RenderTelemetry.ZoneCharacters.Record(
                    buffer.Length,
                    new KeyValuePair<string, object?>("render.zone", zone.Name));

                cancellationToken.ThrowIfCancellationRequested();
                writer.WritePropertyName(zone.Name);
                foreach (var source in buffer.GetSources())
                {
                    for (var offset = 0; offset < source.Length; offset += ZoneRenderBuffer.MutableSegmentSize)
                    {
                        var count = Math.Min(
                            ZoneRenderBuffer.MutableSegmentSize,
                            source.Length - offset);
                        writer.WriteStringValueSegment(
                            source.AsSpan().Slice(offset, count),
                            isFinalSegment: false);
                        CheckRequestLimit(writer, zone.Name);

                        if (pipe.UnflushedBytes + writer.BytesPending >= PipeFlushThreshold)
                        {
                            writer.Flush();
                            await FlushPipeAsync(pipe, cancellationToken);
                        }
                    }
                }

                writer.WriteStringValueSegment(ReadOnlySpan<char>.Empty, isFinalSegment: true);
                CheckRequestLimit(writer, zone.Name);
                if (pipe.UnflushedBytes + writer.BytesPending >= PipeFlushThreshold)
                {
                    writer.Flush();
                    await FlushPipeAsync(pipe, cancellationToken);
                }
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            CheckRequestLimit(writer, null);
            writer.Flush();
            await FlushPipeAsync(pipe, cancellationToken);
            RenderTelemetry.RequestBytes.Record(
                writer.BytesCommitted,
                new KeyValuePair<string, object?>("render.page", _pageName));
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            try
            {
                writer.Dispose();
            }
            catch (Exception cleanupException) when (failure is not null)
            {
                _logger.LogWarning(
                    "Utf8JsonWriter cleanup failed for page {Page}. Exception type: {ExceptionType}.",
                    _pageName,
                    cleanupException.GetType().Name);
            }

            try
            {
                await pipe.CompleteAsync(failure);
            }
            catch (Exception cleanupException) when (failure is not null)
            {
                _logger.LogWarning(
                    "PipeWriter cleanup failed for page {Page}. Exception type: {ExceptionType}.",
                    _pageName,
                    cleanupException.GetType().Name);
            }
        }
    }

    private void CheckRequestLimit(Utf8JsonWriter writer, string? zoneName)
    {
        var observed = writer.BytesCommitted + writer.BytesPending;
        if (observed > _options.MaxRequestBytes)
        {
            throw new RenderPayloadTooLargeException(
                _pageName,
                zoneName,
                nameof(RenderApiOptions.MaxRequestBytes),
                observed,
                _options.MaxRequestBytes);
        }
    }

    private static async Task FlushPipeAsync(PipeWriter pipe, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await pipe.FlushAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (result.IsCanceled)
            throw new OperationCanceledException(cancellationToken);
        if (result.IsCompleted)
            throw new IOException("The RenderAPI request stream completed before serialization finished.");
    }
}
