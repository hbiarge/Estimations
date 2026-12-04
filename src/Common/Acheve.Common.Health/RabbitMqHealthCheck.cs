using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace Acheve.Common.Health
{
    // Healthy while a connection to the broker is open. The connection is the check's own (Rebus doesn't show the
    // state of its connections) and is kept between checks, so a check doesn't open one every few seconds.
    internal sealed class RabbitMqHealthCheck(Uri uri, string clientName) : IHealthCheck, IAsyncDisposable
    {
        private readonly ConnectionFactory _factory = new()
        {
            Uri = uri,
            // A broker that stops answering is only noticed by the missed heartbeats (60 s apart by default).
            RequestedHeartbeat = TimeSpan.FromSeconds(5),
            // A lost connection is replaced by the next check.
            AutomaticRecoveryEnabled = false
        };

        private readonly SemaphoreSlim _gate = new(1, 1);

        private IConnection? _connection;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken);

            try
            {
                if (_connection is { IsOpen: false })
                {
                    await _connection.DisposeAsync();
                    _connection = null;
                }

                _connection ??= await _factory.CreateConnectionAsync(clientName, cancellationToken);

                return HealthCheckResult.Healthy();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, "RabbitMQ can't be reached.", e);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }

            _gate.Dispose();
        }
    }
}
