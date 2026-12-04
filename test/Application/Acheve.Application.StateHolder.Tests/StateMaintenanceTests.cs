using System.Collections.Concurrent;
using Acheve.Common.Messages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Acheve.Application.StateHolder.Tests
{
    public class StateMaintenanceTests
    {
        private static readonly TimeSpan Retention = TimeSpan.FromHours(1);
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        private readonly FakeStore _store = new();
        private readonly State _state;

        public StateMaintenanceTests() => _state = new State(_time);

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        private sealed class FakeStore : ICaseStateStore
        {
            public List<CaseSnapshot> Stored { get; } = [];

            public ConcurrentQueue<DateTimeOffset> Cleanups { get; } = new();

            public bool Initialized { get; private set; }

            public bool FailNextCleanup { get; set; }

            public Task Initialize(CancellationToken cancellationToken)
            {
                Initialized = true;
                return Task.CompletedTask;
            }

            public Task<IReadOnlyList<CaseSnapshot>> LoadAll(CancellationToken cancellationToken) =>
                Initialized
                    ? Task.FromResult<IReadOnlyList<CaseSnapshot>>(Stored)
                    : throw new InvalidOperationException("Loaded before the store was initialized.");

            public Task DeleteFinishedBefore(DateTimeOffset cutoff, CancellationToken cancellationToken)
            {
                Cleanups.Enqueue(cutoff);

                if (FailNextCleanup)
                {
                    FailNextCleanup = false;
                    throw new InvalidOperationException("The database is down.");
                }

                return Task.CompletedTask;
            }

            public Task Save(CaseSnapshot snapshot, CancellationToken cancellationToken) => Task.CompletedTask;

            public Task<CaseSnapshot?> Get(string ticket, string customerId, CancellationToken cancellationToken) =>
                Task.FromResult<CaseSnapshot?>(null);
        }

        private CaseSnapshot Case(string ticket, EstimationStates state, TimeSpan age) => new()
        {
            Ticket = ticket,
            CustomerId = "acme",
            State = state,
            FirstSeen = _time.GetUtcNow() - age,
            UpdatedAt = _time.GetUtcNow() - age
        };

        private StateMaintenance CreateSut() =>
            new(
                _state,
                _store,
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["State:Retention"] = Retention.ToString(),
                        ["State:CleanupInterval"] = Interval.ToString()
                    })
                    .Build(),
                _time,
                NullLogger<StateMaintenance>.Instance);

        private bool Knows(string ticket) => _state.GetState(ticket, "acme") is not null;

        // The cleanup runs in the background.
        private static async Task Eventually(Func<bool> condition)
        {
            for (var i = 0; i < 500 && !condition(); i++)
            {
                await Task.Delay(10, Token);
            }

            condition().ShouldBeTrue();
        }

        [Fact]
        public async Task The_stored_cases_are_known_as_soon_as_it_has_started()
        {
            _store.Stored.Add(Case("running", EstimationStates.WaitingForImagesToBeAnalysed, TimeSpan.FromMinutes(1)));
            using var sut = CreateSut();

            await sut.StartAsync(Token);

            Knows("running").ShouldBeTrue();

            await sut.StopAsync(Token);
        }

        [Fact]
        public async Task Forgets_only_the_cases_that_finished_longer_ago_than_the_retention()
        {
            _store.Stored.Add(Case("old", EstimationStates.CustomerNotified, TimeSpan.FromHours(2)));
            _store.Stored.Add(Case("recent", EstimationStates.CustomerNotified, TimeSpan.FromMinutes(55)));
            _store.Stored.Add(Case("stuck", EstimationStates.WaitingForImagesToBeAnalysed, TimeSpan.FromHours(2)));
            using var sut = CreateSut();

            await sut.StartAsync(Token);
            await Eventually(() => !Knows("old"));

            Knows("recent").ShouldBeTrue();
            Knows("stuck").ShouldBeTrue();
            _store.Cleanups.ShouldHaveSingleItem().ShouldBe(_time.GetUtcNow() - Retention);

            _time.Advance(Interval);

            await Eventually(() => !Knows("recent"));
            Knows("stuck").ShouldBeTrue();

            await sut.StopAsync(Token);
        }

        [Fact]
        public async Task A_failed_cleanup_runs_again_after_the_interval()
        {
            _store.Stored.Add(Case("old", EstimationStates.CustomerNotified, TimeSpan.FromHours(2)));
            _store.FailNextCleanup = true;
            using var sut = CreateSut();

            await sut.StartAsync(Token);
            await Eventually(() => _store.Cleanups.Count == 1);

            // Still in memory: it is only forgotten once the store has deleted it.
            Knows("old").ShouldBeTrue();

            _time.Advance(Interval);

            await Eventually(() => !Knows("old"));

            await sut.StopAsync(Token);
        }
    }
}
