using Acheve.Common.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Acheve.Common.Health
{
    /// <summary>
    /// Checks of the servers a service can't work without. They are readiness checks: /health fails while a server
    /// can't be reached, and /alive stays healthy, because restarting the service wouldn't help.
    /// </summary>
    public static class DependencyHealthCheckExtensions
    {
        private const string ReadyTag = "ready";

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

        /// <summary>Checks the RabbitMQ server of the messaging connection string.</summary>
        public static TBuilder AddRabbitMqHealthCheck<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
        {
            var connectionString = builder.Configuration.GetMessagingConnectionString();
            var clientName = $"{builder.Environment.ApplicationName} health check";

            // A single instance: it keeps its connection between checks.
            builder.Services.AddSingleton(_ => new RabbitMqHealthCheck(new Uri(connectionString), clientName));

            builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
                Constants.Resources.Messaging,
                services => services.GetRequiredService<RabbitMqHealthCheck>(),
                failureStatus: null,
                tags: [ReadyTag],
                timeout: Timeout));

            return builder;
        }

        /// <summary>Checks the PostgreSQL database of the connection string with this name.</summary>
        public static TBuilder AddPostgresHealthCheck<TBuilder>(this TBuilder builder, string connectionName)
            where TBuilder : IHostApplicationBuilder
        {
            var connectionString = builder.Configuration.GetRequiredConnectionString(connectionName);

            builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
                connectionName,
                _ => new PostgresHealthCheck(connectionString),
                failureStatus: null,
                tags: [ReadyTag],
                timeout: Timeout));

            return builder;
        }
    }
}
