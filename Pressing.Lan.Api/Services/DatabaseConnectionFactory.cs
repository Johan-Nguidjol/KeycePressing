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
                    await EnsureSessionsTableAsync(connection, cancellationToken);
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

    private static async Task EnsureSessionsTableAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS app_sessions (
              token_hash CHAR(64) PRIMARY KEY,
              user_id CHAR(36) NOT NULL,
              expires_at DATETIME(6) NOT NULL,
              created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              CONSTRAINT fk_sessions_user FOREIGN KEY (user_id) REFERENCES app_users(id) ON DELETE CASCADE,
              INDEX ix_sessions_user (user_id),
              INDEX ix_sessions_expires (expires_at)
            ) ENGINE=InnoDB;
            """;
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
