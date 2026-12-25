using Testcontainers.PostgreSql;

namespace Behind.Tests.Helpers;

public static class PostgresTestContainer
{
    // A unique user prevents a reused host port from reusing a stopped container's Npgsql pool.
    public static PostgreSqlBuilder Builder(string image) =>
        new PostgreSqlBuilder(image).WithUsername($"behind_test_{Guid.NewGuid():N}");
}
