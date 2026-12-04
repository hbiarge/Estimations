using Acheve.Application.ProcessManager;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Rebus.Activation;
using Rebus.Bus;
using Rebus.Config;
using Rebus.DataBus;
using Rebus.DataBus.FileSystem;
using Rebus.Time;
using Rebus.Transport.InMem;

namespace Acheve.Application.ProcessManager.Tests
{
    // A real bus with the data bus in a folder, as in production. Only the clock is fake.
    public sealed class DataBusSweeperTests : IDisposable
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        private readonly string _folder = Directory.CreateTempSubdirectory("databus-").FullName;
        private readonly BuiltinHandlerActivator _activator = new();
        private readonly IBus _bus;

        public DataBusSweeperTests()
        {
            _bus = Configure.With(_activator)
                .Transport(t => t.UseInMemoryTransport(new InMemNetwork(), "sweeper"))
                .DataBus(d => d.StoreInFileSystem(_folder))
                .Options(o => o.Register<IRebusTime>(_ => new Clock(_time)))
                .Start();
        }

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        // The time the data bus records when it saves an attachment.
        private sealed class Clock(TimeProvider time) : IRebusTime
        {
            public DateTimeOffset Now => time.GetUtcNow();
        }

        public void Dispose()
        {
            _activator.Dispose();
            Directory.Delete(_folder, recursive: true);
        }

        private async Task<string> Attach() =>
            (await _bus.Advanced.DataBus.CreateAttachment(new MemoryStream([1, 2, 3]))).Id;

        private bool Exists(string ticket) => _bus.Advanced.DataBus.Query().Contains(ticket);

        // The sweep runs in the background.
        private static async Task Eventually(Func<bool> condition)
        {
            for (var i = 0; i < 500 && !condition(); i++)
            {
                await Task.Delay(10, Token);
            }

            condition().ShouldBeTrue();
        }

        [Fact]
        public async Task Deletes_the_attachments_older_than_the_retention_at_start_and_then_every_interval()
        {
            var old = await Attach();
            _time.Advance(TimeSpan.FromHours(2));
            var recent = await Attach();

            using var sut = new DataBusSweeper(
                _bus,
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["DataBus:Retention"] = "01:00:00",
                        ["DataBus:SweepInterval"] = "00:15:00"
                    })
                    .Build(),
                _time,
                NullLogger<DataBusSweeper>.Instance);

            await sut.StartAsync(Token);
            await Eventually(() => !Exists(old));

            Exists(recent).ShouldBeTrue();

            _time.Advance(TimeSpan.FromMinutes(75));

            await Eventually(() => !Exists(recent));

            await sut.StopAsync(Token);
        }
    }
}
