using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AspNetJsonEngine.Rendering;

internal sealed class RenderApiResultExecutor(
    IPageZonePlanFactory zonePlanFactory,
    IRazorZoneRenderer zoneRenderer,
    IRenderApiClient renderApiClient,
    RenderExecutionContext executionContext,
    IOptions<RenderApiOptions> options,
    ILogger<RenderApiResultExecutor> logger) : IRenderApiResultExecutor
{
    private static readonly string[] ReservedZoneNames = ["Seo", "Header", "AfterContent"];
    private readonly RenderApiOptions _options = options.Value;

    public async Task ExecuteAsync<TModel>(
        ActionContext actionContext,
        RenderApiResult<TModel> result,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actionContext);
        ArgumentNullException.ThrowIfNull(result);
        var started = Stopwatch.GetTimestamp();
        using var activity = RenderTelemetry.ActivitySource.StartActivity(
            "AspNetJsonEngine.RenderApi.Render",
            ActivityKind.Client);
        activity?.SetTag("render.page", result.PageName);

        using var timeoutSource = new CancellationTokenSource(_options.EndToEndTimeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        var linkedToken = linkedSource.Token;
        executionContext.SetCancellationToken(linkedToken);

        string outcome = "success";
        var publicResponseApplied = false;
        try
        {
            ValidateResult(result);
            var zones = await zonePlanFactory.CreateAsync(
                actionContext.HttpContext.Request.Path,
                result.DefaultTitle,
                linkedToken);
            ValidateZones(zones);
            activity?.SetTag("render.zone_count", zones.Count);

            var renderedZones = new Dictionary<string, string>(
                zones.Count,
                StringComparer.Ordinal);
            foreach (var zone in zones)
            {
                linkedToken.ThrowIfCancellationRequested();
                var zoneStarted = Stopwatch.GetTimestamp();
                string html;
                try
                {
                    html = await zoneRenderer.RenderAsync(
                        actionContext,
                        zone,
                        linkedToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    throw new ZoneRenderingException(
                        result.PageName,
                        zone.Name,
                        exception);
                }

                RenderTelemetry.ZoneDuration.Record(
                    Stopwatch.GetElapsedTime(zoneStarted).TotalMilliseconds,
                    new KeyValuePair<string, object?>("render.zone", zone.Name));
                RenderTelemetry.ZoneCharacters.Record(
                    html.Length,
                    new KeyValuePair<string, object?>("render.zone", zone.Name));
                renderedZones.Add(zone.Name, html);
            }

            var payload = new RenderApiRequest<TModel>(result.Data, renderedZones);
            using var content = JsonContent.Create(payload, options: RenderJson.Options);
            using var upstreamResponse = await renderApiClient.SendAsync(
                result.PageName,
                content,
                linkedToken);

            ValidateUpstreamResponse(upstreamResponse);
            var response = actionContext.HttpContext.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "text/html; charset=utf-8";
            publicResponseApplied = true;
            activity?.SetTag("http.response.status_code", StatusCodes.Status200OK);

            await using var upstreamStream = await upstreamResponse.Content
                .ReadAsStreamAsync(linkedToken);
            await upstreamStream.CopyToAsync(response.Body, linkedToken);
        }
        catch (Exception exception)
        {
            outcome = await HandleFailureAsync(
                actionContext.HttpContext,
                result.PageName,
                exception,
                cancellationToken,
                timeoutSource,
                publicResponseApplied,
                activity);
        }
        finally
        {
            var durationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            RenderTelemetry.Calls.Add(1,
                new KeyValuePair<string, object?>("render.page", result.PageName),
                new KeyValuePair<string, object?>("render.outcome", outcome));
            RenderTelemetry.Duration.Record(durationMs,
                new KeyValuePair<string, object?>("render.page", result.PageName),
                new KeyValuePair<string, object?>("render.outcome", outcome));
        }
    }

    private static void ValidateResult<TModel>(RenderApiResult<TModel> result)
    {
        if (string.IsNullOrWhiteSpace(result.PageName) || result.PageName.Length > 128 ||
            result.PageName.Any(char.IsControl))
            throw new ArgumentException("PageName must be a non-empty, bounded value without control characters.");
        if (string.IsNullOrWhiteSpace(result.DefaultTitle))
            throw new ArgumentException("DefaultTitle must not be empty.");
    }

    private static void ValidateZones(IReadOnlyList<ZoneRenderPlan> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        if (zones.Count != ReservedZoneNames.Length)
            throw new InvalidOperationException("The zone plan must contain exactly three reserved zones.");

        for (var index = 0; index < zones.Count; index++)
        {
            var zone = zones[index] ?? throw new InvalidOperationException("A zone plan must not be null.");
            if (string.IsNullOrWhiteSpace(zone.Name) || zone.Name != ReservedZoneNames[index])
                throw new InvalidOperationException("Reserved zones must use the configured names and order.");
            if (string.IsNullOrWhiteSpace(zone.PartialPath) || !zone.PartialPath.StartsWith("/", StringComparison.Ordinal))
                throw new InvalidOperationException($"Zone '{zone.Name}' must use an absolute partial path.");
            ArgumentNullException.ThrowIfNull(zone.Model);
        }
    }

    private static void ValidateUpstreamResponse(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.OK)
            throw new RenderApiContractException($"RenderAPI returned status {(int)response.StatusCode}.");

        var contentType = response.Content.Headers.ContentType;
        if (contentType is null ||
            !string.Equals(contentType.MediaType, "text/html", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(contentType.CharSet) ||
            !IsUtf8(contentType.CharSet))
        {
            throw new RenderApiContractException("RenderAPI returned an invalid content type.");
        }
    }

    private static bool IsUtf8(string charset)
    {
        try
        {
            return string.Equals(
                Encoding.GetEncoding(charset.Trim('"')).WebName,
                Encoding.UTF8.WebName,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private async Task<string> HandleFailureAsync(
        HttpContext context,
        string pageName,
        Exception exception,
        CancellationToken callerToken,
        CancellationTokenSource timeoutSource,
        bool publicResponseApplied,
        Activity? activity)
    {
        string outcome;
        int? statusCode = null;
        string? title = null;

        if (callerToken.IsCancellationRequested || context.RequestAborted.IsCancellationRequested)
        {
            outcome = "canceled";
            logger.LogDebug("Render canceled by caller for page {Page}.", pageName);
        }
        else if (timeoutSource.IsCancellationRequested)
        {
            outcome = "timeout";
            statusCode = StatusCodes.Status504GatewayTimeout;
            title = "Render operation timed out.";
            logger.LogWarning("Render deadline expired for page {Page}.", pageName);
        }
        else if (exception is ZoneRenderingException zoneException)
        {
            outcome = "zone_error";
            statusCode = StatusCodes.Status500InternalServerError;
            title = "Render operation failed.";
            logger.LogError(
                "Local Razor rendering failed for page {Page}, zone {Zone}. Exception type: {ExceptionType}.",
                pageName,
                zoneException.ZoneName,
                exception.GetType().Name);
        }
        else if (exception is RenderApiContractException)
        {
            outcome = "upstream_contract";
            statusCode = StatusCodes.Status502BadGateway;
            title = "Rendering service returned an invalid response.";
            logger.LogWarning(
                "RenderAPI contract failure for page {Page}. Exception type: {ExceptionType}.",
                pageName,
                exception.GetType().Name);
        }
        else if (exception is HttpRequestException or IOException)
        {
            outcome = "upstream_error";
            statusCode = StatusCodes.Status502BadGateway;
            title = "Rendering service is unavailable.";
            logger.LogError(
                "RenderAPI request failed for page {Page}. Exception type: {ExceptionType}.",
                pageName,
                exception.GetType().Name);
        }
        else
        {
            outcome = "local_error";
            statusCode = StatusCodes.Status500InternalServerError;
            title = "Render operation failed.";
            logger.LogError(
                "Local render operation failed for page {Page}. Exception type: {ExceptionType}.",
                pageName,
                exception.GetType().Name);
        }

        activity?.SetTag("error.type", outcome);
        activity?.SetStatus(ActivityStatusCode.Error);

        if (publicResponseApplied || context.Response.HasStarted || statusCode is null)
        {
            context.Abort();
            return outcome;
        }

        context.Response.Clear();
        await Results.Problem(
            statusCode: statusCode,
            title: title,
            extensions: new Dictionary<string, object?>
            {
                ["correlationId"] = context.TraceIdentifier
            }).ExecuteAsync(context);
        return outcome;
    }
}
