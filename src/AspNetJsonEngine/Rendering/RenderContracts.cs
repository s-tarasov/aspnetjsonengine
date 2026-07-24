using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace AspNetJsonEngine.Rendering;

public readonly record struct EmptyPageData;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EmptyPageData))]
internal partial class RenderJsonContext : JsonSerializerContext;

public sealed class RenderApiResult<TModel> : IActionResult
{
    public required string PageName { get; init; }
    public required TModel Data { get; init; }
    public required JsonTypeInfo<TModel> JsonTypeInfo { get; init; }
    public required string DefaultTitle { get; init; }

    public Task ExecuteResultAsync(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var executor = context.HttpContext.RequestServices
            .GetRequiredService<IRenderApiResultExecutor>();
        return executor.ExecuteAsync(context, this, context.HttpContext.RequestAborted);
    }
}

public interface IRenderApiResultExecutor
{
    Task ExecuteAsync<TModel>(
        ActionContext actionContext,
        RenderApiResult<TModel> result,
        CancellationToken cancellationToken);
}

public interface IRenderExecutionContext
{
    CancellationToken CancellationToken { get; }
}

internal sealed class RenderExecutionContext : IRenderExecutionContext
{
    public CancellationToken CancellationToken { get; private set; }

    public void SetCancellationToken(CancellationToken cancellationToken) =>
        CancellationToken = cancellationToken;
}
