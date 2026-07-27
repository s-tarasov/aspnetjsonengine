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

internal sealed class RenderApiContractException(string message) : Exception(message);
