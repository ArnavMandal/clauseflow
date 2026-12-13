using ClauseFlow.Api.Analysis;
using ClauseFlow.Api.Domain;

namespace ClauseFlow.Tests;

public class ClaudeResponseParserTests
{
    private const string Agreement =
        "This Agreement renews annually unless cancelled at least 30 days before expiration.\n" +
        "Payment is due within 30 days of invoice receipt.";

    private static string Insight(string category, string risk, string excerpt) => $$"""
        {
          "category": "{{category}}", "risk": "{{risk}}", "title": "T", "summary": "S",
          "excerpt": "{{excerpt}}", "reasoning": "R", "suggested_action": "A"
        }
        """;

    [Fact]
    public void Parses_structured_output_into_drafts()
    {
        var insight = Insight("auto_renewal", "medium",
            "This Agreement renews annually unless cancelled at least 30 days before expiration.");
        var json = $$"""{ "insights": [ {{insight}} ] }""";

        var result = ClaudeResponseParser.Parse(json, Agreement);

        var draft = Assert.Single(result.Insights);
        Assert.Equal(InsightCategory.AutoRenewal, draft.Category);
        Assert.Equal(RiskLevel.Medium, draft.Risk);
        Assert.Equal("A", draft.SuggestedAction);
        Assert.Equal(0, result.RejectedExcerpts);
    }

    [Fact]
    public void Drops_insights_whose_excerpt_is_not_in_the_agreement()
    {
        var json = $$"""
            { "insights": [
              {{Insight("payment", "low", "Payment is due within 30 days of invoice receipt.")}},
              {{Insight("liability", "high", "Customer accepts unlimited liability.")}}
            ] }
            """;

        var result = ClaudeResponseParser.Parse(json, Agreement);

        Assert.Equal(InsightCategory.Payment, Assert.Single(result.Insights).Category);
        Assert.Equal(1, result.RejectedExcerpts);
    }

    [Fact]
    public void Excerpt_matching_tolerates_whitespace_case_and_curly_quotes()
    {
        const string agreement = "Provider may terminate on fifteen days' notice.";
        // Curly apostrophe and extra spaces, as an LLM might produce.
        var insight = Insight("termination", "high", "provider may   terminate on fifteen days’ notice.");
        var json = $$"""{ "insights": [ {{insight}} ] }""";

        Assert.Single(ClaudeResponseParser.Parse(json, agreement).Insights);
    }

    [Fact]
    public void Empty_insights_array_is_valid()
    {
        var result = ClaudeResponseParser.Parse("""{ "insights": [] }""", Agreement);
        Assert.Empty(result.Insights);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "something_else": true }""")]
    [InlineData("""{ "insights": [ { "category": "astrology", "risk": "low", "title": "T", "summary": "S", "excerpt": "x", "reasoning": "R", "suggested_action": "A" } ] }""")]
    public void Malformed_output_raises_AnalysisFailedException(string json)
    {
        Assert.Throws<AnalysisFailedException>(() => ClaudeResponseParser.Parse(json, Agreement));
    }
}
