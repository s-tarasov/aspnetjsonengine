# Proto v2: MVC rendering through RenderAPI with streaming Razor zones

## 1. Summary

`AspNetJsonEngine` remains an ASP.NET Core 10 MVC application, but public actions no longer render the final page with a local layout. A controller returns a custom `RenderApiResult<TModel>` that identifies the RenderAPI page template and supplies its typed page model. A result executor selects SEO and widgets, renders every zone through a local Razor partial, serializes the page model and zones into the RenderAPI JSON request, and forwards the returned HTML to the caller.

The transport contract remains a JSON object whose `zones` property is a dictionary from zone name to HTML string. The implementation does not materialize that dictionary as `Dictionary<string, string>` and does not create one large CLR `string` for a zone. Razor output is captured in small pooled character segments and emitted as one logical JSON string with `.NET 10` `Utf8JsonWriter.WriteStringValueSegment` calls.

The default zone implementation is a Razor partial. A complex zone may internally invoke a View Component from its zone partial. This keeps one transport/rendering mechanism for every zone while retaining the native MVC component model where it adds value.

## 2. Goals

- Route final rendering of `/`, `/about`, and `/contacts` through `POST /render?page={pageName}`.
- Keep page templates owned by RenderAPI.
- Send SEO tags and widgets as `zones: { name: html }`.
- Preserve the current matching, ordering, SEO fallback, and trusted-widget behavior.
- Keep zone HTML convenient to author in `.cshtml` with Razor encoding and Tag Helpers.
- Avoid an aggregated zone `string`, a serialized JSON `string`, and other request-size-proportional contiguous buffers in `AspNetJsonEngine`.
- Keep buffers owned by the V2 zone transport below the LOH threshold under worst-case JSON escaping; framework and source-data allocations are measured but cannot be categorically prohibited.
- Support a View Component inside a zone without converting `IHtmlContent` to `string`.
- Propagate cancellation and apply deterministic error handling.
- Make the outgoing request contract and allocation behavior testable independently from the RenderAPI implementation.

## 3. Non-goals

- Implementing or optimizing RenderAPI itself, including its current stub.
- Designing RenderAPI templates.
- Changing SQLite schema, URL pattern semantics, seed data, or administrative content workflows.
- Solving database-query or content-cache performance in this iteration.
- Adding retries, queues, local-render fallback, output caching, or distributed caching.
- Streaming an individual database field from SQLite; EF Core continues to materialize each stored widget HTML value as a `string`.
- Supporting arbitrary local layouts for remotely rendered public pages.

## 4. External contract

### 4.1 Request

```http
POST /render?page=about
Content-Type: application/json; charset=utf-8
```

```json
{
  "data": {},
  "zones": {
    "Seo": "<title>О нас — Json Engine</title><meta name=\"description\" content=\"Информация о Json Engine\">",
    "Header": "<div class=\"widget common\">Общее объявление</div><div class=\"widget about\">Виджет «О нас»</div>",
    "AfterContent": ""
  }
}
```

- `page` is supplied by controller code and is URL-escaped before being added to the query string.
- `data` is the strongly typed page-specific model. It is `{}` for the current static prototype pages.
- `zones` is a JSON object. Every value is one JSON string even when it is written to the network in multiple segments.
- Zone names are case-sensitive and use ordinal comparison.
- V2 reserves `Seo`, `Header`, and `AfterContent`.
- All three reserved zones are always present. A zone without content is written as an empty string.
- Duplicate zone names are a local configuration error and fail the request before the duplicate is serialized.
- Property order is deterministic (`data`, then zones in the order above) for diagnostics and tests, but RenderAPI must not depend on JSON property order.

### 4.2 Response

- A successful RenderAPI response must be exactly `200 OK` with media type `text/html` and UTF-8 charset. Missing or different media type, missing or non-UTF-8 charset, `204`, `206`, and other statuses are treated as an upstream contract failure.
- The executor copies the response content stream to `HttpResponse.Body`; it never calls `ReadAsStringAsync` or `GetStringAsync`.
- Hop-by-hop response headers are not forwarded.
- Upstream headers are validated before any public response header is changed. The public response then uses `200 OK` and the validated upstream content type.

## 5. Target request flow

```text
HomeController
  -> RenderApiResult<TModel>
  -> RenderApiResultExecutor
  -> PageZonePlanFactory
       -> IContentService
       -> SeoZoneViewModel
       -> HeaderZoneViewModel
       -> AfterContentZoneViewModel
  -> RazorRenderHttpContent
       -> Razor partial / optional nested View Component
       -> ZoneRenderBuffer
       -> Utf8JsonWriter.WriteStringValueSegment
       -> RenderAPI request stream
  -> RenderAPI response stream
  -> HttpResponse.Body
```

The executor awaits the entire upstream exchange inside the original MVC request scope. The custom `HttpContent`, its Razor services, zone models, pooled buffers, and the controller's request services therefore remain alive until serialization completes.

## 6. MVC result contract

### 6.1 `RenderApiResult<TModel>`

```csharp
public sealed class RenderApiResult<TModel> : IActionResult
{
    public required string PageName { get; init; }
    public required TModel Data { get; init; }
    public required JsonTypeInfo<TModel> JsonTypeInfo { get; init; }
    public required string DefaultTitle { get; init; }

    public Task ExecuteResultAsync(ActionContext context);
}
```

The result resolves the scoped `IRenderApiResultExecutor` from `HttpContext.RequestServices` and delegates to its generic `ExecuteAsync` method. It contains no HTTP or Razor implementation logic.

`JsonTypeInfo<TModel>` is mandatory so page-data serialization uses a source-generated `System.Text.Json` contract. Reflection-based metadata creation is not used on this path.

For pages without data, V2 defines an allocation-free empty value:

```csharp
public readonly record struct EmptyPageData;
```

Example controller action:

```csharp
[HttpGet("/about")]
public IActionResult About() => new RenderApiResult<EmptyPageData>
{
    PageName = "about",
    Data = default,
    JsonTypeInfo = RenderJsonContext.Default.EmptyPageData,
    DefaultTitle = "О нас"
};
```

The three page mappings are:

| Route | `page` | `DefaultTitle` |
|---|---|---|
| `/` | `home` | `Главная` |
| `/about` | `about` | `О нас` |
| `/contacts` | `contacts` | `Контакты` |

### 6.2 Result executor

```csharp
public interface IRenderApiResultExecutor
{
    Task ExecuteAsync<TModel>(
        ActionContext actionContext,
        RenderApiResult<TModel> result,
        CancellationToken cancellationToken);
}
```

The scoped executor performs the following steps:

1. Create the end-to-end deadline CTS and link it with `HttpContext.RequestAborted`.
2. Validate `PageName`, `DefaultTitle`, and the generated JSON metadata.
3. Ask `IPageZonePlanFactory` for an ordered zone plan using the linked token.
4. Validate all zone names, uniqueness, partial paths, and models before opening the upstream request.
5. Create a fresh `HttpRequestMessage` and single-use `RazorRenderHttpContent<TModel>`.
6. Send with `HttpCompletionOption.ResponseHeadersRead` and the linked token.
7. Validate the upstream status and content type.
8. Copy the upstream content stream directly into the MVC response body with the same linked token.
9. Dispose the request, content, upstream response, timeout sources, and any remaining pooled zone buffers in `finally` blocks.

The MVC response is not started until RenderAPI response headers have been received and validated. A local Razor or connection failure can therefore still be returned as a normal local error response.

Zone plan and Razor failures are wrapped in `ZoneRenderingException`, which carries the page name, zone name, and original exception without including HTML. Because an exception thrown by `HttpContent.SerializeToStreamAsync` may be wrapped by `HttpClient`, the executor searches the exception chain for `ZoneRenderingException` before classifying a failure as an upstream connection error.

## 7. Zone plan

### 7.1 Models

```csharp
public sealed record ZoneRenderPlan(
    string Name,
    string PartialPath,
    object Model);

public sealed record SeoZoneViewModel(
    string Title,
    string? Description);

public sealed record WidgetZoneViewModel(
    IReadOnlyList<HtmlWidget> Widgets);
```

`IPageZonePlanFactory` returns exactly three plans in V2:

```csharp
public interface IPageZonePlanFactory
{
    Task<IReadOnlyList<ZoneRenderPlan>> CreateAsync(
        PathString requestPath,
        string defaultTitle,
        CancellationToken cancellationToken);
}
```

The existing content-service methods gain a `CancellationToken` parameter and pass it to EF Core terminal operations. The plan factory always supplies the render operation's linked deadline token; it does not silently fall back to `CancellationToken.None`.

| Zone | Partial | Model |
|---|---|---|
| `Seo` | `/Views/Zones/_Seo.cshtml` | `SeoZoneViewModel` |
| `Header` | `/Views/Zones/_Header.cshtml` | `WidgetZoneViewModel` |
| `AfterContent` | `/Views/Zones/_AfterContent.cshtml` | `WidgetZoneViewModel` |

SEO selection preserves current behavior:

- matched SEO title wins;
- otherwise `RenderApiResult.DefaultTitle` is used;
- if description is null or whitespace, no description element is emitted.

Widget selection preserves current behavior:

- URL matching remains unchanged;
- every matching widget is included once;
- widgets remain ordered by `SortOrder`, then `Id`;
- stored widget HTML remains trusted administrative content.

### 7.2 Razor partials

`_Seo.cshtml` is strongly typed and uses normal Razor encoding:

```razor
@model SeoZoneViewModel
<title>@Model.Title</title>
@if (!string.IsNullOrWhiteSpace(Model.Description))
{
    <meta name="description" content="@Model.Description" />
}
```

Widget partials are separate files so their outer markup may evolve independently:

```razor
@model WidgetZoneViewModel
@foreach (var widget in Model.Widgets)
{
    @Html.Raw(widget.Html)
}
```

Zone partial rules:

- A zone partial has no layout and is resolved with `isMainPage: false`.
- It receives all data through its model.
- It must not call `IContentService`, issue database requests, inspect route state, or invoke RenderAPI.
- It may use normal Razor encoding, Tag Helpers, localization, and small presentation-only helpers.
- Only trusted stored widget HTML is passed to `Html.Raw`.
- It must not build a large string or call `ToString()` on `IHtmlContent`.

### 7.3 View Components

The transport always renders a zone partial. A complex zone uses a small host partial that invokes a View Component:

```razor
@model RecommendationsZoneArguments
@await Component.InvokeAsync<RecommendationsViewComponent>(Model)
```

This decision avoids a second custom capture pipeline for `IViewComponentHelper`. MVC contextualizes and executes the component normally inside the host partial. The returned `IHtmlContent` is written to the zone `TextWriter`; it is never converted to a string. A component view normally uses MVC's internal segmented `ViewBuffer`, so the View Component path has additional framework buffering and allocations compared with a direct partial even though it does not require one aggregated string.

A View Component used by a zone:

- may contain presentation logic and use dependency injection;
- should return `View(...)` for substantial HTML;
- must not return `Content(largeString)` or concatenate its output;
- must not invoke RenderAPI;
- should receive already-selected data when it represents the same SEO/widget content pipeline;
- is justified for independently testable UI behavior, not for a simple loop over widgets.

`Seo` and `AfterContent` use direct partials. The prototype intentionally implements `_Header.cshtml` as a host partial for `HeaderViewComponent`; this keeps a real View Component path covered end to end. The component receives the already-selected `WidgetZoneViewModel`, observes `IRenderExecutionContext.CancellationToken`, and returns its default component view. A production zone that does not need component behavior may use the lower-overhead direct-partial form.

## 8. Razor rendering adapter

```csharp
public interface IRazorZoneRenderer
{
    Task RenderAsync(
        ActionContext actionContext,
        ZoneRenderPlan zone,
        TextWriter output,
        CancellationToken cancellationToken);
}
```

Implementation responsibilities:

1. Resolve the absolute partial path with `ICompositeViewEngine.GetView(..., isMainPage: false)`.
2. Fail with a diagnostic containing the zone name, partial path, and searched locations when the view is not found.
3. Create `ViewDataDictionary` with the zone model and the registered `IModelMetadataProvider`.
4. Create `TempDataDictionary` through the registered `ITempDataProvider`.
5. Create `ViewContext` whose `Writer` is the supplied zone writer.
6. Call `IView.RenderAsync(viewContext)`.
7. Check the linked render token before view resolution, before rendering, and after rendering. Razor's `IView.RenderAsync` has no explicit cancellation parameter. `ZoneRenderBuffer` checks the token periodically while accepting output, and any View Component that performs asynchronous I/O must receive the linked token through its arguments or the scoped `IRenderExecutionContext`; using only the caller's original `HttpContext.RequestAborted` is insufficient to observe the RenderAPI deadline.

The adapter must not use `StringWriter`, `StringBuilder`, `MemoryStream`, `ViewResultExecutor`, or response-body capture middleware.

## 9. Segmented zone buffer

### 9.1 Why a buffer exists

Razor writes synchronously to `TextWriter`, whereas writing the outgoing HTTP request requires asynchronous backpressure. Directly flushing network data from `TextWriter.Write` would either block request threads or require a more complex producer/consumer pipe.

V2 therefore buffers one zone at a time in non-LOH segments, then asynchronously emits those segments into the request stream. Peak retained zone memory remains proportional to the largest currently rendered zone and is protected by explicit per-zone and per-request limits. There is no contiguous aggregate string or large V2-owned array.

### 9.2 `ZoneRenderBuffer`

`ZoneRenderBuffer` is a `TextWriter` and an enumerable collection of character sources.

```csharp
internal sealed class ZoneRenderBuffer : TextWriter, IDisposable
{
    public ZoneRenderBuffer(
        CancellationToken cancellationToken,
        int maxZoneChars,
        int maxSourceDescriptors);

    public override Encoding Encoding => Encoding.UTF8;
    public long Length { get; }

    public IEnumerable<ZoneCharSource> GetSources();
    public override void Write(string? value);
    public override void Write(ReadOnlySpan<char> value);
    public override void Write(char value);
    public override void Write(char[] buffer, int index, int count);
    public override Task WriteAsync(string? value);
    public override ValueTask WriteAsync(
        ReadOnlyMemory<char> buffer,
        CancellationToken cancellationToken = default);
}
```

The writer ignores null and empty writes and has two storage modes:

- Immutable `string` input of at least 256 characters is retained by reference as `(string source, offset, length)` and is not copied. This is safe because strings are immutable and covers substantial compiled Razor literals and `HtmlString` widget values.
- Shorter strings are coalesced into the current pooled character segment instead of creating one descriptor per Razor write.
- `char`, `char[]`, `ReadOnlySpan<char>`, and `ReadOnlyMemory<char>` input is copied into fixed 2,048-character arrays rented from `ArrayPool<char>.Shared`, because the caller may reuse mutable memory after `Write` returns.

Source descriptors are stored in a linked chain of fixed-size pooled slabs, each containing 128 `ZoneCharSource` entries. The implementation never grows one contiguous descriptor array. Used entries are cleared before a slab is returned so cached widget strings are not accidentally retained. Before adding a descriptor, the writer enforces `MaxSourceDescriptors`; together with empty-write suppression and short-string coalescing, this prevents a pathological sequence of tiny Razor writes from exhausting memory through descriptor overhead.

All relevant synchronous and asynchronous `TextWriter` overloads delegate to these two storage modes. No inherited span overload may fall back to `ReadOnlySpan<char>.ToString()`.

### 9.3 Segment size

The fixed mutable segment size is 2,048 UTF-16 characters.

When a retained string source is larger, it is enumerated as 2,048-character spans during JSON writing. `Utf8JsonWriter` may expand a segment while escaping and transcoding. Keeping the input segment at 2,048 characters bounds worst-case working buffers below the LOH threshold even when characters require maximum JSON escaping and UTF-8 expansion, allowing for normal power-of-two pool buckets.

`ZoneRenderBuffer.Dispose`:

- returns all rented character arrays;
- clears used entries and returns every fixed descriptor slab;
- is idempotent;
- throws `ObjectDisposedException` from later writes;
- does not clear public trusted HTML character arrays before returning them. If zones later carry secrets, buffer clearing becomes mandatory and must be enabled before such content is introduced.

An individual widget string loaded by EF Core may itself be on the LOH. This design does not create another large zone string from it; the stored string is sliced without copying during JSON writing.

### 9.4 Size budgets

V2 applies two configurable safety budgets while Razor and JSON are being produced:

- `MaxZoneChars`, default `1,000,000`, limits the logical UTF-16 length of any one zone;
- `MaxSourceDescriptors`, default `8,192`, limits the number of retained string/chunk descriptors in one zone;
- `MaxRequestBytes`, default `8,388,608` (8 MiB), limits the outbound JSON bytes committed plus pending.

`ZoneRenderBuffer.Write` ignores empty input, then checks the linked cancellation token, `MaxZoneChars`, and `MaxSourceDescriptors` before retaining or copying input. The JSON loop checks `MaxRequestBytes` after every source slice and flush. Exceeding any limit throws `RenderPayloadTooLargeException`, aborts the incomplete upstream request if serialization has started, and maps to local `500` because the application generated an invalid render payload. The exception and log contain only page, zone, limit kind, observed size, and configured limit.

The V2 page-data model for all three current routes is `EmptyPageData`. Future page-data DTOs must keep unbounded text and collections out of `data`; large renderable content belongs in a zone. Introducing a nontrivial page-data DTO requires a separate allocation review because normal `JsonSerializer.Serialize(Utf8JsonWriter, ...)` writes a large individual string as one token and is not covered by the zone segmentation guarantee.

## 10. Streaming JSON request content

### 10.1 `RazorRenderHttpContent<TModel>`

```csharp
internal sealed class RazorRenderHttpContent<TModel> : HttpContent
{
    // Owns a page model, its JsonTypeInfo, ordered zone plans,
    // the Razor renderer, and the MVC ActionContext.
}
```

Properties:

- `Content-Type` is `application/json; charset=utf-8`.
- `TryComputeLength` returns `false`; HTTP/1.1 uses chunked transfer and HTTP/2 uses DATA frames.
- The content instance is single-use. A second serialization attempt throws `InvalidOperationException`.
- Automatic redirect and automatic retry are disabled for the RenderAPI client. Every explicit retry would require a fresh request and fresh content instance; V2 performs no retries.
- Both framework serialization overloads are implemented. The legacy abstract overload delegates to the common core with `CancellationToken.None`; the .NET 10 overload with `CancellationToken` is explicitly overridden and passes that token through every render, size check, and asynchronous flush:

```csharp
protected override Task SerializeToStreamAsync(
    Stream stream,
    TransportContext? context) =>
    SerializeCoreAsync(stream, context, CancellationToken.None);

protected override Task SerializeToStreamAsync(
    Stream stream,
    TransportContext? context,
    CancellationToken cancellationToken) =>
    SerializeCoreAsync(stream, context, cancellationToken);
```

### 10.2 Serialization algorithm

`SerializeCoreAsync` creates a `PipeWriter` over the supplied stream with a 4 KiB minimum segment and `leaveOpen: true`, then a validated `Utf8JsonWriter` over that pipe. Larger size hints remain bounded by the 2,048-character input slicing policy. `Utf8JsonWriter(Stream)` is intentionally not used: it owns a contiguous byte buffer, whereas `PipeWriter` can retain multiple bounded segments until an asynchronous flush. The current `data` value is empty, but this also avoids one contiguous aggregate buffer around the whole request envelope.

```text
write start object
write property name "data"
serialize typed page model using JsonTypeInfo<TModel>
check MaxRequestBytes; flush only if pending plus unflushed bytes reaches 32 KiB
write start object property "zones"

for each zone plan in deterministic order:
    check cancellation
    create ZoneRenderBuffer
    render zone partial into buffer
    write zone property name
    for each source and each 2,048-char slice:
        WriteStringValueSegment(slice, isFinalSegment: false)
        check MaxRequestBytes
        when Utf8JsonWriter.BytesPending plus PipeWriter.UnflushedBytes reaches 32 KiB:
            synchronously Flush Utf8JsonWriter into PipeWriter
            await PipeWriter.FlushAsync
    WriteStringValueSegment(empty span, isFinalSegment: true)
    check MaxRequestBytes and apply the same conditional flush
    dispose zone buffer

write end zones object
write end root object
flush Utf8JsonWriter
await PipeWriter.FlushAsync
dispose Utf8JsonWriter
complete PipeWriter without closing supplied stream
```

Calling `WriteStringValueSegment(ReadOnlySpan<char>.Empty, true)` terminates the current JSON string and also correctly represents an empty zone. All segments of a zone use the UTF-16 overload; UTF-16 and UTF-8 segment overloads are never mixed within one string.

After every source slice, the threshold uses `Utf8JsonWriter.BytesPending + PipeWriter.UnflushedBytes`, so pending bytes do not need to be committed merely to measure buffered output. When that sum reaches 32 KiB, `Utf8JsonWriter.Flush()` advances pending JSON bytes into the pipe and `PipeWriter.FlushAsync(linkedToken)` provides asynchronous network backpressure. Small zones remain batched across zone boundaries; the final JSON document is flushed unconditionally. This bounds both the JSON writer's contiguous size request and unflushed pipe retention. The code treats canceled or prematurely completed `FlushResult` as failure and checks cancellation before and after every await.

Lifecycle is explicit:

1. On success, finish the JSON document, call `Utf8JsonWriter.Flush()`, await the final `PipeWriter.FlushAsync`, dispose the JSON writer, and then await `PipeWriter.CompleteAsync()`.
2. On failure, preserve the original exception, dispose the current zone buffer, best-effort dispose the JSON writer, and await `PipeWriter.CompleteAsync(originalException)`. Disposal may commit pending bytes into the pipe, but the failure path never performs another network `FlushAsync`.
3. A cleanup exception is logged but never replaces an existing render, cancellation, size-limit, or network exception.
4. `leaveOpen: true` ensures that completing the pipe does not close the stream owned by `HttpClient`.

If a partial fails after earlier request bytes have been sent, the content wraps it in `ZoneRenderingException`; `HttpClient.SendAsync` fails and aborts the incomplete upstream request. The MVC response has not started, so the executor classifies the exception chain as local `500`, not `502`. V2 intentionally chooses bounded memory over pre-rendering every zone before the upstream request begins.

### 10.3 JSON escaping

`JsonWriterOptions` are fixed for V2:

```csharp
new JsonWriterOptions
{
    Indented = false,
    SkipValidation = false,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};
```

`UnsafeRelaxedJsonEscaping` is appropriate only because this is an internal `application/json; charset=utf-8` request that RenderAPI must parse as JSON. It avoids expanding HTML-sensitive `<`, `>`, and `&` characters and permits most ordinary non-ASCII text, which materially reduces the size and CPU cost of HTML-heavy zones. The encoder may still escape globally blocked code points; quotes, backslashes, and control characters remain JSON-escaped.

Security invariant: the raw outbound JSON bytes must never be embedded directly in an HTML document or script context. RenderAPI consumes the JSON model and separately renders zone values into its template.

Razor HTML encoding and JSON escaping are separate layers:

- Razor encodes untrusted SEO text for safe HTML.
- `Html.Raw` preserves explicitly trusted widget markup.
- `Utf8JsonWriter` then escapes the resulting HTML as a valid JSON string.
- RenderAPI JSON parsing reverses JSON escaping but does not reverse Razor HTML encoding.

## 11. HTTP client

`IRenderApiClient` owns URI construction and sending but does not own zone rendering:

```csharp
public interface IRenderApiClient
{
    Task<HttpResponseMessage> SendAsync(
        string pageName,
        HttpContent content,
        CancellationToken cancellationToken);
}
```

It is backed by a named or typed `HttpClient` from `IHttpClientFactory`.

Configuration:

```json
{
  "RenderApi": {
    "BaseAddress": "http://renderapi",
    "EndToEndTimeout": "00:00:05",
    "MaxZoneChars": 1000000,
    "MaxSourceDescriptors": 8192,
    "MaxRequestBytes": 8388608
  }
}
```

- `BaseAddress` is required, absolute, and validated at startup.
- `EndToEndTimeout` defaults to five seconds and is validated as positive. It covers zone-plan creation, Razor/View Component rendering, request send, response headers, and response-body copy.
- `MaxZoneChars`, `MaxSourceDescriptors`, and `MaxRequestBytes` use the V2 defaults described above and must be positive.
- The path is fixed to `/render`; user input cannot alter host, scheme, or path.
- `pageName` is added with `QueryHelpers.AddQueryString`, not string concatenation.
- The handler reuses connections through `IHttpClientFactory`.
- Automatic redirects are disabled.
- The request uses `HttpCompletionOption.ResponseHeadersRead`.
- `HttpClient.Timeout` is set to `Timeout.InfiniteTimeSpan`; the executor owns the only deadline so caller cancellation and timeout remain distinguishable.
- V2 does not retry POST requests.

## 12. Error and cancellation behavior

At executor entry, create a dedicated timeout CTS for `EndToEndTimeout` and link it with `HttpContext.RequestAborted`. The linked token is used for content selection, zone rendering checks, HTTP send, async pipe flush, response-header wait, and response-body copy. It is also exposed as the scoped `IRenderExecutionContext.CancellationToken` so a View Component doing asynchronous I/O can observe the same deadline.

Cancellation classification is ordered and deterministic:

1. If `HttpContext.RequestAborted.IsCancellationRequested`, treat the operation as caller cancellation and never generate a replacement `5xx` response.
2. Otherwise, if the dedicated timeout CTS is canceled, treat it as the render deadline.
3. Otherwise, an `OperationCanceledException` is an unexpected dependency failure and is logged/classified by its exception chain.
4. Before classifying an `HttpRequestException` as upstream failure, search its inner-exception chain for `ZoneRenderingException` and `RenderPayloadTooLargeException`.

If the deadline expires before public response headers are applied, return `504 Gateway Timeout`. After validated upstream headers are applied or response copying begins, no Problem Details response is possible; a deadline, caller cancellation, or copy failure aborts the public connection with `HttpContext.Abort()`.

| Failure | Public behavior | Logging |
|---|---|---|
| Local zone plan or Razor failure | `500` | Error with page and zone name; no HTML |
| Zone/request size limit | `500` | Error with page, zone, observed size, and limit |
| RenderAPI DNS/connect/protocol failure | `502 Bad Gateway` | Error with page and exception type |
| Deadline before public response starts | `504 Gateway Timeout` | Warning with page and elapsed time |
| Deadline after public response starts | Abort connection | Warning with page and elapsed time |
| Caller cancellation | Abort work/connection; do not replace with `5xx` | Debug/trace only |
| RenderAPI status other than `200` | `502 Bad Gateway` | Warning with upstream status; body not logged |
| Missing/non-HTML/non-UTF-8 content type | `502 Bad Gateway` | Warning with content type |
| Failure while copying successful response | Abort public connection | Error with bytes copied when available |

The implementation never logs page-data JSON, zone HTML, SEO text, or upstream response bodies. Error responses contain a generic message and correlation identifier in development-compatible problem-details form; production responses expose no internal endpoint information.

## 13. Observability

Create one activity around the upstream operation:

```text
AspNetJsonEngine.RenderApi.Render
```

Low-cardinality tags:

- `render.page`
- `render.zone_count`
- `http.response.status_code`
- `error.type` when applicable

Metrics:

- total RenderAPI calls by page and outcome;
- request duration and time to response headers;
- zone Razor render duration by zone name;
- zone character count by zone name as a histogram;
- total outbound JSON bytes when available from `Utf8JsonWriter.BytesCommitted`;
- timeout, cancellation, and upstream failure counts.

HTML, URL paths with unbounded cardinality, widget IDs, and exception messages are not metric labels.

## 14. Dependency injection and lifetimes

| Service | Lifetime | Reason |
|---|---|---|
| `IRenderApiResultExecutor` | Scoped | Uses request context and scoped content services |
| `IRenderExecutionContext` | Scoped | Exposes the linked end-to-end render token to zone code |
| `IPageZonePlanFactory` | Scoped | Uses `IContentService` and request data |
| `IRazorZoneRenderer` | Scoped | Creates request-specific `ViewContext` instances |
| `IRenderApiClient` | Typed/named client | Uses pooled `HttpMessageHandler` |
| JSON source-generation context | Singleton/static | Immutable metadata |

`RazorRenderHttpContent` and `ZoneRenderBuffer` are created per outgoing request and are never registered in DI.

## 15. Testing strategy

### 15.1 Unit tests

`ZoneRenderBuffer`:

- retains `string` inputs without copying;
- copies mutable span, memory, array, and character inputs;
- preserves mixed write order;
- implements `Write`, `WriteLine`, `WriteAsync(char)`, `WriteAsync(char[], ...)`, `WriteAsync(string)`, and `WriteAsync(ReadOnlyMemory<char>, ...)` paths without calling `ToString()`;
- produces empty, small, and multi-segment content;
- enforces cancellation and `MaxZoneChars` during a long sequence of small writes;
- ignores empty writes, coalesces short strings, and enforces `MaxSourceDescriptors`;
- uses fixed descriptor slabs under a highly fragmented output;
- returns pooled arrays and rejects writes after disposal.

Segmented JSON writing:

- empty zone becomes `""`;
- quotes, backslashes, control characters, Cyrillic, emoji, and combining characters round-trip;
- a UTF-16 surrogate pair split at a 2,048-character boundary round-trips;
- lone/invalid surrogate input follows the configured `Utf8JsonWriter` failure behavior without leaking pooled buffers;
- large retained strings are sliced without copying;
- multiple calls produce one JSON string, not an array or adjacent values;
- all zones are unique and ordered;
- deserializing the produced body yields the exact expected `Dictionary<string, string>`.

Razor partials:

- SEO title and description are HTML-encoded;
- missing description omits the meta element;
- fallback title is emitted when no SEO record matches;
- widget HTML is not HTML-encoded;
- widget order is preserved;
- empty widget list renders an empty zone.

View Components:

- a host partial invokes its component and captures the component HTML into the same zone;
- a component view result does not require converting `IHtmlContent` to string;
- component failure identifies the owning zone.

### 15.2 HTTP contract tests

Use a fake `HttpMessageHandler` or loopback test server to capture the request:

- method is `POST`;
- path is `/render`;
- `page` is present and correctly escaped;
- content type is JSON UTF-8;
- content length is not required;
- `data` uses its generated JSON contract;
- `zones` deserializes to the expected string dictionary;
- cancellation reaches the sender;
- the cancellation-aware `SerializeToStreamAsync` override is exercised directly through `HttpContent.CopyToAsync(..., token)`;
- the content is single-use;
- many small/empty writes and escaped characters stay within zone/descriptor/request limits;
- exceptions during Razor rendering, JSON writing, and pipe flush return every owned pool buffer;
- redirects and retries do not occur.

### 15.3 MVC integration tests

Run `AspNetJsonEngine` with a fake RenderAPI handler:

- `/`, `/about`, and `/contacts` map to `home`, `about`, and `contacts`;
- the correct SEO and widget zones are sent for each path;
- foreign widgets are absent;
- successful upstream HTML is returned unchanged;
- upstream connection, timeout, status, and content-type failures map correctly;
- timeout and caller cancellation are distinguished before headers and while copying the response body;
- a deadline or copy failure after public response start aborts rather than attempting Problem Details;
- a wrapped `ZoneRenderingException` is classified as local `500`, not upstream `502`;
- no local `_Layout.cshtml` markup appears in the public response.

### 15.4 Allocation benchmarks

Add benchmarks for direct partials and host partials containing View Components with approximately 10 KB, 100 KB, and 1 MB of HTML.

Compare:

1. `StringWriter` plus `Dictionary<string, string>` plus ordinary JSON serialization.
2. `ZoneRenderBuffer` plus `WriteStringValueSegment`.

Measure:

- allocated bytes per operation;
- Gen 0, Gen 1, and Gen 2 collections;
- LOH allocation count and size;
- peak working set under concurrent renders;
- throughput and p95 duration;
- bytes sent with default versus relaxed JSON escaping.

Acceptance criteria after pool warm-up:

- the V2 path creates no aggregated zone `string`;
- no individual mutable buffer owned by the V2 zone transport reaches the LOH threshold under the configured 2,048-character slicing policy;
- no request-sized serialized `string` or contiguous `byte[]` is created by V2 transport code;
- short-write coalescing, fixed descriptor slabs, and zone/descriptor/request limits prevent unbounded transport-owned growth;
- framework allocations, source widget strings, Razor helpers, `ViewBuffer`, pool misses, and concurrent pool pressure are reported separately rather than included in a zero-allocation claim;
- the produced JSON is semantically identical to a `Dictionary<string, string>` model;
- direct partial rendering remains the lower-overhead default compared with a View Component host partial.

## 16. Migration plan

1. Add the source-generated request data contracts, `RenderApiResult<TModel>`, executor, typed client, and validated RenderAPI options.
2. Add `ZoneRenderBuffer`, segmented JSON writer integration, and allocation-focused unit tests before connecting Razor.
3. Add `IRazorZoneRenderer`, zone view models, and the three zone partials.
4. Add `IPageZonePlanFactory` over the existing content-selection service.
5. Convert one controller action to `RenderApiResult<EmptyPageData>` and verify its captured RenderAPI request.
6. Convert the remaining public actions and update integration tests to assert the outgoing model and forwarded response.
7. Remove the public pages' dependency on `_Layout.cshtml`; retain local views only if another non-remote route uses them.
8. Run allocation benchmarks and tune only the segment and flush sizes; do not change the wire contract.

Every route conversion is atomic: an action returns either the previous local `ViewResult` or the new `RenderApiResult`, never both. No automatic local fallback is introduced.

## 17. Rejected alternatives

### Materialized `Dictionary<string, string>`

Rejected because every large zone requires an aggregated string, followed by additional serializer working memory. Passing `html.AsSpan()` to `WriteStringValue` does not remove the underlying string.

### Direct `StringWriter` or pooled `StringBuilder`

Rejected because `ToString()` still creates the final large string. Pooling may reduce builder allocations but can retain oversized arrays and does not solve the contract-sized string.

### Render directly from Razor into the network stream

Deferred because Razor's `TextWriter` output is predominantly synchronous while network backpressure is asynchronous. A bounded producer/consumer pipe could reduce retained memory further, but adds blocking or concurrency complexity that is not justified before the segmented design is benchmarked.

### Direct View Component capture

Rejected as the common mechanism because contextualizing `IViewComponentHelper` and capturing its result creates a second execution path. A host partial preserves normal MVC behavior and uses the same zone renderer.

### UTF-8 zone segments

Rejected for Razor-produced zones because Razor writes UTF-16 characters. Encoding to UTF-8 before `Utf8JsonWriter` would add another conversion and buffer. The UTF-8 overload remains appropriate only for a future non-Razor source that already owns UTF-8 data.

### Response-capture middleware or result filters

Rejected because they hide the remote-rendering boundary, commonly buffer complete local output, and make failure behavior less explicit than `RenderApiResult`.

## 18. Final invariants

- RenderAPI owns final page templates; `AspNetJsonEngine` owns page data and local zone HTML generation.
- Controllers explicitly opt in by returning `RenderApiResult<TModel>`.
- Every transported zone is represented by one JSON string on the wire.
- No transported zone is represented by one aggregated CLR string in `AspNetJsonEngine`.
- Zone HTML is rendered through a Razor partial; a View Component is reached through a host partial.
- SEO values use Razor HTML encoding; only trusted stored widget HTML bypasses it.
- The JSON writer performs JSON escaping and UTF-8 transcoding segment by segment.
- Only one zone buffer is alive at a time during request serialization.
- Fixed descriptor slabs and explicit zone/request budgets bound V2-owned buffering.
- One linked end-to-end token governs content selection, Razor output checks, HTTP send, pipe flushes, and response copying.
- No retry or local-render fallback occurs in V2.
- RenderAPI implementation details, including its stub, remain out of scope.

## 19. Independent review disposition

An independent architecture/performance review confirmed that the custom MVC result, direct Razor partial, host partial with a View Component, and `.NET 10` segmented JSON string API are technically compatible.

The review identified and this revision resolves the following high-impact risks:

- a growing pooled descriptor array was replaced with short-write coalescing, fixed descriptor slabs, and explicit zone/descriptor/request limits;
- the cancellation-aware `HttpContent.SerializeToStreamAsync` overload is mandatory;
- one linked end-to-end deadline now covers rendering, request send, response headers, and response copy;
- caller cancellation, deadline expiration, local Razor failure, payload-limit failure, and upstream network failure have deterministic classification;
- wrapped content-serialization failures are inspected for `ZoneRenderingException` before mapping to `502`;
- `Utf8JsonWriter`/`PipeWriter` success and failure cleanup order is explicit;
- allocation guarantees are limited to buffers owned by the V2 transport and no longer make claims about all MVC/Razor/framework allocations;
- response validation and post-start abort behavior are explicit;
- tests now cover fragmented writes, invalid Unicode, pool return on failures, size limits, and cancellation before and after response start.

The review considered replacing `PipeWriter` with `Utf8JsonWriter(Stream)`, but V2 retains `PipeWriter`. The stream-backed writer owns a contiguous byte buffer and can re-enter LOH when a large token or delayed flush expands it. Fixed input slices plus an asynchronously flushed segmented `PipeWriter` provide a more defensible upper bound for the zone transport.
