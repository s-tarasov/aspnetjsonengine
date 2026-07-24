using System.Buffers;
using System.Text;

namespace AspNetJsonEngine.Rendering;

internal readonly struct ZoneCharSource
{
    private readonly string? _string;
    private readonly char[]? _characters;

    private ZoneCharSource(string value, int offset, int length)
    {
        _string = value;
        _characters = null;
        Offset = offset;
        Length = length;
    }

    private ZoneCharSource(char[] value, int offset, int length)
    {
        _string = null;
        _characters = value;
        Offset = offset;
        Length = length;
    }

    public int Offset { get; }
    public int Length { get; }
    internal char[]? RentedCharacters => _characters;

    public ReadOnlySpan<char> AsSpan() => _string is not null
        ? _string.AsSpan(Offset, Length)
        : _characters.AsSpan(Offset, Length);

    public ZoneCharSource WithLength(int length) => _string is not null
        ? new ZoneCharSource(_string, Offset, length)
        : new ZoneCharSource(_characters!, Offset, length);

    public static ZoneCharSource FromString(string value, int offset, int length) =>
        new(value, offset, length);

    public static ZoneCharSource FromCharacters(char[] value, int offset, int length) =>
        new(value, offset, length);
}

internal sealed class ZoneRenderBuffer : TextWriter
{
    internal const int MutableSegmentSize = 2_048;
    internal const int RetainedStringThreshold = 256;
    private const int DescriptorSlabSize = 128;

    private readonly CancellationToken _cancellationToken;
    private readonly int _maxZoneChars;
    private readonly int _maxSourceDescriptors;
    private readonly string _pageName;
    private readonly string? _zoneName;
    private DescriptorSlab? _firstSlab;
    private DescriptorSlab? _lastSlab;
    private char[]? _currentCharacters;
    private DescriptorSlab? _currentSlab;
    private int _currentDescriptorIndex = -1;
    private int _currentCharacterCount;
    private int _descriptorCount;
    private bool _disposed;

    public ZoneRenderBuffer(
        CancellationToken cancellationToken,
        int maxZoneChars,
        int maxSourceDescriptors)
        : this(cancellationToken, maxZoneChars, maxSourceDescriptors, "", null)
    {
    }

    internal ZoneRenderBuffer(
        CancellationToken cancellationToken,
        int maxZoneChars,
        int maxSourceDescriptors,
        string pageName,
        string? zoneName)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxZoneChars);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSourceDescriptors);
        _cancellationToken = cancellationToken;
        _maxZoneChars = maxZoneChars;
        _maxSourceDescriptors = maxSourceDescriptors;
        _pageName = pageName;
        _zoneName = zoneName;
    }

    public override Encoding Encoding => Encoding.UTF8;
    public long Length { get; private set; }
    internal int SourceDescriptorCount => _descriptorCount;

    public IEnumerable<ZoneCharSource> GetSources()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        for (var slab = _firstSlab; slab is not null; slab = slab.Next)
        {
            for (var index = 0; index < slab.Count; index++)
                yield return slab.Entries[index];
        }
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            EnsureWritable();
            return;
        }

        Reserve(value.Length);
        if (value.Length >= RetainedStringThreshold)
        {
            EndMutableSegment();
            AddDescriptor(ZoneCharSource.FromString(value, 0, value.Length));
            return;
        }

        Copy(value.AsSpan());
    }

    public override void Write(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            EnsureWritable();
            return;
        }

        Reserve(value.Length);
        Copy(value);
    }

    public override void Write(char value)
    {
        Reserve(1);
        EnsureMutableSegment();
        _currentCharacters![_currentCharacterCount++] = value;
        UpdateMutableDescriptor();
        if (_currentCharacterCount == MutableSegmentSize)
            EndMutableSegment();
    }

    public override void Write(char[]? buffer, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        Write(buffer.AsSpan(index, count));
    }

    public override Task WriteAsync(char value)
    {
        Write(value);
        return Task.CompletedTask;
    }

    public override Task WriteAsync(string? value)
    {
        Write(value);
        return Task.CompletedTask;
    }

    public override Task WriteAsync(char[]? buffer, int index, int count)
    {
        Write(buffer, index, count);
        return Task.CompletedTask;
    }

    public override Task WriteAsync(
        ReadOnlyMemory<char> buffer,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return Task.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        _disposed = true;
        _currentCharacters = null;
        _currentSlab = null;
        _currentDescriptorIndex = -1;

        var slab = _firstSlab;
        while (slab is not null)
        {
            for (var index = 0; index < slab.Count; index++)
            {
                var characters = slab.Entries[index].RentedCharacters;
                if (characters is not null)
                    ArrayPool<char>.Shared.Return(characters);
                slab.Entries[index] = default;
            }

            var next = slab.Next;
            slab.Next = null;
            ArrayPool<ZoneCharSource>.Shared.Return(slab.Entries);
            slab = next;
        }

        _firstSlab = null;
        _lastSlab = null;
        base.Dispose(disposing);
    }

    private void Reserve(int count)
    {
        EnsureWritable();
        _cancellationToken.ThrowIfCancellationRequested();
        var observed = Length + count;
        if (observed > _maxZoneChars)
        {
            throw new RenderPayloadTooLargeException(
                _pageName, _zoneName, nameof(RenderApiOptions.MaxZoneChars), observed, _maxZoneChars);
        }

        Length = observed;
    }

    private void EnsureWritable() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void Copy(ReadOnlySpan<char> remaining)
    {
        while (!remaining.IsEmpty)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            EnsureMutableSegment();
            var count = Math.Min(MutableSegmentSize - _currentCharacterCount, remaining.Length);
            remaining[..count].CopyTo(_currentCharacters.AsSpan(_currentCharacterCount));
            _currentCharacterCount += count;
            remaining = remaining[count..];
            UpdateMutableDescriptor();
            if (_currentCharacterCount == MutableSegmentSize)
                EndMutableSegment();
        }
    }

    private void EnsureMutableSegment()
    {
        if (_currentCharacters is not null)
            return;

        var characters = ArrayPool<char>.Shared.Rent(MutableSegmentSize);
        try
        {
            var location = AddDescriptor(ZoneCharSource.FromCharacters(characters, 0, 0));
            _currentCharacters = characters;
            _currentSlab = location.Slab;
            _currentDescriptorIndex = location.Index;
            _currentCharacterCount = 0;
        }
        catch
        {
            ArrayPool<char>.Shared.Return(characters);
            throw;
        }
    }

    private void UpdateMutableDescriptor() =>
        _currentSlab!.Entries[_currentDescriptorIndex] =
            _currentSlab.Entries[_currentDescriptorIndex].WithLength(_currentCharacterCount);

    private void EndMutableSegment()
    {
        _currentCharacters = null;
        _currentSlab = null;
        _currentDescriptorIndex = -1;
        _currentCharacterCount = 0;
    }

    private (DescriptorSlab Slab, int Index) AddDescriptor(ZoneCharSource source)
    {
        if (_descriptorCount >= _maxSourceDescriptors)
        {
            throw new RenderPayloadTooLargeException(
                _pageName,
                _zoneName,
                nameof(RenderApiOptions.MaxSourceDescriptors),
                (long)_descriptorCount + 1,
                _maxSourceDescriptors);
        }

        if (_lastSlab is null || _lastSlab.Count == DescriptorSlabSize)
        {
            var slab = new DescriptorSlab();
            if (_lastSlab is null)
                _firstSlab = slab;
            else
                _lastSlab.Next = slab;
            _lastSlab = slab;
        }

        var index = _lastSlab.Count++;
        _lastSlab.Entries[index] = source;
        _descriptorCount++;
        return (_lastSlab, index);
    }

    private sealed class DescriptorSlab
    {
        public DescriptorSlab() =>
            Entries = ArrayPool<ZoneCharSource>.Shared.Rent(DescriptorSlabSize);

        public ZoneCharSource[] Entries { get; }
        public int Count { get; set; }
        public DescriptorSlab? Next { get; set; }
    }
}
