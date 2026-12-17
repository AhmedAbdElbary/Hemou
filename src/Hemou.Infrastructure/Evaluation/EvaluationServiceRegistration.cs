using Hemou.Application.Evaluation;
using Hemou.Domain.Evaluation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Evaluation;

public static class EvaluationServiceRegistration
{
    public static IServiceCollection AddHemouEvaluation(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<EvaluationOptions>()
            .Bind(configuration.GetSection(EvaluationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IEvalRunRepository, EfEvalRunRepository>();
        services.AddScoped<IEvalReadStore, EvalReadStore>();
        services.AddScoped<IEvaluationRunner, EvaluationRunner>();

        return services;
    }
}
