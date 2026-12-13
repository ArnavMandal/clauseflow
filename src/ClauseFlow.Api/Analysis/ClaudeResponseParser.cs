using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ClauseFlow.Api.Domain;

namespace ClauseFlow.Api.Analysis;

/// <summary>
/// Turns Claude's structured JSON into <see cref="InsightDraft"/>s and enforces the
/// explainability contract: every insight must quote text that really appears in the agreement.
/// Insights whose excerpt cannot be found are dropped rather than shown to a reviewer.
/// </summary>
public static partial class ClaudeResponseParser
{
    public sealed record ParseResult(IReadOnlyList<InsightDraft> Insights, int RejectedExcerpts);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static ParseResult Parse(string json, string agreementText)
    {
        ClaudeAnalysis? analysis;
        try
        {
            analysis = JsonSerializer.Deserialize<ClaudeAnalysis>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new AnalysisFailedException("Claude returned output that is not valid analysis JSON.", ex);
        }

        if (analysis?.Insights is null)
        {
            throw new AnalysisFailedException("Claude returned no insights array.");
        }

        var haystack = Normalize(agreementText);
        var accepted = new List<InsightDraft>();
        var rejected = 0;
        foreach (var i in analysis.Insights)
        {
            if (string.IsNullOrWhiteSpace(i.Excerpt) || !haystack.Contains(Normalize(i.Excerpt), StringComparison.OrdinalIgnoreCase))
            {
                rejected++;
                continue;
            }

            accepted.Add(new InsightDraft(i.Category, i.Risk, i.Title.Trim(), i.Summary.Trim(),
                i.Excerpt.Trim(), i.Reasoning.Trim(), i.SuggestedAction.Trim()));
        }

        return new ParseResult(accepted, rejected);
    }

    /// <summary>Collapses whitespace and straightens typographic quotes so harmless formatting
    /// differences don't cause a verbatim quote to be rejected.</summary>
    internal static string Normalize(string s) =>
        Whitespace().Replace(s.Replace('‘', '\'').Replace('’', '\'')
            .Replace('“', '"').Replace('”', '"'), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private sealed record ClaudeAnalysis(List<ClaudeInsight>? Insights);

    private sealed record ClaudeInsight(
        InsightCategory Category,
        RiskLevel Risk,
        string Title,
        string Summary,
        string Excerpt,
        string Reasoning,
        string SuggestedAction);

    /// <summary>JSON Schema sent as the structured-output format. Must stay in sync with ClaudeInsight.</summary>
    public const string Schema = """
    {
      "type": "object",
      "properties": {
        "insights": {
          "type": "array",
          "items": {
            "type": "object",
            "properties": {
              "category": { "type": "string", "enum": ["auto_renewal", "payment", "termination", "deadline", "liability"] },
              "risk": { "type": "string", "enum": ["low", "medium", "high"] },
              "title": { "type": "string" },
              "summary": { "type": "string" },
              "excerpt": { "type": "string" },
              "reasoning": { "type": "string" },
              "suggested_action": { "type": "string" }
            },
            "required": ["category", "risk", "title", "summary", "excerpt", "reasoning", "suggested_action"],
            "additionalProperties": false
          }
        }
      },
      "required": ["insights"],
      "additionalProperties": false
    }
    """;
}
