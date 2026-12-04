namespace Acheve.Application.ExternalImageProcessor.Tests
{
    // Every client sends its requests to the given function instead of the network.
    internal sealed class StubHttpClientFactory(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : IHttpClientFactory
    {
        private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
            : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
        }

        // The base address stands for the one the service sets for its external system.
        public HttpClient CreateClient(string name) =>
            new(new Handler(send)) { BaseAddress = new Uri("https://external.example/") };
    }
}
