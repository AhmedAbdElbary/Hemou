using Hemou.Api.Configuration;
using Hemou.Api.Endpoints;
using Hemou.Api.Middleware;
using Hemou.Application;
using Hemou.Application.Conversation;
using Hemou.Api;
using Hemou.Infrastructure.Admin;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Evaluation;
using Hemou.Infrastructure.Conversation;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Health;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Workflow;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Queries;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Security;
using Hemou.Infrastructure.SoftwareKnowledge;
using Mediator;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

// Return empty 400s (rendered as ProblemDetails by status-code pages) instead of throwing, so Development never shows exception text.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
builder.Services.AddHemouApplication();
builder.Services.AddHemouAi(builder.Configuration);
builder.Services.AddHemouDeployment(builder.Configuration);
builder.Services.AddHemouPersistence(builder.Configuration);
builder.Services.AddHemouAuditAndOutbox(builder.Configuration);
builder.Services.AddHemouObservability(builder.Configuration);
builder.Services.AddHemouResilience(builder.Configuration);
builder.Services.AddHemouCaching(builder.Configuration);
builder.Services.AddHemouGuardrails(builder.Configuration);
builder.Services.AddHemouSecurityHardening(builder.Configuration);
builder.Services.AddHemouAdmin();
builder.Services.AddHemouEvaluation(builder.Configuration);
builder.Services.AddHemouKnowledgeStorage(builder.Configuration);
builder.Services.AddHemouKnowledgeFormats(builder.Configuration);
builder.Services.AddHemouKnowledgeOcr(builder.Configuration);
builder.Services.AddHemouKnowledgeParsing(builder.Configuration);
builder.Services.AddHemouKnowledgeIntelligence(builder.Configuration);
builder.Services.AddHemouKnowledgeClassification(builder.Configuration);
builder.Services.AddHemouKnowledgeExtraction(builder.Configuration);
builder.Services.AddHemouKnowledgeRevisions(builder.Configuration);
builder.Services.AddHemouKnowledgeChunking(builder.Configuration);
builder.Services.AddHemouKnowledgeIngestion(builder.Configuration);
builder.Services.AddHemouKnowledgeQueries(builder.Configuration);
builder.Services.AddHemouRetrieval(builder.Configuration);
builder.Services.AddHemouSoftwareKnowledge(builder.Configuration);
builder.Services.AddHemouConversation();
builder.Services.AddHemouHealth(builder.Configuration);
builder.Services.AddHemouIdentity(builder.Configuration);
builder.Services.AddHemouWorkflow(builder.Configuration);

builder.Services.AddOptions<ChatSettings>()
    .Bind(builder.Configuration.GetSection(ChatSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<IConversationRagSettingsProvider, ConfiguredConversationRagSettingsProvider>();

builder.Services.AddOptions<CorsSettings>()
    .Bind(builder.Configuration.GetSection(CorsSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<CorsSettings>>((o, cors) => o.AddDefaultPolicy(p =>
        p.WithOrigins(cors.Value.AllowedOrigins)
            .WithHeaders("Authorization", "Content-Type", "Accept", "Last-Event-ID")
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")));

var app = builder.Build();

app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        var redactor = context.RequestServices.GetService<Hemou.Application.Audit.Contracts.IPiiRedactor>();
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        var safeMessage = redactor is null ? ex.GetType().Name : redactor.RedactText(ex.Message);
        logger.LogError("Unhandled request error ({ExceptionType}): {Message}", ex.GetType().Name, safeMessage);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected error occurred."
        });
    }
});

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var runtimeOptions = app.Services.GetRequiredService<IOptions<RuntimeOptions>>().Value;
if (runtimeOptions.RunsApi)
{
    app.MapIdentityEndpoints();
    app.MapIngestionEndpoints();
    app.MapKnowledgeEndpoints();
    app.MapCodeEndpoints();
    app.MapApiContractEndpoints();
    app.MapGraphEndpoints();
    app.MapReviewEndpoints();
    app.MapConversationEndpoints();
    app.MapApprovalEndpoints();
    app.MapAuditEndpoints();
    app.MapEvaluationEndpoints();
    app.MapAdminEndpoints();
    app.MapPrivacyEndpoints();
}

app.MapHealthEndpoints();

ProductionConfigStartupValidator.EnsureValid(app.Configuration, app.Environment, app.Logger);
_ = app.Services.GetRequiredService<IOptions<CachingOptions>>().Value;
_ = app.Services.GetRequiredService<IOptions<BlobStoreOptions>>().Value;

if (app.Services.GetRequiredService<IOptions<PersistenceOptions>>().Value.RunMigrationsOnStartup)
    app.Services.GetRequiredService<DbMigrationRunner>().RunMigrations();

app.Run();

public partial class Program;