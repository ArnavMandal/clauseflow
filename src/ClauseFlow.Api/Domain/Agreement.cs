namespace ClauseFlow.Api.Domain;

public enum AgreementStatus
{
    Submitted,
    Analyzed,
}

public class Agreement
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public required string Content { get; set; }
    public AgreementStatus Status { get; set; } = AgreementStatus.Submitted;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AnalyzedAt { get; set; }

    /// <summary>Which analyzer produced the current insights ("rules" or "claude").</summary>
    public string? AnalyzedBy { get; set; }

    /// <summary>Concurrency token mapped to PostgreSQL's xmin system column.</summary>
    public uint Version { get; set; }

    public List<Insight> Insights { get; set; } = [];
}
