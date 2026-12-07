namespace Shop.Api.Sync;

public enum OutboxStatus { Pending, Sent, Failed }

/// <summary>
/// A message for the ERP, written in the same transaction as the change it reports (an order becoming Paid),
/// so the message exists if and only if the change committed. ErpOutbox delivers it.
/// </summary>
public class OutboxMessage
{
    public int Id { get; set; }
    public required string Type { get; set; }

    // What the message is about, for people reading the integration log: the order number.
    public required string Key { get; set; }
    public required string Payload { get; set; }
    public OutboxStatus Status { get; set; }

    // Failed delivery rounds so far; each round already includes the HTTP client's own quick retries.
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
}

public enum InboundStatus { Processed, Rejected }

/// <summary>A webhook from the ERP or courier. The unique EventId makes processing idempotent; the rows are the integration log.</summary>
public class InboundWebhook
{
    public int Id { get; set; }
    public required string EventId { get; set; }
    public required string Type { get; set; }
    public required string Payload { get; set; }
    public InboundStatus Status { get; set; }
    public string? Error { get; set; }
    public DateTime ReceivedAt { get; set; }
}
