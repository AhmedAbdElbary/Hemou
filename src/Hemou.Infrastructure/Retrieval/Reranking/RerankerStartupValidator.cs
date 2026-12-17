using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval.Reranking;

public sealed class RerankerStartupValidator(IOptions<RerankerOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var opts = options.Value;
        if (opts.Enabled)
            OnnxCrossEncoderScorer.ValidateModelFiles(opts);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
