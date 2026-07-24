using AspNetJsonEngine.Rendering;

namespace AspNetJsonEngine.Tests;

public sealed class ZoneRenderBufferTests
{
    [Fact]
    public void Preserves_mixed_writes_and_retains_large_strings()
    {
        var retained = new string('x', ZoneRenderBuffer.RetainedStringThreshold);
        using var buffer = new ZoneRenderBuffer(CancellationToken.None, 10_000, 100);

        buffer.Write("ab");
        buffer.Write('c');
        buffer.Write(retained);
        buffer.Write(new[] { 'd', 'e' }, 0, 2);

        var sources = buffer.GetSources().ToArray();
        Assert.Equal("abc" + retained + "de", string.Concat(sources.Select(x => new string(x.AsSpan()))));
        Assert.Null(sources[1].RentedCharacters);
        Assert.Equal(3, sources.Length);
        Assert.Equal(3 + retained.Length + 2, buffer.Length);
    }

    [Fact]
    public async Task Copies_mutable_memory_and_coalesces_short_writes()
    {
        using var buffer = new ZoneRenderBuffer(CancellationToken.None, 10_000, 100);
        var characters = "mutable".ToCharArray();
        await buffer.WriteAsync(characters.AsMemory(), CancellationToken.None);
        Array.Fill(characters, 'z');
        for (var index = 0; index < 20; index++)
            await buffer.WriteAsync("!");

        Assert.Equal("mutable" + new string('!', 20),
            string.Concat(buffer.GetSources().Select(x => new string(x.AsSpan()))));
        Assert.Equal(1, buffer.SourceDescriptorCount);
    }

    [Fact]
    public void Enforces_character_and_descriptor_limits()
    {
        using var characterLimited = new ZoneRenderBuffer(CancellationToken.None, 3, 10);
        characterLimited.Write("abc");
        var characterException = Assert.Throws<RenderPayloadTooLargeException>(() =>
            characterLimited.Write('d'));
        Assert.Equal(nameof(RenderApiOptions.MaxZoneChars), characterException.LimitKind);

        using var descriptorLimited = new ZoneRenderBuffer(CancellationToken.None, 10_000, 1);
        descriptorLimited.Write(new string('a', 256));
        var descriptorException = Assert.Throws<RenderPayloadTooLargeException>(() =>
            descriptorLimited.Write(new string('b', 256)));
        Assert.Equal(nameof(RenderApiOptions.MaxSourceDescriptors), descriptorException.LimitKind);
    }

    [Fact]
    public void Observes_cancellation_and_rejects_writes_after_disposal()
    {
        using var source = new CancellationTokenSource();
        var buffer = new ZoneRenderBuffer(source.Token, 100, 10);
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => buffer.Write("value"));
        buffer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => buffer.Write('x'));
    }
}
