using System.Collections.Concurrent;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace BoardingHouse.IntegrationTests.Fixtures;

// One Postgres and one Redis container for the whole test run instead of one per test class. Migrations run once into
// a template database; each fixture gets its own copy (CREATE DATABASE ... TEMPLATE) and its own Redis database, so
// test classes stay isolated and can run in parallel. The containers are left to Testcontainers' resource reaper,
// which removes them when the test process exits (xUnit v2 has no assembly-level fixture to dispose them).
internal static class SharedTestInfrastructure
{
    private const string TemplateDatabase = "boarding_house_template";
    private const int RedisDatabaseCount = 16;

    public const string TruncateAllTablesSql =
        """
        TRUNCATE TABLE
            users, refresh_tokens, email_verification_tokens, password_reset_tokens,
            roles, permissions, user_roles, role_permissions,
            organizations, organization_settings,
            properties, rooms, room_amenities, room_assets, room_asset_condition_histories,
            room_asset_condition_history_media,
            utility_services, utility_readings,
            leases, lease_tenants, lease_status_histories, lease_utility_services, lease_expiry_notices,
            invoices, invoice_items, invoice_status_histories, invoice_number_sequences, invoice_reminders,
            invoice_generation_runs,
            payments, payment_transactions, organization_payment_gateways, organization_payment_gateway_credential_histories,
            media_assets,
            tenant_profiles,
            tasks, task_status_histories, task_notices,
            message_deliveries, notifications
        CASCADE
        """;

    // Many hosts run at once, each with its own Npgsql pool: the default 100 connections are not enough.
    private static readonly PostgreSqlContainer Postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithTmpfsMount("/var/lib/postgresql/data")
        .WithCommand("-c", "max_connections=500")
        .Build();

    private static readonly RedisContainer Redis = new RedisBuilder("redis:7-alpine").Build();

    private static readonly Lazy<Task> Started = new(StartAsync);

    // CREATE DATABASE fails when another session is copying the same template at that moment.
    private static readonly SemaphoreSlim CreateDatabaseLock = new(1, 1);

    private static readonly SemaphoreSlim RedisDatabaseSlots = new(RedisDatabaseCount, RedisDatabaseCount);
    private static readonly ConcurrentQueue<int> FreeRedisDatabases = new(Enumerable.Range(0, RedisDatabaseCount));

    private static async Task StartAsync()
    {
        await Task.WhenAll(Postgres.StartAsync(), Redis.StartAsync());

        await ExecuteAdminAsync($"CREATE DATABASE {TemplateDatabase}");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionStringFor(TemplateDatabase, pooling: false))
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync();
    }

    public static async Task<TestDatabase> CreateDatabaseAsync()
    {
        await Started.Value;

        var name = $"test_{Guid.NewGuid():N}";

        await CreateDatabaseLock.WaitAsync();
        try
        {
            await ExecuteAdminAsync($"CREATE DATABASE {name} TEMPLATE {TemplateDatabase}");
        }
        finally
        {
            CreateDatabaseLock.Release();
        }

        return new TestDatabase(name, ConnectionStringFor(name));
    }

    public static async Task DropDatabaseAsync(TestDatabase database)
    {
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS {database.Name} WITH (FORCE)");
    }

    public static async Task<TestRedisDatabase> RentRedisDatabaseAsync()
    {
        await Started.Value;
        await RedisDatabaseSlots.WaitAsync();

        if (!FreeRedisDatabases.TryDequeue(out var index))
        {
            RedisDatabaseSlots.Release();
            throw new InvalidOperationException("No free Redis database although a slot was acquired.");
        }

        ConnectionMultiplexer? connection = null;
        try
        {
            var connectionString = $"{Redis.GetConnectionString()},defaultDatabase={index}";
            var redisOptions = ConfigurationOptions.Parse(connectionString);
            redisOptions.AllowAdmin = true;
            connection = await ConnectionMultiplexer.ConnectAsync(redisOptions);

            var database = new TestRedisDatabase(index, connectionString, connection);
            await database.FlushAsync();
            return database;
        }
        catch
        {
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }

            FreeRedisDatabases.Enqueue(index);
            RedisDatabaseSlots.Release();
            throw;
        }
    }

    public static async Task ReturnRedisDatabaseAsync(TestRedisDatabase database)
    {
        await database.Connection.DisposeAsync();
        FreeRedisDatabases.Enqueue(database.Index);
        RedisDatabaseSlots.Release();
    }

    private static string ConnectionStringFor(string database, bool pooling = true) =>
        new NpgsqlConnectionStringBuilder(Postgres.GetConnectionString())
        {
            Database = database,
            Pooling = pooling
        }.ConnectionString;

    private static async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionStringFor("postgres", pooling: false));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

internal sealed record TestDatabase(string Name, string ConnectionString);

internal sealed record TestRedisDatabase(int Index, string ConnectionString, ConnectionMultiplexer Connection)
{
    public Task FlushAsync() =>
        Connection.GetServer(Connection.GetEndPoints().Single()).FlushDatabaseAsync(Index);
}
