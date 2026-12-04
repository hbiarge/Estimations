using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Acheve.Common.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Acheve.Common.Health.Tests
{
    // Only the failing side is tested here: a healthy answer needs the real servers.
    public class DependencyHealthCheckTests
    {
        private static CancellationToken Token => TestContext.Current.CancellationToken;

        // A server that accepts connections (the system completes them) and never says anything.
        [Fact]
        public async Task A_server_that_never_answers_is_unhealthy_within_seconds()
        {
            using var silent = new TcpListener(IPAddress.Loopback, 0);
            silent.Start();
            var port = ((IPEndPoint)silent.LocalEndpoint).Port;
            var clock = Stopwatch.StartNew();

            var report = await CheckAsync(
                x =>
                {
                    x.AddRabbitMqHealthCheck();
                    x.AddPostgresHealthCheck(Constants.Resources.StateHolderDatabase);
                },
                port);

            report.Entries.Values.ShouldAllBe(x => x.Status == HealthStatus.Unhealthy);
            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(12));
        }

        // A port nothing listens on.
        private static int ClosedPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static async Task<HealthReport> CheckAsync(Action<HostApplicationBuilder> add, int? serverPort = null)
        {
            var port = serverPort ?? ClosedPort();
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{Constants.Resources.Messaging}"] = $"amqp://guest:guest@127.0.0.1:{port}",
                [$"ConnectionStrings:{Constants.Resources.StateHolderDatabase}"] =
                    $"Host=127.0.0.1;Port={port};Username=postgres;Password=secret;Database=db"
            });
            add(builder);

            await using var services = builder.Services.BuildServiceProvider();

            return await services.GetRequiredService<HealthCheckService>().CheckHealthAsync(Token);
        }

        [Fact]
        public async Task RabbitMq_that_cant_be_reached_is_unhealthy()
        {
            var report = await CheckAsync(x => x.AddRabbitMqHealthCheck());

            report.Entries[Constants.Resources.Messaging].Status.ShouldBe(HealthStatus.Unhealthy);
        }

        [Fact]
        public async Task Postgres_that_cant_be_reached_is_unhealthy()
        {
            var report = await CheckAsync(x => x.AddPostgresHealthCheck(Constants.Resources.StateHolderDatabase));

            report.Entries[Constants.Resources.StateHolderDatabase].Status.ShouldBe(HealthStatus.Unhealthy);
        }

        // /alive runs only the checks tagged "live": a dependency that is down must not make the service look dead.
        [Fact]
        public async Task The_dependency_checks_are_for_readiness_only()
        {
            var report = await CheckAsync(x =>
            {
                x.AddRabbitMqHealthCheck();
                x.AddPostgresHealthCheck(Constants.Resources.StateHolderDatabase);
            });

            report.Entries.Count.ShouldBe(2);
            report.Entries.Values.ShouldAllBe(x => x.Tags.Single() == "ready");
        }
    }
}
