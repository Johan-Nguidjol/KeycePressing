using MySqlConnector;

namespace Pressing.Lan.Api.Services;

/// <summary>
/// Endpoints avancés pour les statistiques financières et opérationnelles (accès administrateur).
/// </summary>
public static class AdvancedOperationsEndpoints
{
    public static void MapAdvancedOperationsEndpoints(this WebApplication app)
    {
        // Statistiques journalières des encaissements et dépenses sur une période donnée
        app.MapGet("/api/stats", async (int? days, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(403);

            var span = Math.Clamp(days ?? 7, 1, 365);
            var startDate = DateTime.Today.AddDays(-(span - 1));

            await using var connection = await database.OpenAsync(ct);

            var dailyCollected = new Dictionary<DateTime, decimal>();
            await using (var cmd = new MySqlCommand(
                "SELECT DATE(paid_at) AS d, COALESCE(SUM(amount),0) FROM payments WHERE paid_at>=@start GROUP BY DATE(paid_at)",
                connection))
            {
                cmd.Parameters.AddWithValue("@start", startDate);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    dailyCollected[reader.GetDateTime(0).Date] = reader.GetDecimal(1);
            }

            var dailyExpenses = new Dictionary<DateTime, decimal>();
            await using (var cmd = new MySqlCommand(
                "SELECT DATE(spent_at) AS d, COALESCE(SUM(amount),0) FROM cash_expenses WHERE spent_at>=@start GROUP BY DATE(spent_at)",
                connection))
            {
                cmd.Parameters.AddWithValue("@start", startDate);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    dailyExpenses[reader.GetDateTime(0).Date] = reader.GetDecimal(1);
            }

            var dailySeries = new List<DailyStatsPoint>();
            for (var i = 0; i < span; i++)
            {
                var d = startDate.AddDays(i);
                dailySeries.Add(new(
                    d,
                    dailyCollected.GetValueOrDefault(d, 0m),
                    dailyExpenses.GetValueOrDefault(d, 0m)));
            }

            var paymentMethods = new List<PaymentMethodStat>();
            await using (var cmd = new MySqlCommand(
                "SELECT method, COALESCE(SUM(amount),0), COUNT(*) FROM payments WHERE paid_at>=@start GROUP BY method ORDER BY SUM(amount) DESC",
                connection))
            {
                cmd.Parameters.AddWithValue("@start", startDate);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    paymentMethods.Add(new(reader.GetString(0), reader.GetDecimal(1), reader.GetInt64(2)));
            }

            var topClients = new List<TopClientStat>();
            await using (var cmd = new MySqlCommand("""
                SELECT CONCAT(c.first_name,' ',c.last_name) AS name, COUNT(DISTINCT t.id) AS ticket_count,
                       COALESCE(SUM(i.quantity*i.unit_price),0) AS total_billed
                FROM clients c
                JOIN tickets t ON t.client_id=c.id
                JOIN ticket_items i ON i.ticket_id=t.id
                WHERE t.created_at>=@start
                GROUP BY c.id, c.first_name, c.last_name
                ORDER BY total_billed DESC
                LIMIT 5
                """, connection))
            {
                cmd.Parameters.AddWithValue("@start", startDate);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    topClients.Add(new(reader.GetString(0), reader.GetInt64(1), reader.GetDecimal(2)));
            }

            decimal outstandingTotal;
            await using (var cmd = new MySqlCommand("""
                SELECT COALESCE(SUM(balance),0) FROM (
                    SELECT GREATEST(0, GREATEST(0, COALESCE(SUM(i.quantity*i.unit_price),0)
                           + CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END - t.discount_amount)
                           - t.credit_used
                           - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0)) AS balance
                    FROM tickets t
                    LEFT JOIN ticket_items i ON i.ticket_id=t.id
                    GROUP BY t.id, t.is_express, t.express_surcharge, t.discount_amount, t.credit_used
                    HAVING balance>0
                ) q
                """, connection))
            {
                outstandingTotal = Convert.ToDecimal(await cmd.ExecuteScalarAsync(ct));
            }

            return Results.Ok(new StatsSummaryDto(
                span,
                dailySeries.Sum(x => x.Collected),
                dailySeries.Sum(x => x.Expenses),
                outstandingTotal,
                dailySeries,
                paymentMethods,
                topClients));
        });

        app.MapDelete("/api/expenses/{id:guid}", async (Guid id, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(403);

            await using var connection = await database.OpenAsync(ct);
            await using var cmd = new MySqlCommand("DELETE FROM cash_expenses WHERE id=@id", connection);
            cmd.Parameters.AddWithValue("@id", id.ToString());
            return await cmd.ExecuteNonQueryAsync(ct) == 0 ? Results.NotFound() : Results.NoContent();
        });

        app.MapDelete("/api/tickets/{id:guid}", async (Guid id, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();
            if (!user.IsAdmin) return Results.StatusCode(403);

            await using var connection = await database.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            try
            {
                await using var checkCmd = new MySqlCommand("""
                    SELECT ticket_number,
                           (SELECT COUNT(*) FROM payments WHERE ticket_id=@id),
                           (SELECT COUNT(*) FROM ticket_items WHERE ticket_id=@id AND status='PickedUp')
                    FROM tickets WHERE id=@id FOR UPDATE
                    """, connection, transaction);
                checkCmd.Parameters.AddWithValue("@id", id.ToString());

                string ticketNumber;
                int paymentCount, pickedUpCount;
                await using (var reader = await checkCmd.ExecuteReaderAsync(ct))
                {
                    if (!await reader.ReadAsync(ct)) { await transaction.RollbackAsync(ct); return Results.NotFound(); }
                    ticketNumber = reader.GetString(0);
                    paymentCount = reader.GetInt32(1);
                    pickedUpCount = reader.GetInt32(2);
                }

                if (paymentCount > 0)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new { message = $"Le ticket {ticketNumber} possède déjà des paiements enregistrés et ne peut pas être supprimé." });
                }
                if (pickedUpCount > 0)
                {
                    await transaction.RollbackAsync(ct);
                    return Results.Conflict(new { message = $"Le ticket {ticketNumber} contient des articles déjà retirés." });
                }

                await using (var detachPickup = new MySqlCommand("UPDATE pickup_requests SET ticket_id=NULL, status='PickedUpByCourier' WHERE ticket_id=@id", connection, transaction))
                {
                    detachPickup.Parameters.AddWithValue("@id", id.ToString());
                    await detachPickup.ExecuteNonQueryAsync(ct);
                }

                await using (var delHistory = new MySqlCommand("DELETE FROM operation_history WHERE ticket_id=@id", connection, transaction))
                {
                    delHistory.Parameters.AddWithValue("@id", id.ToString());
                    await delHistory.ExecuteNonQueryAsync(ct);
                }

                await using (var delItems = new MySqlCommand("DELETE FROM ticket_items WHERE ticket_id=@id", connection, transaction))
                {
                    delItems.Parameters.AddWithValue("@id", id.ToString());
                    await delItems.ExecuteNonQueryAsync(ct);
                }

                await using (var delTicket = new MySqlCommand("DELETE FROM tickets WHERE id=@id", connection, transaction))
                {
                    delTicket.Parameters.AddWithValue("@id", id.ToString());
                    await delTicket.ExecuteNonQueryAsync(ct);
                }

                await using (var logCancel = new MySqlCommand(
                    "INSERT INTO operation_history(user_id,operation_type,details) VALUES(@user,'TicketCancelled',JSON_OBJECT('ticketNumber',@num))",
                    connection, transaction))
                {
                    logCancel.Parameters.AddWithValue("@user", user.Id.ToString());
                    logCancel.Parameters.AddWithValue("@num", ticketNumber);
                    await logCancel.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
                return Results.NoContent();
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });

        app.MapPut("/api/tickets/{id:guid}/mark-picked-up", async (Guid id, bool? force, HttpContext context, SessionService sessions, DatabaseConnectionFactory database, CancellationToken ct) =>
        {
            var user = sessions.GetSession(context);
            if (user is null) return Results.Unauthorized();

            await using var connection = await database.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);

            await using var balCmd = new MySqlCommand("""
                SELECT t.ticket_number,
                       GREATEST(0, GREATEST(0, COALESCE((SELECT SUM(i.quantity*i.unit_price) FROM ticket_items i WHERE i.ticket_id=t.id),0)
                       + CASE WHEN t.is_express=1 THEN t.express_surcharge ELSE 0 END - t.discount_amount)
                       - t.credit_used
                       - COALESCE((SELECT SUM(p.amount) FROM payments p WHERE p.ticket_id=t.id),0))
                FROM tickets t WHERE t.id=@id FOR UPDATE
                """, connection, transaction);
            balCmd.Parameters.AddWithValue("@id", id.ToString());

            string ticketNumber;
            decimal balance;
            await using (var reader = await balCmd.ExecuteReaderAsync(ct))
            {
                if (!await reader.ReadAsync(ct)) { await transaction.RollbackAsync(ct); return Results.NotFound(); }
                ticketNumber = reader.GetString(0);
                balance = reader.GetDecimal(1);
            }

            if (balance > 0 && force != true)
            {
                await transaction.RollbackAsync(ct);
                return Results.Conflict(new
                {
                    requiresPayment = true,
                    balance,
                    message = $"Le ticket {ticketNumber} a encore un solde impayé de {balance:N0} FCFA."
                });
            }

            var toUpdate = new List<(Guid ItemId, string OldStatus)>();
            await using (var listCmd = new MySqlCommand(
                "SELECT id,status FROM ticket_items WHERE ticket_id=@ticket AND status<>'PickedUp' FOR UPDATE",
                connection, transaction))
            {
                listCmd.Parameters.AddWithValue("@ticket", id.ToString());
                await using var reader = await listCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) toUpdate.Add((reader.GetGuid(0), reader.GetString(1)));
            }

            if (toUpdate.Count > 0)
            {
                await using var upd = new MySqlCommand(
                    "UPDATE ticket_items SET status='PickedUp', picked_up_at=NOW(6) WHERE ticket_id=@ticket AND status<>'PickedUp'",
                    connection, transaction);
                upd.Parameters.AddWithValue("@ticket", id.ToString());
                await upd.ExecuteNonQueryAsync(ct);

                foreach (var (itemId, oldStatus) in toUpdate)
                {
                    await using var history = new MySqlCommand(
                        "INSERT INTO operation_history(ticket_id,item_id,user_id,operation_type,details) VALUES(@ticket,@item,@user,'StatusChanged',JSON_OBJECT('from',@from,'to','PickedUp'))",
                        connection, transaction);
                    history.Parameters.AddWithValue("@ticket", id.ToString());
                    history.Parameters.AddWithValue("@item", itemId.ToString());
                    history.Parameters.AddWithValue("@user", user.Id.ToString());
                    history.Parameters.AddWithValue("@from", oldStatus);
                    await history.ExecuteNonQueryAsync(ct);
                }
            }

            await transaction.CommitAsync(ct);
            return Results.Ok(new { updatedCount = toUpdate.Count, balanceRemaining = balance });
        });
    }
}

public sealed record DailyStatsPoint(DateTime Date, decimal Collected, decimal Expenses);
public sealed record PaymentMethodStat(string Method, decimal Amount, long Count);
public sealed record TopClientStat(string ClientName, long TicketCount, decimal TotalBilled);
public sealed record StatsSummaryDto(int Days, decimal TotalCollected, decimal TotalExpenses, decimal OutstandingTotal, List<DailyStatsPoint> DailySeries, List<PaymentMethodStat> PaymentMethods, List<TopClientStat> TopClients);
