using System.Net;
using Acheve.Application.ImageDownloads.Handlers;
using Acheve.Common.Messages;
using Rebus.TestHelpers;
using Rebus.TestHelpers.Events;

namespace Acheve.Application.ImageDownloads.Tests
{
    public class DownloadImageHandlerTests
    {
        private static readonly Guid CaseNumber = Guid.Parse("11111111-1111-1111-1111-111111111111");

        private readonly FakeBus _bus = new();
        private readonly List<Uri> _requested = [];

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        // A body that doesn't say its length, like a chunked response.
        private sealed class UnknownLengthContent(Stream body) : HttpContent
        {
            protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(body);

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => body.CopyToAsync(stream);

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        // A body that never sends anything; only cancelling a read ends it.
        private sealed class StalledStream : MemoryStream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        private Task Download(Func<HttpResponseMessage> respond, string url = "https://images.example/car.png") =>
            new DownloadImageHandler(
                _bus,
                new StubHttpClientFactory((request, _) =>
                {
                    _requested.Add(request.RequestUri!);
                    return Task.FromResult(respond());
                }),
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Downloads:MaxBytes"] = "10",
                        ["Downloads:Timeout"] = "00:00:00.200"
                    })
                    .Build(),
                NullLogger<DownloadImageHandler>.Instance)
                .Handle(new DownloadImage { CaseNumber = CaseNumber, CustomerId = "acme", ImageId = 2, ImageUrl = url });

        private static HttpResponseMessage Ok(HttpContent content) => new(HttpStatusCode.OK) { Content = content };

        private UnableToDownloadImage Failure()
        {
            _bus.Events.OfType<MessageSent<ImageDownloaded>>().ShouldBeEmpty();

            var failure = _bus.Events.OfType<MessageSent<UnableToDownloadImage>>().ShouldHaveSingleItem().CommandMessage;
            failure.CaseNumber.ShouldBe(CaseNumber);
            failure.ImageId.ShouldBe(2);

            return failure;
        }

        [Fact]
        public async Task Stores_the_image_on_the_data_bus_and_reports_its_ticket()
        {
            byte[] image = [1, 2, 3, 4];

            await Download(() => Ok(new ByteArrayContent(image)));

            var downloaded = _bus.Events.OfType<MessageSent<ImageDownloaded>>().ShouldHaveSingleItem().CommandMessage;
            downloaded.CaseNumber.ShouldBe(CaseNumber);
            downloaded.ImageId.ShouldBe(2);

            await using var stored = await _bus.Advanced.DataBus.OpenRead(downloaded.ImageTicket);
            using var copy = new MemoryStream();
            await stored.CopyToAsync(copy, Token);
            copy.ToArray().ShouldBe(image);
        }

        [Theory]
        [InlineData("file:///etc/passwd")]
        [InlineData("ftp://images.example/car.png")]
        [InlineData("/car.png")]
        public async Task Refuses_a_url_that_is_not_absolute_http_without_requesting_it(string url)
        {
            await Download(() => Ok(new ByteArrayContent([1])), url);

            _requested.ShouldBeEmpty();
            Failure().Error.ShouldBe("The image URL is not an absolute http or https URL.");
        }

        [Fact]
        public async Task Reports_an_error_status()
        {
            await Download(() => new HttpResponseMessage(HttpStatusCode.NotFound));

            Failure().Error.ShouldContain("404");
        }

        [Fact]
        public async Task Refuses_an_image_that_says_it_is_over_the_limit()
        {
            await Download(() => Ok(new ByteArrayContent(new byte[11])));

            Failure().Error.ShouldBe("The image has 11 bytes; the limit is 10.");
        }

        [Fact]
        public async Task Refuses_an_image_over_the_limit_that_does_not_say_its_length()
        {
            await Download(() => Ok(new UnknownLengthContent(new MemoryStream(new byte[11]))));

            Failure().Error.ShouldContain("10");
        }

        [Fact]
        public async Task Gives_up_on_an_image_that_takes_too_long()
        {
            await Download(() => Ok(new UnknownLengthContent(new StalledStream())));

            Failure().Error.ShouldStartWith("The download took longer than");
        }
    }
}
