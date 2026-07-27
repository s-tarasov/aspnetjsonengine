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
    public void Rejects_invalid_address_and_nonpositive_timeout()
    {
        var result = new RenderApiOptionsValidator().Validate(null, new RenderApiOptions
        {
            BaseAddress = "relative",
            EndToEndTimeout = TimeSpan.Zero
        });

        Assert.True(result.Failed);
        Assert.Equal(2, result.Failures.Count());
    }
}
