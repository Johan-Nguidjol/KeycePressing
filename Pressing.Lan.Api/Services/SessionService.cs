using System.Collections.Concurrent;
using System.Security.Cryptography;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

public sealed class SessionService(DatabaseConnectionFactory database)
{
    private readonly ConcurrentDictionary<string, StaffSession> _sessions = new();

    public async Task<bool> AdminSelectionAvailableAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("SELECT NOT EXISTS(SELECT 1 FROM app_users WHERE role='admin' AND is_active=1)", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
    }

    public async Task RegisterEmployeeAsync(string email, string fullName, string password, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await InsertUserAsync(connection, null, email, fullName, password, "employee", ct);
    }

    public async Task<StaffSession?> ClaimFirstAdminAsync(HttpContext context, CancellationToken ct)
    {
        var current = GetSession(context);
        if (current is null) return null;
        await using var connection = await database.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var state = new MySqlCommand("SELECT id FROM installation_state WHERE id=1 FOR UPDATE", connection, transaction);
        if (await state.ExecuteScalarAsync(ct) is null)
            throw new InvalidOperationException("Exécute le script 002_installation_state.sql dans la base MariaDB.");
        await using var admins = new MySqlCommand("SELECT COUNT(*) FROM app_users WHERE role='admin' AND is_active=1", connection, transaction);
        if (Convert.ToInt32(await admins.ExecuteScalarAsync(ct)) > 0)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        await using var promote = new MySqlCommand("UPDATE app_users SET role='admin' WHERE id=@id AND is_active=1", connection, transaction);
        promote.Parameters.AddWithValue("@id", current.Id.ToString());
        if (await promote.ExecuteNonQueryAsync(ct) == 0)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        await using var configured = new MySqlCommand("UPDATE installation_state SET is_configured=TRUE WHERE id=1", connection, transaction);
        await configured.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        var elevated = current with { IsAdmin = true };
        var header = context.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) _sessions[header[7..].Trim()] = elevated;
        return elevated;
    }

    public async Task<StaffSession?> LoginAsync(string email, string password, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("SELECT id,email,full_name,password_hash,role FROM app_users WHERE email=@email AND is_active=1 LIMIT 1", connection);
        command.Parameters.AddWithValue("@email", email.Trim());
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || !VerifyPassword(password, reader.GetString(3))) return null;
        var session = new StaffSession(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(4) == "admin");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        _sessions[token] = session with { Token = token, ExpiresAt = DateTimeOffset.UtcNow.AddHours(12) };
        return _sessions[token];
    }

    public StaffSession? GetSession(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        return _sessions.TryGetValue(token, out var session) && session.ExpiresAt > DateTimeOffset.UtcNow ? session : null;
    }

    public async Task CreateEmployeeAsync(string email, string name, string password, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await InsertUserAsync(connection, null, email, name, password, "employee", ct);
    }

    private static async Task InsertUserAsync(MySqlConnection connection, MySqlTransaction? transaction, string email, string name, string password, string role, CancellationToken ct)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32);
        var encoded = Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
        await using var command = new MySqlCommand("INSERT INTO app_users(id,email,full_name,password_hash,role) VALUES(@id,@email,@name,@hash,@role)", connection, transaction);
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("@email", email.Trim());
        command.Parameters.AddWithValue("@name", name.Trim());
        command.Parameters.AddWithValue("@hash", encoded);
        command.Parameters.AddWithValue("@role", role);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static bool VerifyPassword(string password, string encoded)
    {
        try
        {
            var parts = encoded.Split(':', 2);
            var expected = Convert.FromBase64String(parts[1]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[0]), 210_000, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException) { return false; }
    }
}

public sealed record StaffSession(Guid Id, string Email, string FullName, bool IsAdmin, string Token = "", DateTimeOffset ExpiresAt = default);
