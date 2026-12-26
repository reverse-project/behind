using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CommonDatabase;

public sealed class PostgresContainerPoolTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReusedPortDoesNotReuseStoppedContainersPool()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        string firstConnectionString;
        ushort port;
        await using (var first = PostgresTestContainer.Builder(image).Build())
        {
            await first.StartAsync();
            firstConnectionString = first.GetConnectionString();
            port = first.GetMappedPublicPort(PostgreSqlBuilder.PostgreSqlPort);
            await using var connection = new NpgsqlConnection(firstConnectionString);
            await connection.OpenAsync();
        }

        try
        {
            await using var second = PostgresTestContainer.Builder(image)
                .WithPortBinding(port, PostgreSqlBuilder.PostgreSqlPort).Build();
            await second.StartAsync();
            var secondConnectionString = second.GetConnectionString();
            try
            {
                var firstSettings = new NpgsqlConnectionStringBuilder(firstConnectionString);
                var secondSettings = new NpgsqlConnectionStringBuilder(secondConnectionString);
                Assert.Equal(firstSettings.Port, secondSettings.Port);
                Assert.NotEqual(firstSettings.Username, secondSettings.Username);

                await using var connection = new NpgsqlConnection(secondConnectionString);
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand("SELECT 1", connection);
                Assert.Equal(1, await command.ExecuteScalarAsync());
            }
            finally
            {
                NpgsqlConnection.ClearPool(new NpgsqlConnection(secondConnectionString));
            }
        }
        finally
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(firstConnectionString));
        }
    }
}
