using System.Text.Json;
using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Gère la persistance et la consultation de l'historique des conversations de l'assistant IA.
/// </summary>
public sealed class AssistantHistoryService(DatabaseConnectionFactory database)
{
    private const int MaxListedConversations = 60;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Liste les 60 dernières conversations de l'utilisateur avec un aperçu du dernier message
    public async Task<List<AssistantConversationSummaryDto>> ListConversationsAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT c.id, c.title, c.created_at, c.updated_at,
                   COUNT(m.id) AS msg_count,
                   (SELECT LEFT(m2.content, 90)
                    FROM assistant_messages m2
                    WHERE m2.conversation_id = c.id
                    ORDER BY m2.created_at DESC
                    LIMIT 1) AS last_preview
            FROM assistant_conversations c
            LEFT JOIN assistant_messages m ON m.conversation_id = c.id
            WHERE c.user_id = @uid
            GROUP BY c.id, c.title, c.created_at, c.updated_at
            ORDER BY c.updated_at DESC
            LIMIT @maxLimit
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId.ToString());
        cmd.Parameters.AddWithValue("@maxLimit", MaxListedConversations);

        var result = new List<AssistantConversationSummaryDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            result.Add(new AssistantConversationSummaryDto(
                r.GetGuid(0),
                r.GetString(1),
                r.GetDateTime(2),
                r.GetDateTime(3),
                Convert.ToInt32(r.GetInt64(4)),
                r.IsDBNull(5) ? null : r.GetString(5)));
        }
        return result;
    }

    public async Task<AssistantConversationDetailDto?> GetConversationAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        await using var head = new MySqlCommand(
            "SELECT id, title, created_at, updated_at FROM assistant_conversations WHERE id=@id AND user_id=@uid",
            conn);
        head.Parameters.AddWithValue("@id", conversationId.ToString());
        head.Parameters.AddWithValue("@uid", userId.ToString());

        Guid id;
        string title;
        DateTime createdAt, updatedAt;
        await using (var r = await head.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            id = r.GetGuid(0);
            title = r.GetString(1);
            createdAt = r.GetDateTime(2);
            updatedAt = r.GetDateTime(3);
        }

        var messages = new List<AssistantStoredMessageDto>();
        await using var msgCmd = new MySqlCommand(
            "SELECT id, role, content, model, executed_tools_json, actions_json, created_at FROM assistant_messages WHERE conversation_id=@cid ORDER BY created_at ASC",
            conn);
        msgCmd.Parameters.AddWithValue("@cid", conversationId.ToString());

        await using (var mr = await msgCmd.ExecuteReaderAsync(ct))
        {
            while (await mr.ReadAsync(ct))
            {
                var toolsJson = mr.IsDBNull(4) ? null : mr.GetString(4);
                var actionsJson = mr.IsDBNull(5) ? null : mr.GetString(5);
                var tools = DeserializeList<string>(toolsJson);
                var actions = DeserializeList<AssistantActionDto>(actionsJson);
                messages.Add(new AssistantStoredMessageDto(
                    mr.GetGuid(0),
                    mr.GetString(1),
                    mr.GetString(2),
                    mr.IsDBNull(3) ? null : mr.GetString(3),
                    tools,
                    actions,
                    mr.GetDateTime(6)));
            }
        }

        return new AssistantConversationDetailDto(id, title, createdAt, updatedAt, messages);
    }

    public async Task<bool> DeleteConversationAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        await using var cmd = new MySqlCommand(
            "DELETE FROM assistant_conversations WHERE id=@id AND user_id=@uid",
            conn);
        cmd.Parameters.AddWithValue("@id", conversationId.ToString());
        cmd.Parameters.AddWithValue("@uid", userId.ToString());
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<List<AssistantChatTurnDto>> LoadRecentTurnsAsync(Guid userId, Guid conversationId, int limit, CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        const string sql = """
            SELECT m.role, m.content
            FROM assistant_messages m
            JOIN assistant_conversations c ON c.id = m.conversation_id
            WHERE m.conversation_id = @cid AND c.user_id = @uid
            ORDER BY m.created_at DESC
            LIMIT @lim
            """;
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@cid", conversationId.ToString());
        cmd.Parameters.AddWithValue("@uid", userId.ToString());
        cmd.Parameters.AddWithValue("@lim", Math.Clamp(limit, 1, 20));

        var turns = new List<AssistantChatTurnDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            turns.Add(new AssistantChatTurnDto(r.GetString(0), r.GetString(1)));

        turns.Reverse();
        return turns;
    }

    public async Task<(Guid ConversationId, string Title)> SaveExchangeAsync(
        Guid userId,
        Guid? requestedConversationId,
        string question,
        AssistantChatResponseDto response,
        CancellationToken ct)
    {
        await using var conn = await database.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        Guid conversationId = Guid.Empty;
        string? title = null;

        if (requestedConversationId is { } existingId && existingId != Guid.Empty)
        {
            await using var find = new MySqlCommand(
                "SELECT id, title FROM assistant_conversations WHERE id=@id AND user_id=@uid FOR UPDATE",
                conn, tx);
            find.Parameters.AddWithValue("@id", existingId.ToString());
            find.Parameters.AddWithValue("@uid", userId.ToString());
            await using var r = await find.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                conversationId = r.GetGuid(0);
                title = r.GetString(1);
            }
        }

        if (conversationId == Guid.Empty)
        {
            conversationId = Guid.NewGuid();
            title = BuildConversationTitle(question);
            await using var createConv = new MySqlCommand(
                "INSERT INTO assistant_conversations(id, user_id, title) VALUES(@id, @uid, @title)",
                conn, tx);
            createConv.Parameters.AddWithValue("@id", conversationId.ToString());
            createConv.Parameters.AddWithValue("@uid", userId.ToString());
            createConv.Parameters.AddWithValue("@title", title);
            await createConv.ExecuteNonQueryAsync(ct);
        }

        var now = DateTime.Now;
        await InsertMessageAsync(conn, tx, conversationId, "user", question.Trim(), null, null, null, now, ct);
        await InsertMessageAsync(
            conn,
            tx,
            conversationId,
            "assistant",
            response.Reply,
            response.Model,
            response.ExecutedTools is { Count: > 0 } ? JsonSerializer.Serialize(response.ExecutedTools, JsonOptions) : null,
            response.Actions is { Count: > 0 } ? JsonSerializer.Serialize(response.Actions, JsonOptions) : null,
            now.AddMilliseconds(5),
            ct);

        await using (var touch = new MySqlCommand(
            "UPDATE assistant_conversations SET updated_at = CURRENT_TIMESTAMP(6) WHERE id=@id",
            conn, tx))
        {
            touch.Parameters.AddWithValue("@id", conversationId.ToString());
            await touch.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return (conversationId, title!);
    }

    internal static string BuildConversationTitle(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return "Nouvelle discussion";
        var cleaned = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (cleaned.Length <= 72) return cleaned;
        return cleaned[..69].TrimEnd() + "...";
    }

    private static async Task InsertMessageAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        Guid conversationId,
        string role,
        string content,
        string? model,
        string? toolsJson,
        string? actionsJson,
        DateTime createdAtUtc,
        CancellationToken ct)
    {
        await using var cmd = new MySqlCommand(
            "INSERT INTO assistant_messages(id, conversation_id, role, content, model, executed_tools_json, actions_json, created_at) VALUES(@id, @cid, @role, @content, @model, @tools, @actions, @at)",
            conn, tx);
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        cmd.Parameters.AddWithValue("@cid", conversationId.ToString());
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@content", content);
        cmd.Parameters.AddWithValue("@model", (object?)model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@tools", (object?)toolsJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@actions", (object?)actionsJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@at", createdAtUtc);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? []; }
        catch { return []; }
    }
}

public sealed record AssistantConversationSummaryDto(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MessageCount,
    string? LastPreview);

public sealed record AssistantStoredMessageDto(
    Guid Id,
    string Role,
    string Content,
    string? Model,
    List<string> ExecutedTools,
    List<AssistantActionDto> Actions,
    DateTime CreatedAt);

public sealed record AssistantConversationDetailDto(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<AssistantStoredMessageDto> Messages);
