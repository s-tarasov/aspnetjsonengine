using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace AspNetJsonEngine.Rendering;

public sealed class RenderApiOptions
{
    public const string SectionName = "RenderApi";

    [Required]
    public string BaseAddress { get; set; } = "";

    public TimeSpan EndToEndTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public int MaxZoneChars { get; set; } = 1_000_000;
    public int MaxSourceDescriptors { get; set; } = 8_192;
    public long MaxRequestBytes { get; set; } = 8_388_608;
}

internal sealed class RenderApiOptionsValidator : IValidateOptions<RenderApiOptions>
{
    public ValidateOptionsResult Validate(string? name, RenderApiOptions options)
    {
        var failures = new List<string>();

        if (!Uri.TryCreate(options.BaseAddress, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("RenderApi:BaseAddress must be an absolute HTTP or HTTPS URI.");
        }

        if (options.EndToEndTimeout <= TimeSpan.Zero)
            failures.Add("RenderApi:EndToEndTimeout must be positive.");
        if (options.MaxZoneChars <= 0)
            failures.Add("RenderApi:MaxZoneChars must be positive.");
        if (options.MaxSourceDescriptors <= 0)
            failures.Add("RenderApi:MaxSourceDescriptors must be positive.");
        if (options.MaxRequestBytes <= 0)
            failures.Add("RenderApi:MaxRequestBytes must be positive.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
