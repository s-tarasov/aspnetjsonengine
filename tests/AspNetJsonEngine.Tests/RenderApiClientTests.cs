using System.Net;
using System.Text;
using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.WebUtilities;

namespace AspNetJsonEngine.Tests;

public sealed class RenderApiClientTests
{
    [Fact]
    public async Task Sends_post_to_fixed_path_with_encoded_page_query()
    {
        var handler = new CaptureHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://renderer.example/base/"),
            Timeout = Timeout.InfiniteTimeSpan
        };
        var client = new RenderApiClient(httpClient);
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await client.SendAsync("о нас / test", content, CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/render", handler.RequestUri!.AbsolutePath);
        Assert.Equal("о нас / test", QueryHelpers.ParseQuery(handler.RequestUri.Query)["page"]);
        Assert.Equal("application/json", handler.ContentType);
        Assert.Equal(1, handler.CallCount);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public HttpMethod? Method { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? ContentType { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            Method = request.Method;
            RequestUri = request.RequestUri;
            ContentType = request.Content?.Headers.ContentType?.MediaType;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
            });
        }
    }
}
