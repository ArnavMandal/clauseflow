using ClauseFlow.Api.Domain;

namespace ClauseFlow.Api.Analysis;

/// <summary>An insight produced by an analyzer, before it is persisted.</summary>
public sealed record InsightDraft(
    InsightCategory Category,
    RiskLevel Risk,
    string Title,
    string Summary,
    string Excerpt,
    string Reasoning,
    string SuggestedAction);

public interface IAgreementAnalyzer
{
    /// <summary>Short identifier stored with the results, e.g. "rules" or "claude".</summary>
    string Name { get; }

    Task<IReadOnlyList<InsightDraft>> AnalyzeAsync(string agreementText, CancellationToken cancellationToken);
}

/// <summary>The analyzer could not produce a result (upstream error, refusal, malformed output).</summary>
public sealed class AnalysisFailedException(string message, Exception? inner = null) : Exception(message, inner);
