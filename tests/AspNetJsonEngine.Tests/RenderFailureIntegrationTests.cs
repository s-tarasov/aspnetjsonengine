using System.Net;
using System.Text;
using AspNetJsonEngine.Rendering;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AspNetJsonEngine.Tests;

public sealed class RenderFailureIntegrationTests(RenderApiWebApplicationFactory factory)
    : IClassFixture<RenderApiWebApplicationFactory>
{
    [Fact]
    public async Task Upstream_non_success_maps_to_bad_gateway()
    {
        using var client = CreateClient(services =>
        {
            services.RemoveAll<IRenderApiClient>();
            services.AddSingleton<IRenderApiClient>(
                new FixedResponseClient(HttpStatusCode.ServiceUnavailable, "text/html; charset=utf-8"));
        });

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Theory]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("text/html")]
    [InlineData("text/html; charset=iso-8859-1")]
    public async Task Invalid_upstream_content_type_maps_to_bad_gateway(string contentType)
    {
        using var client = CreateClient(services =>
        {
            services.RemoveAll<IRenderApiClient>();
            services.AddSingleton<IRenderApiClient>(
                new FixedResponseClient(HttpStatusCode.OK, contentType));
        });

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Deadline_before_response_maps_to_gateway_timeout()
    {
        using var client = CreateClient(services =>
        {
            services.RemoveAll<IRenderApiClient>();
            services.AddSingleton<IRenderApiClient, DelayedRenderApiClient>();
            services.PostConfigure<RenderApiOptions>(options =>
                options.EndToEndTimeout = TimeSpan.FromMilliseconds(20));
        });

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task Local_Razor_failure_maps_to_internal_server_error()
    {
        using var client = CreateClient(services =>
        {
            services.RemoveAll<IRazorZoneRenderer>();
            services.AddSingleton<IRazorZoneRenderer, ThrowingZoneRenderer>();
            services.RemoveAll<IRenderApiClient>();
            services.AddSingleton<IRenderApiClient, WrappingSerializationClient>();
        });

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    private HttpClient CreateClient(Action<IServiceCollection> configureServices) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(configureServices))
            .CreateClient();

    private sealed class FixedResponseClient(HttpStatusCode statusCode, string contentType)
        : IRenderApiClient
    {
        public Task<HttpResponseMessage> SendAsync(
            string pageName,
            HttpContent content,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("upstream", Encoding.UTF8)
            };
            response.Content.Headers.ContentType =
                System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
            return Task.FromResult(response);
        }
    }

    private sealed class DelayedRenderApiClient : IRenderApiClient
    {
        public async Task<HttpResponseMessage> SendAsync(
            string pageName,
            HttpContent content,
            CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            throw new InvalidOperationException("The canceled delay unexpectedly completed.");
        }
    }

    private sealed class ThrowingZoneRenderer : IRazorZoneRenderer
    {
        public Task RenderAsync(
            ActionContext actionContext,
            ZoneRenderPlan zone,
            TextWriter output,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Test Razor failure.");
    }

    private sealed class WrappingSerializationClient : IRenderApiClient
    {
        public async Task<HttpResponseMessage> SendAsync(
            string pageName,
            HttpContent content,
            CancellationToken cancellationToken)
        {
            try
            {
                await content.CopyToAsync(new MemoryStream(), cancellationToken);
            }
            catch (Exception exception)
            {
                throw new HttpRequestException("Wrapped content serialization failure.", exception);
            }

            throw new InvalidOperationException("The failing renderer unexpectedly succeeded.");
        }
    }
}
