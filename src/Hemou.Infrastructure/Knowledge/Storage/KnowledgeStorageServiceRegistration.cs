using Amazon.Runtime;
using Amazon.S3;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Storage;

public static class KnowledgeStorageServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        _ = RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddOptions<BlobStoreOptions>()
            .Bind(configuration.GetSection(BlobStoreOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<BlobStoreOptions>, BlobStoreOptionsValidator>();

        services.AddScoped<IStoredBlobRepository, EfStoredBlobRepository>();
        services.AddScoped<BlobGarbageCollector>();

        services.AddSingleton<IAmazonS3>(sp =>
        {
            var s3 = sp.GetRequiredService<IOptions<BlobStoreOptions>>().Value.S3
                ?? throw new InvalidOperationException("S3 options are required when Provider is S3.");
            var config = new AmazonS3Config
            {
                ServiceURL = s3.ServiceUrl,
                ForcePathStyle = s3.ForcePathStyle
            };
            return new AmazonS3Client(new BasicAWSCredentials(s3.AccessKey, s3.SecretKey), config);
        });

        services.AddSingleton<IBlobStore>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<BlobStoreOptions>>().Value;
            return opts.Provider switch
            {
                "LocalFileSystem" => new LocalFileSystemBlobStore(sp.GetRequiredService<IOptions<BlobStoreOptions>>()),
                "S3" => new S3BlobStore(sp.GetRequiredService<IAmazonS3>(), sp.GetRequiredService<IOptions<BlobStoreOptions>>()),
                _ => throw new InvalidOperationException($"Unsupported BlobStore provider: {opts.Provider}")
            };
        });

        return services;
    }
}
