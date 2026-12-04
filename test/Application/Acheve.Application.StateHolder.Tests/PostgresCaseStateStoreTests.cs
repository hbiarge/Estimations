using Acheve.Common.Messages;

namespace Acheve.Application.StateHolder.Tests
{
    // The store against a real PostgreSQL: what it does is mostly SQL. Each test has a database of its own.
    public sealed class PostgresCaseStateStoreTests : IAsyncLifetime
    {
        private static readonly DateTimeOffset Noon = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        private PostgresDatabase? _database;
        private PostgresCaseStateStore _store = null!;

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        public async ValueTask InitializeAsync()
        {
            _database = await PostgresDatabase.CreateAsync(Token);
            _store = new PostgresCaseStateStore(_database.DataSource);
        }

        public async ValueTask DisposeAsync()
        {
            if (_database is not null)
            {
                await _database.DisposeAsync();
            }
        }

        private static CaseSnapshot Case(
            string ticket,
            EstimationStates state = EstimationStates.WaitingForImagesToBeAnalysed,
            string customerId = "acme",
            DateTimeOffset? updatedAt = null) => new()
            {
                Ticket = ticket,
                CustomerId = customerId,
                State = state,
                FirstSeen = Noon,
                UpdatedAt = updatedAt ?? Noon
            };

        private async Task<CaseSnapshot> Stored(string ticket, string customerId = "acme") =>
            (await _store.Get(ticket, customerId, Token)).ShouldNotBeNull();

        private async Task Execute(string sql)
        {
            await using var command = _database!.DataSource.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Token);
        }

        [Fact]
        public async Task Initialize_can_run_on_every_start()
        {
            await _store.Initialize(Token);
            await _store.Save(Case("a"), Token);

            await _store.Initialize(Token);

            (await _store.LoadAll(Token)).ShouldHaveSingleItem();
        }

        [Fact]
        public async Task Initialize_renames_the_old_client_column_and_keeps_the_cases()
        {
            await Execute(
                """
                CREATE TABLE case_states (
                    ticket            text        NOT NULL,
                    client_id         text        NOT NULL,
                    state             integer     NOT NULL,
                    first_seen        timestamptz NOT NULL,
                    updated_at        timestamptz NOT NULL,
                    result            text        NULL,
                    failure_reason    text        NULL,
                    estimation_ticket text        NULL,
                    skipped_images    jsonb       NOT NULL,
                    PRIMARY KEY (ticket, client_id)
                );
                INSERT INTO case_states VALUES ('old', 'acme', 40, now(), now(), 'Success', NULL, 'estimation', '[]');
                """);

            await _store.Initialize(Token);

            (await Stored("old")).EstimationTicket.ShouldBe("estimation");
            // And the table works as a new one does.
            await _store.Save(Case("new"), Token);
            (await _store.LoadAll(Token)).Count.ShouldBe(2);
        }

        [Fact]
        public async Task A_saved_case_comes_back_with_everything_it_had()
        {
            await _store.Initialize(Token);
            var saved = Case("a", EstimationStates.EstimationError) with
            {
                UpdatedAt = Noon.AddMinutes(3),
                Result = "Failure",
                FailureReason = "estimation_rejected",
                EstimationTicket = "estimation",
                SkippedImages = [new SkippedImage { ImageId = 2, Url = "https://images.example/2.png", Reason = "too large" }]
            };

            await _store.Save(saved, Token);

            foreach (var read in new[] { await Stored("a"), (await _store.LoadAll(Token)).ShouldHaveSingleItem() })
            {
                read.ShouldBe(saved with { SkippedImages = read.SkippedImages });
                var skipped = read.SkippedImages.ShouldHaveSingleItem();
                skipped.ImageId.ShouldBe(2);
                skipped.Url.ShouldBe("https://images.example/2.png");
                skipped.Reason.ShouldBe("too large");
            }
        }

        [Fact]
        public async Task A_case_without_a_result_comes_back_without_one()
        {
            await _store.Initialize(Token);

            await _store.Save(Case("a"), Token);

            var read = await Stored("a");
            read.Result.ShouldBeNull();
            read.FailureReason.ShouldBeNull();
            read.EstimationTicket.ShouldBeNull();
            read.SkippedImages.ShouldBeEmpty();
        }

        [Fact]
        public async Task A_higher_state_replaces_the_case_but_keeps_when_it_was_first_seen()
        {
            await _store.Initialize(Token);
            await _store.Save(Case("a"), Token);

            await _store.Save(
                Case("a", EstimationStates.CustomerNotified, updatedAt: Noon.AddMinutes(5)) with
                {
                    FirstSeen = Noon.AddMinutes(5),
                    Result = "Success"
                },
                Token);

            var read = await Stored("a");
            read.State.ShouldBe(EstimationStates.CustomerNotified);
            read.Result.ShouldBe("Success");
            read.UpdatedAt.ShouldBe(Noon.AddMinutes(5));
            read.FirstSeen.ShouldBe(Noon);
        }

        [Theory]
        [InlineData(EstimationStates.WaitingForImagesToBeDownloaded)]
        [InlineData(EstimationStates.WaitingForEstimation)]
        public async Task A_state_that_is_not_higher_changes_nothing(EstimationStates late)
        {
            await _store.Initialize(Token);
            await _store.Save(Case("a", EstimationStates.WaitingForEstimation), Token);

            await _store.Save(Case("a", late, updatedAt: Noon.AddMinutes(5)) with { Result = "Failure" }, Token);

            var read = await Stored("a");
            read.State.ShouldBe(EstimationStates.WaitingForEstimation);
            read.Result.ShouldBeNull();
            read.UpdatedAt.ShouldBe(Noon);
        }

        [Fact]
        public async Task A_customer_only_gets_its_own_case()
        {
            await _store.Initialize(Token);
            await _store.Save(Case("a"), Token);
            await _store.Save(Case("a", EstimationStates.WaitingForEstimation, customerId: "globex"), Token);

            (await Stored("a")).State.ShouldBe(EstimationStates.WaitingForImagesToBeAnalysed);
            (await Stored("a", "globex")).State.ShouldBe(EstimationStates.WaitingForEstimation);
            (await _store.Get("a", "initech", Token)).ShouldBeNull();
        }

        [Fact]
        public async Task Deletes_only_the_cases_that_finished_before_the_cutoff()
        {
            await _store.Initialize(Token);
            var cutoff = Noon.AddHours(1);
            await _store.Save(Case("notified", EstimationStates.CustomerNotified), Token);
            await _store.Save(Case("not-notified", EstimationStates.CustomerNotificationError), Token);
            await _store.Save(Case("at-cutoff", EstimationStates.CustomerNotified, updatedAt: cutoff), Token);
            // An estimation error is not the end: the customer still has to be told.
            await _store.Save(Case("running", EstimationStates.EstimationError), Token);

            await _store.DeleteFinishedBefore(cutoff, Token);

            (await _store.LoadAll(Token)).Select(x => x.Ticket).ShouldBe(["at-cutoff", "running"], ignoreOrder: true);
        }
    }
}
