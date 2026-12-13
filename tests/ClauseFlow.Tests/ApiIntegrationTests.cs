using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClauseFlow.Api.Analysis;
using ClauseFlow.Api.Domain;
using ClauseFlow.Api.Endpoints;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ClauseFlow.Tests;

[Collection(ApiCollection.Name)]
public class ApiIntegrationTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly string SampleAgreement =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "service-agreement.txt"));

    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<AgreementResponse> CreateAgreement(string content = "")
    {
        var response = await _client.PostAsJsonAsync("/agreements",
            new { title = "Service Agreement", content = content == "" ? SampleAgreement : content }, Json, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AgreementResponse>(Json, Ct))!;
    }

    private async Task<AnalysisResponse> Analyze(Guid id)
    {
        var response = await _client.PostAsync($"/agreements/{id}/analyze", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AnalysisResponse>(Json, Ct))!;
    }

    private Task<HttpResponseMessage> Review(Guid insightId, string decision, string reviewer = "jane@example.com") =>
        _client.PatchAsJsonAsync($"/insights/{insightId}/review",
            new { decision, reviewer, note = "Checked against the renewal calendar." }, Json, Ct);

    [Fact]
    public async Task Health_reports_healthy_with_database()
    {
        var response = await _client.GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Submit_analyze_and_review_end_to_end()
    {
        var agreement = await CreateAgreement();
        Assert.Equal(AgreementStatus.Submitted, agreement.Status);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/agreements/{agreement.Id}", Ct)).StatusCode);

        var analysis = await Analyze(agreement.Id);
        Assert.Equal(AgreementStatus.Analyzed, analysis.Status);
        Assert.Equal("rules", analysis.AnalyzedBy);
        Assert.True(analysis.ReviewRequired);

        var renewal = Assert.Single(analysis.Insights, i => i.Category == InsightCategory.AutoRenewal);
        Assert.Equal(RiskLevel.Medium, renewal.Risk);
        Assert.Contains(renewal.Excerpt, SampleAgreement);
        Assert.False(string.IsNullOrWhiteSpace(renewal.Reasoning));
        Assert.All(analysis.Insights, i => Assert.Equal(ReviewStatus.Pending, i.ReviewStatus));

        var approve = await Review(renewal.Id, "approved");
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var reviewed = (await approve.Content.ReadFromJsonAsync<InsightResponse>(Json, Ct))!;
        Assert.Equal(ReviewStatus.Approved, reviewed.ReviewStatus);
        Assert.Equal("jane@example.com", reviewed.ReviewedBy);
        Assert.NotNull(reviewed.ReviewedAt);

        var stored = (await _client.GetFromJsonAsync<AnalysisResponse>($"/agreements/{agreement.Id}/insights", Json, Ct))!;
        Assert.Equal(analysis.Insights.Count, stored.Insights.Count);
        Assert.Equal(ReviewStatus.Approved, stored.Insights.Single(i => i.Id == renewal.Id).ReviewStatus);
    }

    [Fact]
    public async Task Review_required_clears_once_every_medium_and_high_risk_insight_is_reviewed()
    {
        var agreement = await CreateAgreement();
        var analysis = await Analyze(agreement.Id);

        foreach (var insight in analysis.Insights.Where(i => i.Risk >= RiskLevel.Medium))
        {
            Assert.Equal(HttpStatusCode.OK, (await Review(insight.Id, "rejected")).StatusCode);
        }

        var stored = (await _client.GetFromJsonAsync<AnalysisResponse>($"/agreements/{agreement.Id}/insights", Json, Ct))!;
        Assert.False(stored.ReviewRequired);
    }

    [Fact]
    public async Task Reviewing_twice_returns_conflict()
    {
        var analysis = await Analyze((await CreateAgreement()).Id);
        var insightId = analysis.Insights[0].Id;

        Assert.Equal(HttpStatusCode.OK, (await Review(insightId, "approved")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Review(insightId, "rejected")).StatusCode);
    }

    [Fact]
    public async Task Reanalysis_replaces_pending_insights_but_is_refused_after_review()
    {
        var id = (await CreateAgreement()).Id;
        var first = await Analyze(id);
        var second = await Analyze(id);

        Assert.Equal(first.Insights.Count, second.Insights.Count);
        Assert.Empty(first.Insights.Select(i => i.Id).Intersect(second.Insights.Select(i => i.Id)));

        await Review(second.Insights[0].Id, "approved");
        var third = await _client.PostAsync($"/agreements/{id}/analyze", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
    }

    [Fact]
    public async Task Upload_accepts_text_files_and_rejects_other_types()
    {
        using var ok = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(SampleAgreement));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        ok.Add(file, "file", "vendor-msa.txt");

        var created = await _client.PostAsync("/agreements/upload", ok, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var agreement = (await created.Content.ReadFromJsonAsync<AgreementResponse>(Json, Ct))!;
        Assert.Equal("vendor-msa", agreement.Title);
        Assert.Equal(SampleAgreement.Trim().Length, agreement.ContentLength);

        using var bad = new MultipartFormDataContent();
        bad.Add(new ByteArrayContent([0x25, 0x50, 0x44, 0x46]), "file", "contract.pdf");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/agreements/upload", bad, Ct)).StatusCode);
    }

    [Fact]
    public async Task Invalid_requests_return_problem_details()
    {
        var empty = await _client.PostAsJsonAsync("/agreements", new { title = "x", content = "  " }, Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("application/problem+json", empty.Content.Headers.ContentType?.MediaType);

        var missing = await _client.PostAsync($"/agreements/{Guid.NewGuid()}/analyze", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var analysis = await Analyze((await CreateAgreement()).Id);
        var noReviewer = await Review(analysis.Insights[0].Id, "approved", reviewer: "");
        Assert.Equal(HttpStatusCode.BadRequest, noReviewer.StatusCode);

        var badDecision = await _client.PatchAsJsonAsync($"/insights/{analysis.Insights[0].Id}/review",
            new { decision = "maybe", reviewer = "jane" }, Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badDecision.StatusCode);
    }

    [Fact]
    public async Task Analyzer_failure_returns_502_and_leaves_agreement_unanalyzed()
    {
        var client = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IAgreementAnalyzer, FailingAnalyzer>())).CreateClient();
        var created = await client.PostAsJsonAsync("/agreements",
            new { title = "Service Agreement", content = SampleAgreement }, Json, Ct);
        var agreement = (await created.Content.ReadFromJsonAsync<AgreementResponse>(Json, Ct))!;

        var response = await client.PostAsync($"/agreements/{agreement.Id}/analyze", null, Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var after = (await client.GetFromJsonAsync<AgreementResponse>($"/agreements/{agreement.Id}", Json, Ct))!;
        Assert.Equal(AgreementStatus.Submitted, after.Status);
    }

    private sealed class FailingAnalyzer : IAgreementAnalyzer
    {
        public string Name => "failing";

        public Task<IReadOnlyList<InsightDraft>> AnalyzeAsync(string agreementText, CancellationToken ct) =>
            throw new AnalysisFailedException("Upstream model unavailable.");
    }
}
