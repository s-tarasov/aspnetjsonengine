namespace AspNetJsonEngine.Rendering;

public sealed class ZoneRenderingException : Exception
{
    public ZoneRenderingException(string pageName, string zoneName, Exception innerException)
        : base($"Rendering zone '{zoneName}' for page '{pageName}' failed.", innerException)
    {
        PageName = pageName;
        ZoneName = zoneName;
    }

    public string PageName { get; }
    public string ZoneName { get; }
}

public sealed class RenderPayloadTooLargeException : Exception
{
    public RenderPayloadTooLargeException(
        string pageName,
        string? zoneName,
        string limitKind,
        long observedSize,
        long configuredLimit)
        : base($"Render payload exceeded {limitKind}.")
    {
        PageName = pageName;
        ZoneName = zoneName;
        LimitKind = limitKind;
        ObservedSize = observedSize;
        ConfiguredLimit = configuredLimit;
    }

    public string PageName { get; }
    public string? ZoneName { get; }
    public string LimitKind { get; }
    public long ObservedSize { get; }
    public long ConfiguredLimit { get; }
}

internal sealed class RenderApiContractException(string message) : Exception(message);
