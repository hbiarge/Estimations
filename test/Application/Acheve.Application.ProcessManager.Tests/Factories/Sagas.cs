using Acheve.Application.ProcessManager.Handlers;
using Acheve.Common.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Rebus.Activation;
using Rebus.Backoff;
using Rebus.Bus;
using Rebus.Config;
using Rebus.TestHelpers;
using System.Diagnostics.Metrics;

namespace Acheve.Application.ProcessManager.Tests.Factories
{
    public static class Sagas
    {
        // The customers with their own metric label in the tests; every other one is "other".
        public static readonly CustomerLabels Customers = new(["acme", "globex"]);

        public static EstimationSaga Create(
            IBus bus,
            EstimationMetrics? metrics = null,
            TimeProvider? timeProvider = null,
            ICaseAttachments? attachments = null,
            ILogger<EstimationSaga>? logger = null) =>
            new(
                bus,
                attachments ?? new FakeCaseAttachments(),
                metrics ?? new EstimationMetrics(CreateMeterFactory(), Customers),
                timeProvider ?? TimeProvider.System,
                logger ?? new NullLogger<EstimationSaga>());

        /// <summary>
        /// A saga fixture whose bus looks for the next message every millisecond. With Rebus's default, an idle worker
        /// sleeps up to a few hundred milliseconds, and every message a test delivers waits for it to wake up.
        /// </summary>
        public static SagaFixture<EstimationSaga> Fixture(Func<EstimationSaga> create) =>
            SagaFixture.For<EstimationSaga>(() =>
            {
                var activator = new BuiltinHandlerActivator();
                activator.Register(create);

                return Configure.With(activator).Options(o => o.SetBackoffTimes(TimeSpan.FromMilliseconds(1)));
            });

        public static IMeterFactory CreateMeterFactory() =>
            new ServiceCollection()
                .AddMetrics()
                .BuildServiceProvider()
                .GetRequiredService<IMeterFactory>();

        // Remembers the attachments the saga deleted.
        public sealed class FakeCaseAttachments : ICaseAttachments
        {
            public List<string> Deleted { get; } = [];

            public Task Delete(string ticket)
            {
                Deleted.Add(ticket);
                return Task.CompletedTask;
            }
        }
    }
}
