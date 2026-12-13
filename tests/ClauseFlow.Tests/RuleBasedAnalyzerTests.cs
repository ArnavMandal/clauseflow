using ClauseFlow.Api.Analysis;
using ClauseFlow.Api.Domain;

namespace ClauseFlow.Tests;

public class RuleBasedAnalyzerTests
{
    private readonly RuleBasedAnalyzer _analyzer = new();

    private async Task<IReadOnlyList<InsightDraft>> Analyze(string text) =>
        await _analyzer.AnalyzeAsync(text, CancellationToken.None);

    [Fact]
    public async Task Auto_renewal_with_notice_window_is_medium_risk()
    {
        var insights = await Analyze(
            "This Agreement renews annually unless either party cancels at least 30 days before expiration.");

        var insight = Assert.Single(insights);
        Assert.Equal(InsightCategory.AutoRenewal, insight.Category);
        Assert.Equal(RiskLevel.Medium, insight.Risk);
        Assert.Contains("30 days", insight.Summary);
        Assert.Equal("Schedule a renewal review before the cancellation deadline.", insight.SuggestedAction);
    }

    [Fact]
    public async Task Long_renewal_notice_window_is_high_risk()
    {
        var insights = await Analyze(
            "The term shall automatically renew for additional one-year periods unless notice is given ninety (90) days prior.");

        Assert.Equal(RiskLevel.High, Assert.Single(insights).Risk);
    }

    [Fact]
    public async Task Standard_payment_terms_are_low_risk()
    {
        var insights = await Analyze("Payment is due within 30 days of invoice receipt.");

        var insight = Assert.Single(insights);
        Assert.Equal(InsightCategory.Payment, insight.Category);
        Assert.Equal(RiskLevel.Low, insight.Risk);
        Assert.Equal("Payment is due within 30 days of invoice receipt.", insight.Summary);
    }

    [Theory]
    [InlineData("Invoices are payable net 45, and late payments accrue interest at 1% per month.")]
    [InlineData("All fees are due within 7 days of the invoice date.")]
    public async Task Payment_with_penalty_or_short_window_is_medium_risk(string text)
    {
        var insight = Assert.Single(await Analyze(text));
        Assert.Equal(InsightCategory.Payment, insight.Category);
        Assert.Equal(RiskLevel.Medium, insight.Risk);
    }

    [Fact]
    public async Task Termination_for_convenience_is_high_risk()
    {
        var insight = Assert.Single(await Analyze(
            "Provider may terminate this Agreement for convenience upon 15 days' written notice."));

        Assert.Equal(InsightCategory.Termination, insight.Category);
        Assert.Equal(RiskLevel.High, insight.Risk);
        Assert.Contains("15 days", insight.Summary);
    }

    [Fact]
    public async Task Termination_for_breach_without_notice_period_is_low_risk()
    {
        var insight = Assert.Single(await Analyze(
            "Either party may terminate this Agreement if the other party materially breaches it."));

        Assert.Equal(RiskLevel.Low, insight.Risk);
    }

    [Theory]
    [InlineData("Customer shall indemnify Provider against all third-party claims arising from its use of the services.", RiskLevel.Medium)]
    [InlineData("Customer accepts unlimited liability for any data breach caused by its personnel.", RiskLevel.High)]
    [InlineData("In no event shall either party's aggregate liability exceed the fees paid in the prior year.", RiskLevel.Low)]
    public async Task Liability_clauses_are_classified(string text, RiskLevel expected)
    {
        var insight = Assert.Single(await Analyze(text));
        Assert.Equal(InsightCategory.Liability, insight.Category);
        Assert.Equal(expected, insight.Risk);
    }

    [Fact]
    public async Task Short_obligation_deadline_is_medium_risk()
    {
        var insight = Assert.Single(await Analyze(
            "Customer must report any defects within 5 business days of delivery."));

        Assert.Equal(InsightCategory.Deadline, insight.Category);
        Assert.Equal(RiskLevel.Medium, insight.Risk);
        Assert.Equal("An obligation must be met within 5 business days.", insight.Summary);
    }

    [Fact]
    public async Task Section_headings_are_not_treated_as_clauses()
    {
        var insights = await Analyze(
            "5. Indemnification and Liability\n\nCustomer shall indemnify Provider against all third-party claims.");

        Assert.Equal("Customer shall indemnify Provider against all third-party claims.", Assert.Single(insights).Excerpt);
    }

    [Fact]
    public async Task Sample_agreement_produces_one_insight_per_clause()
    {
        var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "samples", "service-agreement.txt"),
            TestContext.Current.CancellationToken);

        var insights = await Analyze(text);

        Assert.Equal(insights.Count, insights.Select(i => i.Excerpt).Distinct().Count());
        Assert.Equal(7, insights.Count);
    }

    [Fact]
    public async Task Excerpt_is_the_verbatim_source_sentence()
    {
        const string text = "Background recitals go here and mean nothing in particular.\n\n" +
                            "Payment is due within 30 days of invoice receipt.";

        var insight = Assert.Single(await Analyze(text));
        Assert.Equal("Payment is due within 30 days of invoice receipt.", insight.Excerpt);
        Assert.Contains(insight.Excerpt, text);
    }

    [Fact]
    public async Task Text_without_relevant_clauses_yields_no_insights()
    {
        Assert.Empty(await Analyze("The parties wish to collaborate on a marketing campaign for the spring season."));
    }

    [Fact]
    public async Task Sample_agreement_covers_every_category()
    {
        var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "samples", "service-agreement.txt"),
            TestContext.Current.CancellationToken);

        var categories = (await Analyze(text)).Select(i => i.Category).ToHashSet();

        Assert.Equal(Enum.GetValues<InsightCategory>().ToHashSet(), categories);
    }

    [Theory]
    [InlineData("within 30 days", 30)]
    [InlineData("within thirty (30) days", 30)]
    [InlineData("within ten business days", 10)]
    [InlineData("on 15 days' notice", 15)]
    [InlineData("no deadline here", null)]
    public void FindDays_parses_common_formats(string text, int? expected)
    {
        Assert.Equal(expected, RuleBasedAnalyzer.FindDays(text));
    }
}
