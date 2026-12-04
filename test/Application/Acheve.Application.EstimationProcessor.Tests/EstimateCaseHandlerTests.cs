using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using Acheve.Application.EstimationProcessor.Handlers;
using Acheve.Common.Messages;
using Acheve.Common.Shared;
using Rebus.TestHelpers;
using Rebus.TestHelpers.Events;

namespace Acheve.Application.EstimationProcessor.Tests
{
    public class EstimateCaseHandlerTests
    {
        private static readonly Guid CaseNumber = Guid.Parse("11111111-1111-1111-1111-111111111111");

        private readonly FakeBus _bus = new();
        private readonly CallbackSigner _signer = new("test-callback-signing-key");
        private readonly List<(HttpRequestMessage Request, string Body)> _requests = [];

        private async Task<ImageMetadata> StoredAnalysis(int imageId, string analysis)
        {
            var attachment = await _bus.Advanced.DataBus.CreateAttachment(new MemoryStream(Encoding.UTF8.GetBytes(analysis)));

            return new ImageMetadata { ImageId = imageId, MetadataTicket = attachment.Id };
        }

        private Task Estimate(Func<HttpResponseMessage> respond, params ImageMetadata[] metadata) =>
            new EstimateCaseHandler(
                _bus,
                new StubHttpClientFactory(async (request, token) =>
                {
                    _requests.Add((request, await request.Content!.ReadAsStringAsync(token)));
                    return respond();
                }),
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["services:api:https:0"] = "https://api.example" })
                    .Build(),
                _signer,
                NullLogger<EstimateCaseHandler>.Instance)
                .Handle(new EstimateCase { CaseNumber = CaseNumber, CustomerId = "acme", Metadata = metadata });

        private UnableToEstimate Failure()
        {
            _bus.Events.OfType<MessageSent<EstimationRequestAccepted>>().ShouldBeEmpty();

            var failure = _bus.Events.OfType<MessageSent<UnableToEstimate>>().ShouldHaveSingleItem().CommandMessage;
            failure.CaseNumber.ShouldBe(CaseNumber);

            return failure;
        }

        [Fact]
        public async Task Sends_the_analyses_with_a_signed_callback_url_and_reports_it_was_accepted()
        {
            await Estimate(
                () => new HttpResponseMessage(HttpStatusCode.Accepted),
                await StoredAnalysis(1, "a scratched door"),
                await StoredAnalysis(2, "a broken light"));

            var (request, body) = _requests.ShouldHaveSingleItem();
            request.RequestUri!.AbsolutePath.ShouldBe("/Estimation");
            request.Headers.GetValues(Idempotency.HeaderName).ShouldHaveSingleItem().ShouldBe(CaseNumber.ToString("D"));

            using var json = JsonDocument.Parse(body);
            json.RootElement.GetProperty("CaseNumber").GetGuid().ShouldBe(CaseNumber);
            json.RootElement.GetProperty("Metadata").EnumerateArray()
                .Select(x => (x.GetProperty("ImageId").GetInt32(), x.GetProperty("Metadata").GetString()))
                .ShouldBe([(1, "a scratched door"), (2, "a broken light")]);

            var callback = new Uri(json.RootElement.GetProperty("CallbackUrl").GetString()!);
            callback.AbsolutePath.ShouldBe($"/callbacks/estimation/{CaseNumber:D}");
            var query = HttpUtility.ParseQueryString(callback.Query);
            _signer.IsValidEstimation(
                    CaseNumber,
                    query[CallbackSigner.TraceParentParameter],
                    long.Parse(query[CallbackSigner.ExpiresParameter]!, System.Globalization.CultureInfo.InvariantCulture),
                    query[CallbackSigner.SignatureParameter])
                .ShouldBeTrue();

            _bus.Events.OfType<MessageSent<EstimationRequestAccepted>>().ShouldHaveSingleItem()
                .CommandMessage.CaseNumber.ShouldBe(CaseNumber);
        }

        [Fact]
        public async Task Reports_an_error_status()
        {
            await Estimate(() => new HttpResponseMessage(HttpStatusCode.BadRequest), await StoredAnalysis(1, "a dent"));

            Failure().Error.ShouldContain(nameof(HttpStatusCode.BadRequest));
        }

        [Fact]
        public async Task Reports_a_request_that_could_not_be_sent()
        {
            await Estimate(() => throw new HttpRequestException("Connection refused."), await StoredAnalysis(1, "a dent"));

            Failure().Error.ShouldBe("Connection refused.");
        }

        // Failing the message instead would leave the case waiting.
        [Fact]
        public async Task Reports_a_missing_analysis_without_calling_the_external_system()
        {
            await Estimate(
                () => new HttpResponseMessage(HttpStatusCode.Accepted),
                new ImageMetadata { ImageId = 1, MetadataTicket = "no-such-ticket" });

            _requests.ShouldBeEmpty();
            Failure().Error.ShouldContain("no-such-ticket");
        }
    }
}
