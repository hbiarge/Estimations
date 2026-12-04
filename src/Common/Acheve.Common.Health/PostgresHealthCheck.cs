using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Acheve.Common.Health
{
    // Healthy when the database answers a query.
    internal sealed class PostgresHealthCheck(string connectionString) : IHealthCheck
    {
        // A server that stops answering must fail the check, not hang it: short timeouts, and no waiting for the
        // server to confirm that a query was cancelled.
        private readonly string _connectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Timeout = 3,
            CommandTimeout = 3,
            CancellationTimeout = -1
        }.ConnectionString;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            try
            {
                await using var connection = new NpgsqlConnection(_connectionString);
                await connection.OpenAsync(cancellationToken);

                await using var command = new NpgsqlCommand("SELECT 1", connection);
                await command.ExecuteScalarAsync(cancellationToken);

                return HealthCheckResult.Healthy();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, "PostgreSQL can't be queried.", e);
            }
        }
    }
}
