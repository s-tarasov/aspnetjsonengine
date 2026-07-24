using AspNetJsonEngine.Rendering;

namespace AspNetJsonEngine.Tests;

public sealed class RenderApiOptionsTests
{
    [Fact]
    public void Accepts_valid_defaults_with_absolute_base_address()
    {
        var result = new RenderApiOptionsValidator().Validate(null, new RenderApiOptions
        {
            BaseAddress = "https://renderer.example"
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Rejects_invalid_address_and_nonpositive_limits()
    {
        var result = new RenderApiOptionsValidator().Validate(null, new RenderApiOptions
        {
            BaseAddress = "relative",
            EndToEndTimeout = TimeSpan.Zero,
            MaxZoneChars = 0,
            MaxSourceDescriptors = 0,
            MaxRequestBytes = 0
        });

        Assert.True(result.Failed);
        Assert.Equal(5, result.Failures.Count());
    }
}
