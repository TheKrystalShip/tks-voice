using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace TheKrystalShip.Voice.Engine.Kokoro;

/// <summary>
/// The Kokoro model, run one piece at a time.
/// </summary>
/// <remarks>
/// <para>
/// KokoroSharp's own model class runs without run options, so its allocator keeps every chunk it grew for the
/// longest piece it was ever given. On the card, each run asks the allocator
/// to give back the chunks nothing holds once the run is over, so the memory held between sentences is the
/// weights and nothing else, and the memory a sentence takes is returned when it is spoken.
/// </para>
/// <para>
/// The input layout is the model's: a batch of one, the tokens padded with a zero at each end, the voice's
/// style vector chosen by the number of tokens, and the speaking rate.
/// </para>
/// </remarks>
internal sealed class KokoroSession : IDisposable
{
    /// <summary>The most tokens the model reads in one piece.</summary>
    public const int MaxTokens = 510;

    private readonly InferenceSession _session;
    private readonly RunOptions _run = new();
    private bool _disposed;

    public KokoroSession(string modelPath, SessionOptions options, bool shrinkGpuArena)
    {
        _session = new InferenceSession(modelPath, options);
        if (shrinkGpuArena) _run.AddRunConfigEntry("memory.enable_memory_arena_shrinkage", "gpu:0");
    }

    /// <summary>One piece of tokens as 24kHz mono samples.</summary>
    public float[] Infer(int[] tokens, float[,,] style, float speed)
    {
        if (tokens.Length == 0) return [];
        if (tokens.Length > MaxTokens) tokens = tokens[..MaxTokens];

        int styleSize = style.GetLength(2);
        var ids = new DenseTensor<long>([1, tokens.Length + 2]);
        for (int i = 0; i < tokens.Length; i++) ids[0, i + 1] = tokens[i] >= 0 ? tokens[i] : 4;

        var voice = new DenseTensor<float>([1, styleSize]);
        for (int i = 0; i < styleSize; i++) voice[0, i] = style[tokens.Length - 1, 0, i];

        var rate = new DenseTensor<float>(new[] { speed }, [1]);

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("tokens", ids),
            NamedOnnxValue.CreateFromTensor("style", voice),
            NamedOnnxValue.CreateFromTensor("speed", rate),
        };

        lock (_session)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var outputs = _session.Run(inputs, _session.OutputNames.Take(1).ToList(), _run);
            return outputs[0].AsTensor<float>().ToArray();
        }
    }

    public void Dispose()
    {
        lock (_session)
        {
            if (_disposed) return;
            _disposed = true;
            _run.Dispose();
            _session.Dispose();
        }
    }
}
