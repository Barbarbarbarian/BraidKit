namespace Sequentia.Analysis;

/// <summary>
/// A tokenizer that converts a raw sequence into an array of integer token IDs.
/// Token IDs are indices into the tokenizer's vocabulary.
/// </summary>
public interface ITokenize<T> where T : IEquatable<T>
{
    /// <summary>Token IDs after tokenization.</summary>
    int[] TokenIds { get; }

    /// <summary>Vocabulary: token ID → token content.</summary>
    List<T[]> Vocabulary { get; }

    /// <summary>Number of tokens in the output sequence.</summary>
    int TokenCount => TokenIds.Length;

    /// <summary>Number of entries in the vocabulary.</summary>
    int VocabSize => Vocabulary.Count;
}

/// <summary>
/// Factory methods for common tokenizers.
/// </summary>
public static class Tokenizers
{
    /// <summary>BPE tokenizer.</summary>
    public static ITokenize<T> Bpe<T>(ReadOnlySpan<T> data, int vocabSize,
        bool skipPadding = true) where T : IEquatable<T>
    {
        var result = BpeTokenizer.Tokenize(data, vocabSize, skipPadding);
        return new BpeTokenizeAdapter<T>(result);
    }

    /// <summary>LZ78 tokenizer.</summary>
    public static ITokenize<T> Lz78<T>(ReadOnlySpan<T> data) where T : IEquatable<T>
    {
        var result = Core.LzTokenizer.Parse(data);
        return new Lz78TokenizeAdapter<T>(result);
    }

    /// <summary>No tokenization — each byte is its own token.</summary>
    public static ITokenize<byte> ByteLevel(byte[] data)
        => new ByteTokenizeAdapter(data);
}

internal sealed class BpeTokenizeAdapter<T> : ITokenize<T> where T : IEquatable<T>
{
    private readonly BpeResult<T> _result;
    public BpeTokenizeAdapter(BpeResult<T> result) { _result = result; }
    public int[] TokenIds => _result.TokenIds;
    public List<T[]> Vocabulary => _result.Vocabulary;
}

internal sealed class Lz78TokenizeAdapter<T> : ITokenize<T> where T : IEquatable<T>
{
    private readonly Core.LzResult<T> _result;
    public Lz78TokenizeAdapter(Core.LzResult<T> result) { _result = result; }
    public int[] TokenIds => _result.ParseSequence.ToArray();
    public List<T[]> Vocabulary => _result.Dictionary;
}

internal sealed class ByteTokenizeAdapter : ITokenize<byte>
{
    private readonly int[] _ids;
    private readonly List<byte[]> _vocab;
    public ByteTokenizeAdapter(byte[] data)
    {
        var set = new HashSet<byte>(data);
        var map = new Dictionary<byte, int>();
        _vocab = [];
        foreach (var b in set.Order())
        {
            map[b] = _vocab.Count;
            _vocab.Add([b]);
        }
        _ids = new int[data.Length];
        for (var i = 0; i < data.Length; i++)
            _ids[i] = map[data[i]];
    }
    public int[] TokenIds => _ids;
    public List<byte[]> Vocabulary => _vocab;
}
