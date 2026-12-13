using System.Diagnostics;
using ClauseFlow.Api.Analysis;
using ClauseFlow.Api.Data;
using ClauseFlow.Api.Domain;
using ClauseFlow.Api.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace ClauseFlow.Api.Services;

public enum ReviewDecision
{
    Approved,
    Rejected,
}

public sealed class AgreementService(
    ClauseFlowDbContext db,
    IAgreementAnalyzer analyzer,
    ClauseFlowMetrics metrics,
    TimeProvider clock,
    ILogger<AgreementService> logger)
{
    public const int MaxContentLength = 200_000;

    public async Task<Agreement> CreateAsync(string? title, string? content, CancellationToken ct)
    {
        title = title?.Trim();
        content = content?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 200)
        {
            throw new RequestValidationException("Title is required and must be at most 200 characters.");
        }

        if (string.IsNullOrEmpty(content))
        {
            throw new RequestValidationException("Agreement content is required.");
        }

        if (content.Length > MaxContentLength)
        {
            throw new RequestValidationException($"Agreement content must be at most {MaxContentLength} characters.");
        }

        var agreement = new Agreement
        {
            Id = Guid.CreateVersion7(),
            Title = title,
            Content = content,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Agreements.Add(agreement);
        await db.SaveChangesAsync(ct);
        return agreement;
    }

    public async Task<Agreement> GetAsync(Guid id, CancellationToken ct) =>
        await db.Agreements.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct)
        ?? throw new NotFoundException($"Agreement {id} was not found.");

    public async Task<Agreement> GetWithInsightsAsync(Guid id, CancellationToken ct) =>
        await db.Agreements.AsNoTracking()
            .Include(a => a.Insights.OrderBy(i => i.CreatedAt).ThenBy(i => i.Id))
            .FirstOrDefaultAsync(a => a.Id == id, ct)
        ?? throw new NotFoundException($"Agreement {id} was not found.");

    /// <summary>
    /// Runs the configured analyzer and replaces the agreement's insights. Re-analysis is refused
    /// once a human has reviewed any insight, so review decisions are never silently discarded.
    /// </summary>
    public async Task<Agreement> AnalyzeAsync(Guid id, CancellationToken ct)
    {
        var agreement = await db.Agreements.Include(a => a.Insights).FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new NotFoundException($"Agreement {id} was not found.");

        if (agreement.Insights.Any(i => i.ReviewStatus != ReviewStatus.Pending))
        {
            throw new ConflictException("This agreement has reviewed insights and cannot be re-analyzed.");
        }

        var stopwatch = Stopwatch.StartNew();
        IReadOnlyList<InsightDraft> drafts;
        try
        {
            drafts = await analyzer.AnalyzeAsync(agreement.Content, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            metrics.RecordAnalysis(analyzer.Name, "failure", stopwatch.Elapsed);
            throw ex as AnalysisFailedException ?? new AnalysisFailedException("Agreement analysis failed.", ex);
        }

        metrics.RecordAnalysis(analyzer.Name, "success", stopwatch.Elapsed);

        var now = clock.GetUtcNow();
        db.Insights.RemoveRange(agreement.Insights);
        agreement.Insights.Clear();
        foreach (var d in drafts)
        {
            agreement.Insights.Add(new Insight
            {
                Id = Guid.CreateVersion7(),
                Category = d.Category,
                Risk = d.Risk,
                Title = d.Title,
                Summary = d.Summary,
                Excerpt = d.Excerpt,
                Reasoning = d.Reasoning,
                SuggestedAction = d.SuggestedAction,
                CreatedAt = now,
            });
            metrics.RecordInsight(d.Category, d.Risk);
        }

        agreement.Status = AgreementStatus.Analyzed;
        agreement.AnalyzedAt = now;
        agreement.AnalyzedBy = analyzer.Name;
        await SaveOrConflictAsync("The agreement changed while it was being analyzed. Retry the request.", ct);

        logger.LogInformation("Analyzed agreement {AgreementId} with {Analyzer}: {Count} insights in {ElapsedMs:F0} ms",
            id, analyzer.Name, drafts.Count, stopwatch.Elapsed.TotalMilliseconds);
        return agreement;
    }

    public async Task<Insight> ReviewAsync(Guid insightId, ReviewDecision? decision, string? reviewer, string? note,
        CancellationToken ct)
    {
        if (decision is null)
        {
            throw new RequestValidationException("Decision is required: \"approved\" or \"rejected\".");
        }

        reviewer = reviewer?.Trim();
        if (string.IsNullOrEmpty(reviewer) || reviewer.Length > 100)
        {
            throw new RequestValidationException("Reviewer is required and must be at most 100 characters.");
        }

        if (note?.Length > 2000)
        {
            throw new RequestValidationException("Note must be at most 2000 characters.");
        }

        var insight = await db.Insights.FirstOrDefaultAsync(i => i.Id == insightId, ct)
            ?? throw new NotFoundException($"Insight {insightId} was not found.");

        if (insight.ReviewStatus != ReviewStatus.Pending)
        {
            throw new ConflictException($"Insight was already {insight.ReviewStatus.ToString().ToLowerInvariant()}.");
        }

        insight.ReviewStatus = decision == ReviewDecision.Approved ? ReviewStatus.Approved : ReviewStatus.Rejected;
        insight.ReviewedBy = reviewer;
        insight.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        insight.ReviewedAt = clock.GetUtcNow();
        await SaveOrConflictAsync("The insight was reviewed by someone else at the same time.", ct);

        metrics.RecordReview(insight.ReviewStatus);
        return insight;
    }

    private async Task SaveOrConflictAsync(string conflictMessage, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(conflictMessage);
        }
    }
}
