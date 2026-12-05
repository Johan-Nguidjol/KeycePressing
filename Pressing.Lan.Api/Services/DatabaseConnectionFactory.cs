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
                    await EnsurePickupRequestsTableAsync(connection, cancellationToken);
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

    private static async Task EnsurePickupRequestsTableAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS pickup_requests (
              id CHAR(36) PRIMARY KEY,
              request_code VARCHAR(32) NOT NULL UNIQUE,
              customer_name VARCHAR(160) NOT NULL,
              phone_number VARCHAR(40) NOT NULL,
              whatsapp_number VARCHAR(40) NULL,
              email VARCHAR(190) NULL,
              pickup_address VARCHAR(300) NOT NULL,
              preferred_pickup_at DATETIME(6) NOT NULL,
              is_express BOOLEAN NOT NULL DEFAULT FALSE,
              items_json TEXT NOT NULL,
              estimated_total DECIMAL(12,2) NOT NULL DEFAULT 0,
              notes VARCHAR(1000) NOT NULL DEFAULT '',
              status ENUM('Pending','Scheduled','PickedUpByCourier','ConvertedToTicket','Cancelled') NOT NULL DEFAULT 'Pending',
              assigned_courier VARCHAR(120) NULL,
              client_id CHAR(36) NULL,
              ticket_id CHAR(36) NULL,
              created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              updated_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
              INDEX ix_pickup_status_date (status, preferred_pickup_at),
              INDEX ix_pickup_code (request_code),
              INDEX ix_pickup_phone (phone_number)
            ) ENGINE=InnoDB;
            """;
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
