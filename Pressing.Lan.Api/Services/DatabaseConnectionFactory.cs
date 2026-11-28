using MySqlConnector;

namespace Pressing.Lan.Api.Services;

public sealed class DatabaseConnectionFactory(IConfiguration configuration)
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static bool _schemaMigrated;
    private readonly string _connectionString = configuration.GetConnectionString("PressingDatabase")
        ?? throw new InvalidOperationException("ConnectionStrings:PressingDatabase est manquante. Configure le compte MariaDB local du serveur.");

    public async Task<MySqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        if (!_schemaMigrated)
        {
            await MigrationLock.WaitAsync(cancellationToken);
            try
            {
                if (!_schemaMigrated)
                {
                    await EnsureColumnAsync(connection, "ticket_items", "treatments", "VARCHAR(500) NOT NULL DEFAULT '[]'", cancellationToken);
                    await EnsureColumnAsync(connection, "clients", "email", "VARCHAR(190) NULL", cancellationToken);
                    _schemaMigrated = true;
                }
            }
            finally { MigrationLock.Release(); }
        }
        return connection;
    }

    private static async Task EnsureColumnAsync(MySqlConnection connection, string table, string column, string definition, CancellationToken cancellationToken)
    {
        await using var check = new MySqlCommand($"SHOW COLUMNS FROM `{table}` LIKE @column", connection);
        check.Parameters.AddWithValue("@column", column);
        var exists = await check.ExecuteScalarAsync(cancellationToken);
        if (exists is null)
        {
            await using var alter = new MySqlCommand($"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition}", connection);
            await alter.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
