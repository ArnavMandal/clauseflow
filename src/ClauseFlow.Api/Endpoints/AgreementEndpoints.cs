using System.Text;
using ClauseFlow.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace ClauseFlow.Api.Endpoints;

public static class AgreementEndpoints
{
    private const long MaxUploadBytes = 1024 * 1024;
    private static readonly string[] AllowedExtensions = [".txt", ".md"];

    public static IEndpointRouteBuilder MapAgreementEndpoints(this IEndpointRouteBuilder app)
    {
        var agreements = app.MapGroup("/agreements").WithTags("Agreements");

        agreements.MapPost("/", async Task<Created<AgreementResponse>> (
                CreateAgreementRequest request, AgreementService service, CancellationToken ct) =>
            {
                var agreement = await service.CreateAsync(request.Title, request.Content, ct);
                return TypedResults.Created($"/agreements/{agreement.Id}", AgreementResponse.From(agreement));
            })
            .WithSummary("Submit agreement text as JSON")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        agreements.MapPost("/upload", async Task<Created<AgreementResponse>> (
                IFormFile file, [FromForm] string? title, AgreementService service, CancellationToken ct) =>
            {
                var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (!AllowedExtensions.Contains(extension))
                {
                    throw new RequestValidationException("Only .txt and .md files are supported.");
                }

                if (file.Length is 0 or > MaxUploadBytes)
                {
                    throw new RequestValidationException("File must be between 1 byte and 1 MB.");
                }

                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
                var content = await reader.ReadToEndAsync(ct);
                var agreement = await service.CreateAsync(
                    string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(file.FileName) : title,
                    content, ct);
                return TypedResults.Created($"/agreements/{agreement.Id}", AgreementResponse.From(agreement));
            })
            .WithSummary("Submit an agreement as a .txt or .md file upload")
            // API clients send files directly; there is no browser form or cookie auth to protect.
            .DisableAntiforgery()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        agreements.MapGet("/{id:guid}", async Task<Ok<AgreementResponse>> (
                Guid id, AgreementService service, CancellationToken ct) =>
                TypedResults.Ok(AgreementResponse.From(await service.GetAsync(id, ct))))
            .WithSummary("Get agreement metadata")
            .ProducesProblem(StatusCodes.Status404NotFound);

        agreements.MapPost("/{id:guid}/analyze", async Task<Ok<AnalysisResponse>> (
                Guid id, AgreementService service, CancellationToken ct) =>
                TypedResults.Ok(AnalysisResponse.From(await service.AnalyzeAsync(id, ct))))
            .WithSummary("Extract clauses and generate recommendations")
            .WithDescription("Replaces any previous, unreviewed insights. Returns 409 once any insight has been reviewed.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        agreements.MapGet("/{id:guid}/insights", async Task<Ok<AnalysisResponse>> (
                Guid id, AgreementService service, CancellationToken ct) =>
                TypedResults.Ok(AnalysisResponse.From(await service.GetWithInsightsAsync(id, ct))))
            .WithSummary("Retrieve recommendations and their review status")
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPatch("/insights/{id:guid}/review", async Task<Ok<InsightResponse>> (
                Guid id, ReviewInsightRequest request, AgreementService service, CancellationToken ct) =>
                TypedResults.Ok(InsightResponse.From(
                    await service.ReviewAsync(id, request.Decision, request.Reviewer, request.Note, ct))))
            .WithTags("Insights")
            .WithSummary("Approve or reject an insight")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
