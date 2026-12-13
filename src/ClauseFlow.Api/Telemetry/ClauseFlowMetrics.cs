using System.Diagnostics.Metrics;
using ClauseFlow.Api.Domain;

namespace ClauseFlow.Api.Telemetry;

/// <summary>Custom metrics, exported to Application Insights through OpenTelemetry.</summary>
public sealed class ClauseFlowMetrics
{
    public const string MeterName = "ClauseFlow";

    private readonly Histogram<double> _analysisDuration;
    private readonly Counter<long> _insights;
    private readonly Counter<long> _reviews;
    private readonly Counter<long> _rejectedExcerpts;

    public ClauseFlowMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _analysisDuration = meter.CreateHistogram<double>("clauseflow.analysis.duration", "ms",
            "Time spent analyzing one agreement.");
        _insights = meter.CreateCounter<long>("clauseflow.insights.generated", description: "Insights produced by analysis.");
        _reviews = meter.CreateCounter<long>("clauseflow.reviews", description: "Human review decisions.");
        _rejectedExcerpts = meter.CreateCounter<long>("clauseflow.excerpts.rejected",
            description: "LLM insights dropped because their excerpt was not found in the agreement.");
    }

    public void RecordAnalysis(string analyzer, string outcome, TimeSpan elapsed) =>
        _analysisDuration.Record(elapsed.TotalMilliseconds,
            new KeyValuePair<string, object?>("analyzer", analyzer),
            new KeyValuePair<string, object?>("outcome", outcome));

    public void RecordInsight(InsightCategory category, RiskLevel risk) =>
        _insights.Add(1,
            new KeyValuePair<string, object?>("category", category.ToString()),
            new KeyValuePair<string, object?>("risk", risk.ToString()));

    public void RecordReview(ReviewStatus decision) =>
        _reviews.Add(1, new KeyValuePair<string, object?>("decision", decision.ToString()));

    public void RecordRejectedExcerpts(int count) => _rejectedExcerpts.Add(count);
}
