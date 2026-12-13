using ClauseFlow.Api.Domain;
using ClauseFlow.Api.Services;

namespace ClauseFlow.Api.Endpoints;

public sealed record CreateAgreementRequest(string? Title, string? Content);

public sealed record ReviewInsightRequest(ReviewDecision? Decision, string? Reviewer, string? Note);

public sealed record AgreementResponse(
    Guid Id,
    string Title,
    AgreementStatus Status,
    int ContentLength,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AnalyzedAt,
    string? AnalyzedBy)
{
    public static AgreementResponse From(Agreement a) =>
        new(a.Id, a.Title, a.Status, a.Content.Length, a.CreatedAt, a.AnalyzedAt, a.AnalyzedBy);
}

public sealed record InsightResponse(
    Guid Id,
    Guid AgreementId,
    InsightCategory Category,
    RiskLevel Risk,
    string Title,
    string Summary,
    string Excerpt,
    string Reasoning,
    string SuggestedAction,
    ReviewStatus ReviewStatus,
    string? ReviewedBy,
    string? ReviewNote,
    DateTimeOffset? ReviewedAt)
{
    public static InsightResponse From(Insight i) =>
        new(i.Id, i.AgreementId, i.Category, i.Risk, i.Title, i.Summary, i.Excerpt, i.Reasoning,
            i.SuggestedAction, i.ReviewStatus, i.ReviewedBy, i.ReviewNote, i.ReviewedAt);
}

/// <summary>
/// The analysis view of an agreement. <c>ReviewRequired</c> is true while any medium- or
/// high-risk insight is still waiting for a human decision.
/// </summary>
public sealed record AnalysisResponse(
    Guid AgreementId,
    string Title,
    AgreementStatus Status,
    string? AnalyzedBy,
    DateTimeOffset? AnalyzedAt,
    bool ReviewRequired,
    IReadOnlyList<InsightResponse> Insights)
{
    public static AnalysisResponse From(Agreement a) =>
        new(a.Id, a.Title, a.Status, a.AnalyzedBy, a.AnalyzedAt,
            a.Insights.Any(i => i.Risk >= RiskLevel.Medium && i.ReviewStatus == ReviewStatus.Pending),
            a.Insights.Select(InsightResponse.From).ToList());
}
