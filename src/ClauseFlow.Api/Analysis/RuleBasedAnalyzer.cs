using System.Text.RegularExpressions;
using ClauseFlow.Api.Domain;

namespace ClauseFlow.Api.Analysis;

/// <summary>
/// Deterministic keyword/regex analyzer. It needs no network or API key, which makes it the
/// default for local runs, demos, and tests. It is intentionally conservative: each sentence
/// yields at most one insight, and the sentence itself is the supporting excerpt.
/// </summary>
public sealed partial class RuleBasedAnalyzer : IAgreementAnalyzer
{
    private const int MaxExcerptLength = 600;

    public string Name => "rules";

    public Task<IReadOnlyList<InsightDraft>> AnalyzeAsync(string agreementText, CancellationToken cancellationToken)
    {
        var insights = new List<InsightDraft>();
        foreach (var sentence in SplitSentences(agreementText))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var insight = TryRenewal(sentence)
                ?? TryTermination(sentence)
                ?? TryLiability(sentence)
                ?? TryPayment(sentence)
                ?? TryDeadline(sentence);
            if (insight is not null)
            {
                insights.Add(insight);
            }
        }

        return Task.FromResult<IReadOnlyList<InsightDraft>>(insights);
    }

    internal static IEnumerable<string> SplitSentences(string text)
    {
        foreach (var raw in SentenceBoundary().Split(text))
        {
            var sentence = Whitespace().Replace(raw, " ").Trim();
            // Skip headings such as "5. Indemnification and Liability": real clauses end with punctuation.
            if (sentence.Length >= 25 && SentenceEnd().IsMatch(sentence))
            {
                yield return sentence.Length > MaxExcerptLength ? sentence[..MaxExcerptLength] : sentence;
            }
        }
    }

    private static InsightDraft? TryRenewal(string s)
    {
        if (!AutoRenewal().IsMatch(s))
        {
            return null;
        }

        var notice = FindDays(s);
        var risk = notice is >= 60 ? RiskLevel.High : RiskLevel.Medium;
        var summary = notice is { } days
            ? $"Agreement renews automatically unless cancelled at least {days} days before expiration."
            : "Agreement renews automatically unless cancelled.";
        var reasoning = notice is { } d
            ? $"Automatic renewal commits the organization to another term by default; the {d}-day notice window" +
              (d >= 60 ? " is long and easy to miss." : " must be tracked to avoid an unintended renewal.")
            : "Automatic renewal commits the organization to another term unless someone acts in time.";
        return new(InsightCategory.AutoRenewal, risk, "Automatic renewal", summary, s, reasoning,
            "Schedule a renewal review before the cancellation deadline.");
    }

    private static InsightDraft? TryTermination(string s)
    {
        if (!Termination().IsMatch(s))
        {
            return null;
        }

        var notice = FindDays(s);
        if (ConvenienceTermination().IsMatch(s))
        {
            return new(InsightCategory.Termination, RiskLevel.High, "Termination without cause",
                notice is { } d
                    ? $"The agreement can be terminated without cause on {d} days' notice."
                    : "The agreement can be terminated without cause.",
                s,
                "Termination for convenience means the relationship can end regardless of performance, " +
                "which creates continuity risk for anything that depends on this agreement.",
                "Confirm which party holds this right and plan for continuity if it is exercised.");
        }

        return new(InsightCategory.Termination, notice is null ? RiskLevel.Low : RiskLevel.Medium,
            "Termination conditions",
            notice is { } days
                ? $"Termination requires {days} days' notice."
                : "The agreement defines conditions under which it may be terminated.",
            s,
            notice is null
                ? "Termination appears limited to defined conditions such as breach, which is a standard protection."
                : "A notice period is a hard deadline: missing it can extend obligations by a full cycle.",
            "Record the termination conditions and any notice period in the contract calendar.");
    }

    private static InsightDraft? TryPayment(string s)
    {
        if (!Payment().IsMatch(s))
        {
            return null;
        }

        var days = NetTerms().Match(s) is { Success: true } net ? int.Parse(net.Groups[1].Value) : FindDays(s);
        var hasPenalty = LatePenalty().IsMatch(s);
        var risk = hasPenalty || days is < 15 ? RiskLevel.Medium : RiskLevel.Low;
        var summary = days is { } d
            ? $"Payment is due within {d} days of invoice receipt."
            : "The agreement sets payment obligations.";
        var reasoning = hasPenalty
            ? "Late payment triggers fees or interest, so missed due dates have a direct cost."
            : days is < 15
                ? "The payment window is short, which leaves little time for invoice approval."
                : "Standard payment terms with no stated penalty.";
        return new(InsightCategory.Payment, risk, "Payment obligations", summary, s, reasoning,
            hasPenalty || days is < 15
                ? "Confirm the accounts-payable process can meet this deadline consistently."
                : "Add the payment terms to the vendor record.");
    }

    private static InsightDraft? TryLiability(string s)
    {
        if (UnlimitedLiability().IsMatch(s))
        {
            return new(InsightCategory.Liability, RiskLevel.High, "Uncapped liability",
                "Liability under this clause is not capped.", s,
                "Uncapped liability or indemnity exposes the organization to losses with no upper bound.",
                "Escalate to legal and negotiate a liability cap.");
        }

        if (Indemnity().IsMatch(s))
        {
            return new(InsightCategory.Liability, RiskLevel.Medium, "Indemnification obligation",
                "One party must indemnify the other against specified claims.", s,
                "Indemnities shift third-party risk; their scope determines the real exposure.",
                "Have legal confirm the scope of the indemnity and whether it is mutual.");
        }

        if (LiabilityCap().IsMatch(s))
        {
            return new(InsightCategory.Liability, RiskLevel.Low, "Limitation of liability",
                "The agreement limits the liability of one or both parties.", s,
                "A liability cap bounds exposure; confirm it applies to both parties.",
                "Check that the cap is mutual and adequate for the contract value.");
        }

        return null;
    }

    private static InsightDraft? TryDeadline(string s)
    {
        if (!Obligation().IsMatch(s))
        {
            return null;
        }

        var days = FindDays(s);
        var date = CalendarDate().Match(s);
        if (days is null && !date.Success)
        {
            return null;
        }

        var when = days is not null ? $"within {DayCount().Match(s).Value}" : $"by {date.Value}";
        return new(InsightCategory.Deadline, days is <= 10 ? RiskLevel.Medium : RiskLevel.Low,
            "Contractual deadline", $"An obligation must be met {when}.", s,
            days is <= 10
                ? "Short deadlines are easy to miss and may forfeit rights or create a breach."
                : "A dated obligation that should be tracked.",
            "Add this deadline to the contract calendar with an owner.");
    }

    /// <summary>Finds a day count such as "30 days", "thirty (30) days", or "ten business days".</summary>
    internal static int? FindDays(string s)
    {
        var m = DayCount().Match(s);
        if (!m.Success)
        {
            return null;
        }

        if (m.Groups["paren"].Success)
        {
            return int.Parse(m.Groups["paren"].Value);
        }

        return m.Groups["digits"].Success
            ? int.Parse(m.Groups["digits"].Value)
            : NumberWords[m.Groups["word"].Value.ToLowerInvariant()];
    }

    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["five"] = 5, ["seven"] = 7, ["ten"] = 10, ["fifteen"] = 15, ["twenty"] = 20, ["thirty"] = 30,
        ["forty-five"] = 45, ["sixty"] = 60, ["ninety"] = 90, ["one hundred twenty"] = 120,
    };

    [GeneratedRegex(@"(?<=[.;!?])\s+|\n\s*\n|\r\n\s*\r\n")]
    private static partial Regex SentenceBoundary();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[.;:!?][""')\]]?$")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\b(?:(?<digits>\d{1,3})|(?<word>one hundred twenty|forty-five|fifteen|twenty|thirty|sixty|ninety|seven|five|ten))\s*(?:\((?<paren>\d{1,3})\)\s*)?(?:business\s+|calendar\s+)?days?\b", RegexOptions.IgnoreCase)]
    private static partial Regex DayCount();

    [GeneratedRegex(@"\b(automatic(ally)?\s+renew\w*|auto-?renew\w*|renew(s|ed)?\s+(automatically|annually|for\s+(successive|additional))|shall\s+(automatically\s+)?renew|successive\s+renewal)", RegexOptions.IgnoreCase)]
    private static partial Regex AutoRenewal();

    [GeneratedRegex(@"\bterminat(e|es|ed|ion)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Termination();

    [GeneratedRegex(@"\b(for\s+convenience|without\s+cause|for\s+any\s+reason|at\s+any\s+time)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ConvenienceTermination();

    [GeneratedRegex(@"\b(payment|invoices?|fees?)\b.*\b(due|payable|paid|within|net\s?\d+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Payment();

    [GeneratedRegex(@"\bnet\s?(\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex NetTerms();

    [GeneratedRegex(@"\b(late\s+(fee|charge|payment\s+fee)|interest|penalt(y|ies))\b", RegexOptions.IgnoreCase)]
    private static partial Regex LatePenalty();

    [GeneratedRegex(@"\b(unlimited\s+liability|liability\s+shall\s+not\s+be\s+limited|without\s+limitation\s+of\s+liability|uncapped)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UnlimitedLiability();

    [GeneratedRegex(@"\b(indemnif(y|ies|ication)|hold\s+harmless)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Indemnity();

    [GeneratedRegex(@"\b(limitation\s+of\s+liability|in\s+no\s+event\s+shall|aggregate\s+liability|liability\s+.*\s+shall\s+not\s+exceed)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LiabilityCap();

    [GeneratedRegex(@"\b(shall|must|will|agrees?\s+to|is\s+required\s+to)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Obligation();

    [GeneratedRegex(@"\b(January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{1,2},\s+\d{4}\b")]
    private static partial Regex CalendarDate();
}
