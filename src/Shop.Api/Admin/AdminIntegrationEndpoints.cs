using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Shop.Api.Sync;

namespace Shop.Api.Admin;

public record OutboxMessageDto(
    int Id, string Type, string Key, string Status, int Attempts, string? LastError,
    DateTime CreatedAt, DateTime NextAttemptAt, DateTime? SentAt);

public record InboundWebhookDto(int Id, string EventId, string Type, string Status, string? Error, string Payload, DateTime ReceivedAt);

public record IntegrationLog(IReadOnlyList<OutboxMessageDto> Outbox, IReadOnlyList<InboundWebhookDto> Inbound);

/// <summary>The integration log: messages to the ERP and webhooks from the ERP and courier, newest first.</summary>
public static class AdminIntegrationEndpoints
{
    // ponytail: the latest 100 of each, no paging or filters; enough to watch a demo and spot failures.
    const int Latest = 100;

    public static void MapAdminIntegration(this RouteGroupBuilder admin)
    {
        admin.MapGet("/integration", async (ShopDbContext db) =>
        {
            var outbox = await db.OutboxMessages.AsNoTracking().OrderByDescending(m => m.Id).Take(Latest).ToListAsync();
            var inbound = await db.InboundWebhooks.AsNoTracking().OrderByDescending(w => w.Id).Take(Latest).ToListAsync();
            return new IntegrationLog(
                outbox.Select(m => new OutboxMessageDto(
                    m.Id, m.Type, m.Key, m.Status.ToString(), m.Attempts, m.LastError, AdminEndpoints.Utc(m.CreatedAt),
                    AdminEndpoints.Utc(m.NextAttemptAt), m.SentAt is { } sent ? AdminEndpoints.Utc(sent) : null)).ToList(),
                inbound.Select(w => new InboundWebhookDto(
                    w.Id, w.EventId, w.Type, w.Status.ToString(), w.Error, w.Payload, AdminEndpoints.Utc(w.ReceivedAt))).ToList());
        });

        // A message that used up its attempts goes back in the queue for the next worker round.
        admin.MapPost("/integration/outbox/{id:int}/retry", async (int id, ShopDbContext db) =>
        {
            var requeued = await db.OutboxMessages.Where(m => m.Id == id && m.Status == OutboxStatus.Failed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, OutboxStatus.Pending)
                    .SetProperty(m => m.Attempts, 0)
                    .SetProperty(m => m.NextAttemptAt, DateTime.UtcNow));
            if (requeued == 1) return Results.NoContent();
            return await db.OutboxMessages.AnyAsync(m => m.Id == id)
                ? Results.Problem("Only a failed message can be retried.", statusCode: StatusCodes.Status409Conflict)
                : Results.NotFound();
        });
    }
}
