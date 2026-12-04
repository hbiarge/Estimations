using Npgsql;

namespace Acheve.Application.StateHolder.Tests
{
    /// <summary>
    /// An empty database of its own on the PostgreSQL server of ESTIMATIONS_TEST_POSTGRES (a connection string of a
    /// user that can create databases), dropped afterwards. Without that variable the test is skipped, except in CI,
    /// where it fails: there the tests must run.
    /// </summary>
    internal sealed class PostgresDatabase : IAsyncDisposable
    {
        private const string Variable = "ESTIMATIONS_TEST_POSTGRES";

        private readonly string _server;
        private readonly string _name;

        private PostgresDatabase(string server, string name)
        {
            _server = server;
            _name = name;
            DataSource = NpgsqlDataSource.Create(
                new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString);
        }

        public NpgsqlDataSource DataSource { get; }

        public static async Task<PostgresDatabase> CreateAsync(CancellationToken cancellationToken)
        {
            var server = Environment.GetEnvironmentVariable(Variable);

            if (string.IsNullOrWhiteSpace(server))
            {
                if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"{Variable} must be set in CI.");
                }

                Assert.Skip($"Needs a PostgreSQL server: set {Variable} (see Tests in the README).");
            }

            var name = $"estimations_test_{Guid.NewGuid():N}";
            await Execute(server, $"CREATE DATABASE {name}", cancellationToken);

            return new PostgresDatabase(server, name);
        }

        public async ValueTask DisposeAsync()
        {
            await DataSource.DisposeAsync();
            await Execute(_server, $"DROP DATABASE {_name} WITH (FORCE)", CancellationToken.None);
        }

        private static async Task Execute(string connectionString, string sql, CancellationToken cancellationToken)
        {
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            await using var command = dataSource.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
