namespace AutoPro.Domain.Common;

/// <summary>Immutable record of a security- or business-relevant action.</summary>
public sealed class AuditEntry
{
    public long Id { get; private set; }
    public string Actor { get; private set; } = string.Empty;
    public string Action { get; private set; } = string.Empty;
    public string EntityName { get; private set; } = string.Empty;
    public string? EntityId { get; private set; }
    public string? Details { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }

    private AuditEntry() { }

    public AuditEntry(
        string actor,
        string action,
        string entityName,
        string? entityId = null,
        string? details = null)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Actor is required.", nameof(actor));
        if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Action is required.", nameof(action));
        if (string.IsNullOrWhiteSpace(entityName)) throw new ArgumentException("Entity name is required.", nameof(entityName));

        Actor = actor.Trim();
        Action = action.Trim();
        EntityName = entityName.Trim();
        EntityId = entityId;
        Details = details;
        OccurredAtUtc = DateTime.UtcNow;
    }
}
