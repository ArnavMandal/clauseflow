namespace ClauseFlow.Api.Domain;

public enum InsightCategory
{
    AutoRenewal,
    Payment,
    Termination,
    Deadline,
    Liability,
}

public enum RiskLevel
{
    Low,
    Medium,
    High,
}

public enum ReviewStatus
{
    Pending,
    Approved,
    Rejected,
}

public class Insight
{
    public Guid Id { get; set; }
    public Guid AgreementId { get; set; }
    public Agreement? Agreement { get; set; }

    public InsightCategory Category { get; set; }
    public RiskLevel Risk { get; set; }
    public required string Title { get; set; }
    public required string Summary { get; set; }

    /// <summary>Verbatim text from the agreement that supports this insight.</summary>
    public required string Excerpt { get; set; }

    /// <summary>Why the analyzer assigned this risk level.</summary>
    public required string Reasoning { get; set; }

    public required string SuggestedAction { get; set; }

    public ReviewStatus ReviewStatus { get; set; } = ReviewStatus.Pending;
    public string? ReviewedBy { get; set; }
    public string? ReviewNote { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    /// <summary>Concurrency token mapped to PostgreSQL's xmin system column.</summary>
    public uint Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
