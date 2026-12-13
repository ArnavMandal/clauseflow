using System.Text.Json.Serialization;
using Anthropic;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using ClauseFlow.Api.Analysis;
using ClauseFlow.Api.Data;
using ClauseFlow.Api.Endpoints;
using ClauseFlow.Api.Services;
using ClauseFlow.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

// Persistence
builder.Services.AddDbContext<ClauseFlowDbContext>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.")));

// Analysis: pick the analyzer once at startup so a misconfiguration fails fast.
builder.Services.Configure<AnalysisOptions>(builder.Configuration.GetSection(AnalysisOptions.SectionName));
var provider = builder.Configuration[$"{AnalysisOptions.SectionName}:Provider"] ?? "rules";
switch (provider.ToLowerInvariant())
{
    case "rules":
        builder.Services.AddSingleton<IAgreementAnalyzer, RuleBasedAnalyzer>();
        break;
    case "claude":
        builder.Services.AddSingleton(sp =>
        {
            var apiKey = sp.GetRequiredService<IOptions<AnalysisOptions>>().Value.Claude.ApiKey;
            return string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        });
        builder.Services.AddSingleton<IAgreementAnalyzer, ClaudeAnalyzer>();
        break;
    default:
        throw new InvalidOperationException($"Unknown Analysis:Provider '{provider}'. Use 'rules' or 'claude'.");
}

builder.Services.AddScoped<AgreementService>();
builder.Services.AddSingleton<ClauseFlowMetrics>();
builder.Services.AddSingleton(TimeProvider.System);

// Errors, JSON, docs, health
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<ClauseFlowDbContext>("postgres");

// Observability: requests, dependencies, logs, exceptions and the custom ClauseFlow meter go to
// Application Insights when a connection string is configured (as App Service sets it).
builder.Services.ConfigureOpenTelemetryMeterProvider(m => m.AddMeter(ClauseFlowMetrics.MeterName));
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ClauseFlowDbContext>().Database.MigrateAsync();
}

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "ClauseFlow API"));
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapHealthChecks("/health");
app.MapAgreementEndpoints();

app.Logger.LogInformation("ClauseFlow started with the {Analyzer} analyzer", provider);
app.Run();

public partial class Program;
