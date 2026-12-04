using Microsoft.Extensions.Time.Testing;

namespace Acheve.External.Shared.Tests
{
    public class SeenRequestsTests
    {
        private readonly FakeTimeProvider _time = new();
        private readonly SeenRequests _seen;

        public SeenRequestsTests() => _seen = new SeenRequests(_time);

        private void At(int minutes, int seconds = 0) =>
            _time.SetUtcNow(_time.Start + new TimeSpan(0, minutes, seconds));

        [Fact]
        public void A_key_is_new_only_the_first_time_while_it_is_remembered()
        {
            _seen.IsNew("a").ShouldBeTrue();

            At(10);
            _seen.IsNew("a").ShouldBeFalse();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void A_request_without_a_key_is_always_new(string? key)
        {
            _seen.IsNew(key).ShouldBeTrue();
            _seen.IsNew(key).ShouldBeTrue();
            _seen.Count.ShouldBe(0);
        }

        [Fact]
        public void An_expired_key_is_new_again_even_before_a_sweep_removes_it()
        {
            _seen.IsNew("a");
            At(9, 30);
            _seen.IsNew("b"); // sweeps while "a" is still alive

            At(10, 1);

            _seen.IsNew("a").ShouldBeTrue();
            _seen.IsNew("a").ShouldBeFalse();
        }

        [Fact]
        public void Expired_keys_are_removed_by_a_sweep_that_runs_at_most_once_a_minute()
        {
            _seen.IsNew("a");
            At(9, 30);
            _seen.IsNew("b");

            At(10, 1);
            _seen.IsNew("c");
            _seen.Count.ShouldBe(3); // "a" has expired, but the last sweep was 31 seconds ago

            At(10, 30);
            _seen.IsNew("d");
            _seen.Count.ShouldBe(3); // b, c and d
        }

        [Fact]
        public void Only_one_of_many_concurrent_requests_gets_an_expired_key()
        {
            for (var round = 0; round < 100; round++)
            {
                var key = $"key-{round}";
                _seen.IsNew(key);
                _time.Advance(TimeSpan.FromMinutes(11));
                var accepted = 0;

                Parallel.For(0, 32, _ =>
                {
                    if (_seen.IsNew(key))
                    {
                        Interlocked.Increment(ref accepted);
                    }
                });

                accepted.ShouldBe(1);
            }
        }
    }
}
