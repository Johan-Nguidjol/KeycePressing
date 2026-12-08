using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Gère l'authentification, les sessions (cache mémoire + base de données) et la protection anti-bruteforce.
/// </summary>
public sealed class SessionService(DatabaseConnectionFactory database, ILogger<SessionService> logger)
{
    public const string HttpContextItemKey = "Pressing.StaffSession";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan BruteForceWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
    private const int MaxFailedLoginAttempts = 5;

    private readonly ConcurrentDictionary<string, StaffSession> _sessionsByHash = new();
    private readonly ConcurrentDictionary<string, FailedLoginState> _failedLogins = new();

    // Indique s'il n'existe encore aucun administrateur actif
    public async Task<bool> AdminSelectionAvailableAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("SELECT NOT EXISTS(SELECT 1 FROM app_users WHERE role='admin' AND is_active=1)", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
    }

    public async Task<bool> IsPublicRegistrationAllowedAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        const string sql = """
            SELECT (
                NOT EXISTS(SELECT 1 FROM app_users WHERE role='admin' AND is_active=1)
                AND COALESCE((SELECT is_configured FROM installation_state WHERE id=1), FALSE) = FALSE
            )
            """;
        await using var command = new MySqlCommand(sql, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
    }

    public async Task RegisterEmployeeAsync(string email, string fullName, string password, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await InsertUserAsync(connection, null, email, fullName, password, "employee", ct);
    }

    // Désigne l'utilisateur courant comme premier administrateur si aucun admin n'existe encore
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
        var token = ExtractBearerToken(context);
        if (token is not null)
        {
            var tokenHash = HashToken(token);
            _sessionsByHash[tokenHash] = elevated;
            context.Items[HttpContextItemKey] = elevated;
        }
        logger.LogInformation("Premier administrateur désigné : {UserId}", current.Id);
        return elevated;
    }

    // Vérifie si l'IP/email est temporairement bloqué après trop d'échecs de connexion
    public bool IsLoginBlocked(string? clientIp, string email, out TimeSpan retryAfter)
    {
        var key = BuildAttemptKey(clientIp, email);
        var now = DateTimeOffset.UtcNow;
        if (_failedLogins.TryGetValue(key, out var state))
        {
            if (state.LockedUntil > now)
            {
                retryAfter = state.LockedUntil - now;
                return true;
            }
            if (now - state.WindowStart > BruteForceWindow)
            {
                _failedLogins.TryRemove(key, out _);
            }
        }
        retryAfter = TimeSpan.Zero;
        return false;
    }

    // Authentifie un utilisateur, génère un jeton Bearer et enregistre la session en base
    public async Task<StaffSession?> LoginAsync(string email, string password, string? clientIp, CancellationToken ct)
    {
        var normalizedEmail = email.Trim();
        var attemptKey = BuildAttemptKey(clientIp, normalizedEmail);

        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("SELECT id,email,full_name,password_hash,role FROM app_users WHERE email=@email AND is_active=1 LIMIT 1", connection);
        command.Parameters.AddWithValue("@email", normalizedEmail);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct) || !VerifyPassword(password, reader.GetString(3)))
        {
            RecordFailedLogin(attemptKey, normalizedEmail, clientIp);
            return null;
        }

        var userId = reader.GetGuid(0);
        var userEmail = reader.GetString(1);
        var fullName = reader.GetString(2);
        var isAdmin = reader.GetString(4) == "admin";
        await reader.CloseAsync();

        _failedLogins.TryRemove(attemptKey, out _);

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var tokenHash = HashToken(token);
        var expiresAt = DateTimeOffset.UtcNow.Add(SessionLifetime);

        await using var insert = new MySqlCommand("INSERT INTO app_sessions(token_hash,user_id,expires_at) VALUES(@hash,@user,@expires)", connection);
        insert.Parameters.AddWithValue("@hash", tokenHash);
        insert.Parameters.AddWithValue("@user", userId.ToString());
        insert.Parameters.AddWithValue("@expires", expiresAt.UtcDateTime);
        await insert.ExecuteNonQueryAsync(ct);

        var session = new StaffSession(userId, userEmail, fullName, isAdmin, token, expiresAt);
        _sessionsByHash[tokenHash] = session;
        return session;
    }

    // Résout la session à partir du header Authorization (cache mémoire puis base de données)
    public async Task ResolveAsync(HttpContext context, CancellationToken ct)
    {
        var token = ExtractBearerToken(context);
        if (token is null) return;

        var tokenHash = HashToken(token);
        var now = DateTimeOffset.UtcNow;

        if (_sessionsByHash.TryGetValue(tokenHash, out var cached))
        {
            if (cached.ExpiresAt > now)
            {
                context.Items[HttpContextItemKey] = cached;
                return;
            }
            _sessionsByHash.TryRemove(tokenHash, out _);
        }

        try
        {
            await using var connection = await database.OpenAsync(ct);
            const string sql = """
                SELECT u.id, u.email, u.full_name, u.role, s.expires_at
                FROM app_sessions s
                JOIN app_users u ON u.id = s.user_id
                WHERE s.token_hash = @hash
                  AND s.expires_at > UTC_TIMESTAMP(6)
                  AND u.is_active = 1
                LIMIT 1
                """;
            await using var command = new MySqlCommand(sql, connection);
            command.Parameters.AddWithValue("@hash", tokenHash);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return;

            var expiresAt = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc));
            var session = new StaffSession(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3) == "admin",
                token,
                expiresAt);
            _sessionsByHash[tokenHash] = session;
            context.Items[HttpContextItemKey] = session;
        }
        catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
        {
            // Laisse les endpoints gérer l'indisponibilité MariaDB si nécessaire.
            logger.LogWarning(ex, "Impossible de résoudre la session depuis MariaDB.");
        }
    }

    public StaffSession? GetSession(HttpContext context)
    {
        if (context.Items.TryGetValue(HttpContextItemKey, out var value)
            && value is StaffSession session
            && session.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return session;
        }
        return null;
    }

    public async Task LogoutAsync(HttpContext context, CancellationToken ct)
    {
        var token = ExtractBearerToken(context);
        if (token is null) return;
        var tokenHash = HashToken(token);
        _sessionsByHash.TryRemove(tokenHash, out _);
        context.Items.Remove(HttpContextItemKey);

        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("DELETE FROM app_sessions WHERE token_hash=@hash", connection);
        command.Parameters.AddWithValue("@hash", tokenHash);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task RevokeUserSessionsAsync(Guid userId, CancellationToken ct)
    {
        foreach (var entry in _sessionsByHash)
        {
            if (entry.Value.Id == userId)
            {
                _sessionsByHash.TryRemove(entry.Key, out _);
            }
        }

        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("DELETE FROM app_sessions WHERE user_id=@user", connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task CreateEmployeeAsync(string email, string name, string password, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await InsertUserAsync(connection, null, email, name, password, "employee", ct);
    }

    public async Task<bool> ResetEmployeePasswordAsync(Guid employeeId, string newPassword, CancellationToken ct)
    {
        var encoded = HashPassword(newPassword);
        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("UPDATE app_users SET password_hash=@hash WHERE id=@id AND role='employee'", connection);
        command.Parameters.AddWithValue("@hash", encoded);
        command.Parameters.AddWithValue("@id", employeeId.ToString());
        var updated = await command.ExecuteNonQueryAsync(ct) > 0;
        if (updated)
        {
            await RevokeUserSessionsAsync(employeeId, ct);
            logger.LogInformation("Mot de passe réinitialisé par l’administrateur pour l’employé {EmployeeId}.", employeeId);
        }
        return updated;
    }

    public async Task<bool> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var read = new MySqlCommand("SELECT password_hash FROM app_users WHERE id=@id AND is_active=1 LIMIT 1", connection);
        read.Parameters.AddWithValue("@id", userId.ToString());
        var existingHash = Convert.ToString(await read.ExecuteScalarAsync(ct));
        if (string.IsNullOrWhiteSpace(existingHash) || !VerifyPassword(currentPassword, existingHash))
        {
            return false;
        }

        var encoded = HashPassword(newPassword);
        await using var update = new MySqlCommand("UPDATE app_users SET password_hash=@hash WHERE id=@id", connection);
        update.Parameters.AddWithValue("@hash", encoded);
        update.Parameters.AddWithValue("@id", userId.ToString());
        await update.ExecuteNonQueryAsync(ct);
        return true;
    }

    public async Task PurgeExpiredSessionsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in _sessionsByHash)
        {
            if (entry.Value.ExpiresAt <= now)
            {
                _sessionsByHash.TryRemove(entry.Key, out _);
            }
        }

        foreach (var entry in _failedLogins)
        {
            if (entry.Value.LockedUntil <= now && now - entry.Value.WindowStart > BruteForceWindow)
            {
                _failedLogins.TryRemove(entry.Key, out _);
            }
        }

        await using var connection = await database.OpenAsync(ct);
        await using var command = new MySqlCommand("DELETE FROM app_sessions WHERE expires_at <= UTC_TIMESTAMP(6)", connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal void RecordFailedLogin(string key, string email, string? clientIp)
    {
        var now = DateTimeOffset.UtcNow;
        var updated = _failedLogins.AddOrUpdate(
            key,
            _ => new FailedLoginState(1, now, DateTimeOffset.MinValue),
            (_, existing) =>
            {
                if (now - existing.WindowStart > BruteForceWindow)
                {
                    return new FailedLoginState(1, now, DateTimeOffset.MinValue);
                }
                var count = existing.Count + 1;
                var lockedUntil = count >= MaxFailedLoginAttempts ? now.Add(LockoutDuration) : DateTimeOffset.MinValue;
                return new FailedLoginState(count, existing.WindowStart, lockedUntil);
            });

        if (updated.LockedUntil > now)
        {
            logger.LogWarning("Compte/IP temporairement bloqué après {Attempts} échecs de connexion ({ClientIp}, {Email}).", updated.Count, clientIp ?? "unknown", email);
        }
    }

    internal static string BuildAttemptKey(string? clientIp, string email) =>
        (clientIp ?? "unknown") + "|" + email.Trim().ToUpperInvariant();

    private static string? ExtractBearerToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }

    internal static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }

    private static async Task InsertUserAsync(MySqlConnection connection, MySqlTransaction? transaction, string email, string name, string password, string role, CancellationToken ct)
    {
        var encoded = HashPassword(password);
        await using var command = new MySqlCommand("INSERT INTO app_users(id,email,full_name,password_hash,role) VALUES(@id,@email,@name,@hash,@role)", connection, transaction);
        command.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("@email", email.Trim());
        command.Parameters.AddWithValue("@name", name.Trim());
        command.Parameters.AddWithValue("@hash", encoded);
        command.Parameters.AddWithValue("@role", role);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
    }

    internal static bool VerifyPassword(string password, string encoded)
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

    private sealed record FailedLoginState(int Count, DateTimeOffset WindowStart, DateTimeOffset LockedUntil);
}

public sealed class SessionCleanupWorker(SessionService sessions, ILogger<SessionCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
                await sessions.PurgeExpiredSessionsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Nettoyage périodique des sessions expirées impossible."); }
        }
    }
}

public sealed record StaffSession(Guid Id, string Email, string FullName, bool IsAdmin, string Token = "", DateTimeOffset ExpiresAt = default);
