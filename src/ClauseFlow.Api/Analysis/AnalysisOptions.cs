namespace ClauseFlow.Api.Analysis;

public sealed class AnalysisOptions
{
    public const string SectionName = "Analysis";

    /// <summary>"rules" (default, deterministic, no API key) or "claude".</summary>
    public string Provider { get; set; } = "rules";

    public ClaudeOptions Claude { get; set; } = new();
}

public sealed class ClaudeOptions
{
    /// <summary>Optional. When empty, the SDK reads ANTHROPIC_API_KEY from the environment.</summary>
    public string? ApiKey { get; set; }

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>low | medium | high | xhigh | max. Contract review is judgment-heavy, so default high.</summary>
    public string Effort { get; set; } = "high";

    public int MaxTokens { get; set; } = 16000;
}
