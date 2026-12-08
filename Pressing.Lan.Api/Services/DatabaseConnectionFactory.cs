using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Fabrique de connexions MariaDB/MySQL qui applique automatiquement les migrations de schéma au premier appel.
/// </summary>
public sealed class DatabaseConnectionFactory(IConfiguration configuration)
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1); // Verrou pour éviter les migrations concurrentes
    private static bool _schemaMigrated;
    private readonly string _connectionString = configuration.GetConnectionString("PressingDatabase")
        ?? throw new InvalidOperationException("ConnectionStrings:PressingDatabase est manquante. Configure le compte MariaDB local du serveur.");

    /// <summary>
    /// Ouvre une connexion MySQL et s'assure que les colonnes, tables et index nécessaires existent.
    /// </summary>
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
                    // Ajout des colonnes évolutives sur les tables existantes
                    await EnsureColumnAsync(connection, "ticket_items", "treatments", "VARCHAR(500) NOT NULL DEFAULT '[]'", cancellationToken);
                    await EnsureColumnAsync(connection, "ticket_items", "photo_path", "VARCHAR(500) NULL", cancellationToken);
                    await EnsureColumnAsync(connection, "clients", "email", "VARCHAR(190) NULL", cancellationToken);
                    await EnsureColumnAsync(connection, "clients", "loyalty_points", "INT NOT NULL DEFAULT 0", cancellationToken);
                    await EnsureColumnAsync(connection, "clients", "credit_balance", "DECIMAL(12,2) NOT NULL DEFAULT 0", cancellationToken);
                    await EnsureColumnAsync(connection, "tickets", "discount_amount", "DECIMAL(12,2) NOT NULL DEFAULT 0", cancellationToken);
                    await EnsureColumnAsync(connection, "tickets", "discount_reason", "VARCHAR(160) NOT NULL DEFAULT ''", cancellationToken);
                    await EnsureColumnAsync(connection, "tickets", "credit_used", "DECIMAL(12,2) NOT NULL DEFAULT 0", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "auto_backup_enabled", "BOOLEAN NOT NULL DEFAULT TRUE", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "auto_backup_time", "CHAR(5) NOT NULL DEFAULT '18:00'", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "backup_retention_days", "INT NOT NULL DEFAULT 30", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "backup_catchup_missed", "BOOLEAN NOT NULL DEFAULT TRUE", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "last_auto_backup_at", "DATETIME(6) NULL", cancellationToken);
                    await EnsureColumnAsync(connection, "pressing_settings", "last_auto_backup_status", "VARCHAR(255) NULL", cancellationToken);

                    // Création des tables additionnelles et des index de performance
                    await EnsureSessionsTableAsync(connection, cancellationToken);
                    await EnsurePickupRequestsTableAsync(connection, cancellationToken);
                    await EnsureAssistantHistoryTablesAsync(connection, cancellationToken);
                    await EnsurePerformanceIndexesAsync(connection, cancellationToken);
                    _schemaMigrated = true;
                }
            }
            finally { MigrationLock.Release(); }
        }
        return connection;
    }

    // Ajoute une colonne à une table uniquement si elle n'existe pas encore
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

    private static async Task EnsureAssistantHistoryTablesAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        const string convSql = """
            CREATE TABLE IF NOT EXISTS assistant_conversations (
              id CHAR(36) PRIMARY KEY,
              user_id CHAR(36) NOT NULL,
              title VARCHAR(160) NOT NULL,
              created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              updated_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
              CONSTRAINT fk_ai_conv_user FOREIGN KEY (user_id) REFERENCES app_users(id) ON DELETE CASCADE,
              INDEX ix_ai_conv_user_updated (user_id, updated_at)
            ) ENGINE=InnoDB;
            """;
        await using (var cmd = new MySqlCommand(convSql, connection))
            await cmd.ExecuteNonQueryAsync(cancellationToken);

        const string msgSql = """
            CREATE TABLE IF NOT EXISTS assistant_messages (
              id CHAR(36) PRIMARY KEY,
              conversation_id CHAR(36) NOT NULL,
              role ENUM('user','assistant') NOT NULL,
              content TEXT NOT NULL,
              model VARCHAR(120) NULL,
              executed_tools_json TEXT NULL,
              actions_json TEXT NULL,
              created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              CONSTRAINT fk_ai_msg_conv FOREIGN KEY (conversation_id) REFERENCES assistant_conversations(id) ON DELETE CASCADE,
              INDEX ix_ai_msg_conv_created (conversation_id, created_at)
            ) ENGINE=InnoDB;
            """;
        await using (var cmd = new MySqlCommand(msgSql, connection))
            await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsurePerformanceIndexesAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        var indexes = new (string Table, string Index, string Columns)[]
        {
            ("tickets", "ix_tickets_created_at", "created_at"),
            ("ticket_items", "ix_items_pickup_status", "expected_pickup_at, status"),
            ("payments", "ix_payments_paid_at", "paid_at"),
            ("cash_expenses", "ix_expenses_spent_at", "spent_at"),
            ("operation_history", "ix_history_occurred_at", "occurred_at")
        };

        foreach (var (table, index, columns) in indexes)
        {
            await using var check = new MySqlCommand(
                "SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema=DATABASE() AND table_name=@t AND index_name=@i",
                connection);
            check.Parameters.AddWithValue("@t", table);
            check.Parameters.AddWithValue("@i", index);
            if (Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var alter = new MySqlCommand($"ALTER TABLE `{table}` ADD INDEX `{index}` ({columns})", connection);
                await alter.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }
}
