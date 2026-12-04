using System.Net;
using System.Text;
using System.Web;
using Acheve.Application.ExternalImageProcessor.Handlers;
using Acheve.Common.Messages;
using Acheve.Common.Shared;
using Rebus.TestHelpers;
using Rebus.TestHelpers.Events;

namespace Acheve.Application.ExternalImageProcessor.Tests
{
    public class AnalyseImageHandlerTests
    {
        private static readonly Guid CaseNumber = Guid.Parse("11111111-1111-1111-1111-111111111111");

        private readonly FakeBus _bus = new();
        private readonly CallbackSigner _signer = new("test-callback-signing-key");
        private readonly List<(HttpRequestMessage Request, string Body)> _requests = [];

        private async Task<string> StoredImage()
        {
            var attachment = await _bus.Advanced.DataBus.CreateAttachment(
                new MemoryStream(Encoding.UTF8.GetBytes("the image bytes")));

            return attachment.Id;
        }

        private Task Analyse(string imageTicket, Func<HttpResponseMessage> respond) =>
            new AnalyseImageHandler(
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
                NullLogger<AnalyseImageHandler>.Instance)
                .Handle(new AnalyseImage
                {
                    CaseNumber = CaseNumber,
                    CustomerId = "acme",
                    ImageId = 2,
                    ImageTicket = imageTicket,
                    ImageExtension = "png"
                });

        private UnableToAnalyseImage Failure()
        {
            _bus.Events.OfType<MessageSent<ImageAnalysisAccepted>>().ShouldBeEmpty();

            var failure = _bus.Events.OfType<MessageSent<UnableToAnalyseImage>>().ShouldHaveSingleItem().CommandMessage;
            failure.CaseNumber.ShouldBe(CaseNumber);
            failure.ImageId.ShouldBe(2);

            return failure;
        }

        [Fact]
        public async Task Sends_the_image_with_a_signed_callback_url_and_reports_it_was_accepted()
        {
            await Analyse(await StoredImage(), () => new HttpResponseMessage(HttpStatusCode.Accepted));

            var (request, body) = _requests.ShouldHaveSingleItem();
            request.RequestUri!.AbsolutePath.ShouldBe("/ImageProcess");
            request.Headers.GetValues(Idempotency.HeaderName).ShouldHaveSingleItem().ShouldBe($"{CaseNumber:D}:2");
            body.ShouldContain("the image bytes");
            body.ShouldContain($"{CaseNumber:D}_2.png");

            var callback = new Uri(body.Split("\r\n").Single(x => x.StartsWith("https://api.example/", StringComparison.Ordinal)));
            callback.AbsolutePath.ShouldBe($"/callbacks/image-analysis/{CaseNumber:D}/images/2");
            var query = HttpUtility.ParseQueryString(callback.Query);
            _signer.IsValidImageAnalysis(
                    CaseNumber,
                    2,
                    query[CallbackSigner.TraceParentParameter],
                    long.Parse(query[CallbackSigner.ExpiresParameter]!, System.Globalization.CultureInfo.InvariantCulture),
                    query[CallbackSigner.SignatureParameter])
                .ShouldBeTrue();

            var accepted = _bus.Events.OfType<MessageSent<ImageAnalysisAccepted>>().ShouldHaveSingleItem().CommandMessage;
            accepted.CaseNumber.ShouldBe(CaseNumber);
            accepted.ImageId.ShouldBe(2);
        }

        [Fact]
        public async Task Reports_an_error_status()
        {
            await Analyse(await StoredImage(), () => new HttpResponseMessage(HttpStatusCode.BadRequest));

            Failure().Error.ShouldContain(nameof(HttpStatusCode.BadRequest));
        }

        [Fact]
        public async Task Reports_a_request_that_could_not_be_sent()
        {
            await Analyse(await StoredImage(), () => throw new HttpRequestException("Connection refused."));

            Failure().Error.ShouldBe("Connection refused.");
        }

        // Failing the message instead would leave the case waiting.
        [Fact]
        public async Task Reports_a_missing_image_without_calling_the_external_system()
        {
            await Analyse("no-such-ticket", () => new HttpResponseMessage(HttpStatusCode.Accepted));

            _requests.ShouldBeEmpty();
            Failure().Error.ShouldContain("no-such-ticket");
        }
    }
}
