using System.Text;
using System.Text.Json;

namespace Hemou.Infrastructure.Retrieval.Reranking;

internal sealed class WordPieceTokenizer
{
    private const string UnknownToken = "[UNK]";
    private const string ClsToken = "[CLS]";
    private const string SepToken = "[SEP]";

    private readonly Dictionary<string, int> _vocab;
    private readonly int _unkId;
    private readonly int _clsId;
    private readonly int _sepId;

    private WordPieceTokenizer(Dictionary<string, int> vocab)
    {
        _vocab = vocab;
        _unkId = vocab.GetValueOrDefault(UnknownToken, 100);
        _clsId = vocab.GetValueOrDefault(ClsToken, 101);
        _sepId = vocab.GetValueOrDefault(SepToken, 102);
    }

    public static WordPieceTokenizer FromTokenizerJson(string tokenizerJsonPath)
    {
        using var stream = File.OpenRead(tokenizerJsonPath);
        using var doc = JsonDocument.Parse(stream);

        if (!doc.RootElement.TryGetProperty("model", out var model) ||
            !model.TryGetProperty("vocab", out var vocabEl) ||
            vocabEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Invalid HuggingFace tokenizer.json format at '{tokenizerJsonPath}'.");
        }

        var vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var prop in vocabEl.EnumerateObject())
            vocab[prop.Name] = prop.Value.GetInt32();

        return new WordPieceTokenizer(vocab);
    }

    public (long[] InputIds, long[] AttentionMask, long[] TokenTypeIds) EncodePair(
        string query,
        string document,
        int maxSequenceLength)
    {
        var queryTokens = TokenizeText(query);
        var docTokens = TokenizeText(document);

        var maxPairTokens = Math.Max(1, maxSequenceLength - 3);
        var halfBudget = maxPairTokens / 2;
        if (queryTokens.Count > halfBudget)
            queryTokens = queryTokens.Take(halfBudget).ToList();

        var remainingForDoc = maxPairTokens - queryTokens.Count;
        if (docTokens.Count > remainingForDoc)
            docTokens = docTokens.Take(remainingForDoc).ToList();

        var totalLen = 3 + queryTokens.Count + docTokens.Count;
        var inputIds = new long[totalLen];
        var attentionMask = new long[totalLen];
        var tokenTypeIds = new long[totalLen];

        var idx = 0;
        inputIds[idx] = _clsId;
        attentionMask[idx] = 1;
        tokenTypeIds[idx++] = 0;

        foreach (var id in queryTokens)
        {
            inputIds[idx] = id;
            attentionMask[idx] = 1;
            tokenTypeIds[idx++] = 0;
        }

        inputIds[idx] = _sepId;
        attentionMask[idx] = 1;
        tokenTypeIds[idx++] = 0;

        foreach (var id in docTokens)
        {
            inputIds[idx] = id;
            attentionMask[idx] = 1;
            tokenTypeIds[idx++] = 1;
        }

        inputIds[idx] = _sepId;
        attentionMask[idx] = 1;
        tokenTypeIds[idx] = 1;

        return (inputIds, attentionMask, tokenTypeIds);
    }

    private List<int> TokenizeText(string text)
    {
        var ids = new List<int>();
        if (string.IsNullOrWhiteSpace(text))
            return ids;

        foreach (var word in BasicSplit(text))
        {
            if (word.Length > 100)
            {
                ids.Add(_unkId);
                continue;
            }

            var start = 0;
            var isBad = false;
            var subTokens = new List<int>();

            while (start < word.Length)
            {
                var end = word.Length;
                var curSubStrId = -1;

                while (start < end)
                {
                    var substr = start == 0
                        ? word[start..end]
                        : "##" + word[start..end];

                    if (_vocab.TryGetValue(substr, out var foundId))
                    {
                        curSubStrId = foundId;
                        break;
                    }

                    end--;
                }

                if (curSubStrId == -1)
                {
                    isBad = true;
                    break;
                }

                subTokens.Add(curSubStrId);
                start = end;
            }

            if (isBad)
                ids.Add(_unkId);
            else
                ids.AddRange(subTokens);
        }

        return ids;
    }

    private static IEnumerable<string> BasicSplit(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0)
                {
                    yield return sb.ToString();
                    sb.Clear();
                }
            }
            else if (char.IsPunctuation(ch) || char.IsSymbol(ch))
            {
                if (sb.Length > 0)
                {
                    yield return sb.ToString();
                    sb.Clear();
                }

                yield return ch.ToString();
            }
            else
            {
                sb.Append(ch);
            }
        }

        if (sb.Length > 0)
            yield return sb.ToString();
    }
}
