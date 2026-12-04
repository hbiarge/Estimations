using System.Net;
using System.Text;
using Acheve.Application.Api.Features.EstimationCallback;
using Acheve.Application.Api.Features.ImageAnalysisCallback;
using Acheve.Application.Api.Infrastructure;
using Acheve.Common.Shared;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Rebus.Bus;
using Rebus.TestHelpers;
using Rebus.TestHelpers.Events;

namespace Acheve.Application.Api.Tests
{
    // The callback endpoints with the Api's own validation, on a real Kestrel server on a free port.
    public class CallbackValidationTests
    {
        private static readonly CallbackSigner Signer = new("test-callback-signing-key");

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        public static TheoryData<string, string> EmptyBodies => new()
        {
            { "image-analysis", """{ "metadata": "" }""" },
            { "estimation", """{ "estimation": "" }""" }
        };

        [Theory]
        [MemberData(nameof(EmptyBodies))]
        public async Task Answers_400_to_an_empty_result_and_sends_nothing(string callback, string body)
        {
            var bus = new FakeBus();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddApiValidation();
            builder.Services.AddSingleton(Signer);
            builder.Services.AddSingleton(new CallbackTracing("tests"));
            builder.Services.AddSingleton<IBus>(bus);
            builder.AddApiLimits();

            await using var app = builder.Build();
            app.UseApiLimits();
            app.MapImageAnalysisCallback();
            app.MapEstimationCallback();
            await app.StartAsync(Token);

            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var url = callback == "estimation"
                ? Signer.EstimationUrl(address, Guid.NewGuid(), null)
                : Signer.ImageAnalysisUrl(address, Guid.NewGuid(), 1, null);

            using var client = new HttpClient();
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(new Uri(url), content, Token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            bus.Events.OfType<MessageSent>().ShouldBeEmpty();
        }
    }
}
