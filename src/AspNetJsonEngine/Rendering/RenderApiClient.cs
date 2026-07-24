using Microsoft.AspNetCore.WebUtilities;

namespace AspNetJsonEngine.Rendering;

public interface IRenderApiClient
{
    Task<HttpResponseMessage> SendAsync(
        string pageName,
        HttpContent content,
        CancellationToken cancellationToken);
}

internal sealed class RenderApiClient(HttpClient httpClient) : IRenderApiClient
{
    public async Task<HttpResponseMessage> SendAsync(
        string pageName,
        HttpContent content,
        CancellationToken cancellationToken)
    {
        var path = QueryHelpers.AddQueryString("/render", "page", pageName);
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = content
        };

        return await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }
}
