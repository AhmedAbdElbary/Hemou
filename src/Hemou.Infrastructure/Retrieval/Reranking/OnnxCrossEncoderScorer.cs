using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Hemou.Infrastructure.Retrieval.Reranking;

public sealed class OnnxCrossEncoderScorer(IOptions<RerankerOptions> options)
    : ICrossEncoderScorer, IDisposable
{
    private readonly Lock _initLock = new();
    private InferenceSession? _session;
    private WordPieceTokenizer? _tokenizer;

    public static void ValidateModelFiles(RerankerOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);

        if (string.IsNullOrWhiteSpace(opts.ModelPath) || !Directory.Exists(opts.ModelPath))
            throw new DirectoryNotFoundException($"Reranker model directory '{opts.ModelPath}' does not exist.");

        ValidateFileSha256(Path.Combine(opts.ModelPath, "model.onnx"), opts.ExpectedModelSha256, "model.onnx");
        ValidateFileSha256(Path.Combine(opts.ModelPath, "tokenizer.json"), opts.ExpectedTokenizerSha256, "tokenizer.json");
        ValidateFileSha256(Path.Combine(opts.ModelPath, "config.json"), opts.ExpectedConfigSha256, "config.json");
    }

    public Task<float[]> ScoreAsync(
        string query,
        IReadOnlyList<string> documents,
        int maxSequenceLength,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);

        if (documents.Count == 0)
            return Task.FromResult(Array.Empty<float>());

        return Task.Run(() =>
        {
            EnsureInitialized();
            var scores = new float[documents.Count];
            var session = _session!;
            var tokenizer = _tokenizer!;

            for (var i = 0; i < documents.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var (inputIds, attentionMask, tokenTypeIds) = tokenizer.EncodePair(
                    query,
                    documents[i],
                    maxSequenceLength);

                var dims = new[] { 1, inputIds.Length };
                var inputs = new List<NamedOnnxValue>(3)
                {
                    NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(inputIds, dims)),
                    NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(attentionMask, dims))
                };

                if (session.InputMetadata.ContainsKey("token_type_ids"))
                    inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(tokenTypeIds, dims)));

                using var runOptions = new RunOptions();
                using var reg = cancellationToken.Register(() => runOptions.Terminate = true);
                using var results = session.Run(inputs, session.OutputNames, runOptions);
                var logits = results[0].AsEnumerable<float>().First();
                scores[i] = logits;
            }

            return scores;
        }, cancellationToken);
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }

    private static void ValidateFileSha256(string filePath, string expectedSha256, string label)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Required reranker file '{label}' was not found at '{filePath}'.", filePath);

        if (string.IsNullOrWhiteSpace(expectedSha256))
            throw new InvalidOperationException($"Expected SHA-256 checksum for '{label}' must be configured when reranker is enabled.");

        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        var actualHex = Convert.ToHexString(hash);

        if (!string.Equals(actualHex, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"SHA-256 checksum mismatch for reranker file '{label}'. Expected '{expectedSha256.Trim()}', actual '{actualHex}'.");
        }
    }

    private void EnsureInitialized()
    {
        if (_session is not null && _tokenizer is not null)
            return;

        lock (_initLock)
        {
            if (_session is not null && _tokenizer is not null)
                return;

            var opts = options.Value;
            ValidateModelFiles(opts);

            var sessionOptions = new SessionOptions
            {
                IntraOpNumThreads = opts.IntraOpThreads,
                InterOpNumThreads = 1,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            };

            _session = new InferenceSession(Path.Combine(opts.ModelPath, "model.onnx"), sessionOptions);
            _tokenizer = WordPieceTokenizer.FromTokenizerJson(Path.Combine(opts.ModelPath, "tokenizer.json"));
        }
    }
}
