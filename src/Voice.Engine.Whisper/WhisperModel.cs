using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using Whisper.net;

namespace TheKrystalShip.Voice.Engine.Whisper;

/// <summary>What one pass is run with. What is not named here is as whisper.cpp has it.</summary>
/// <param name="Prompt">Names to expect; empty for none.</param>
/// <param name="AudioContextFrames">How much of the thirty-second window is encoded, at fifty frames a second; 0 for all of it.</param>
/// <param name="Retries">Whether an unclear reading is tried again at higher temperatures, which are the passes of several seconds.</param>
/// <param name="MaxTokens">The most tokens of a segment; 0 for no limit.</param>
/// <param name="SingleSegment">Everything is one segment.</param>
/// <param name="TokenTimes">Each token is placed in time.</param>
internal readonly record struct WhisperPass(
    string Prompt = "", int AudioContextFrames = 0, bool Retries = true, int MaxTokens = 0, bool SingleSegment = false, bool TokenTimes = false);

/// <summary>
/// A whisper model, called through whisper.cpp's own interface. Whisper.net finds and loads the native library, and nothing more: its processor makes
/// and frees whisper's working state for every pass, and this keeps it.
/// </summary>
/// <remarks>
/// Not safe to use from two threads. The parameters are written at their places in the native structure, which <see cref="Check"/> holds against the
/// library that was loaded: one built from another whisper.cpp is refused in place of being told nonsense.
/// </remarks>
internal sealed unsafe class WhisperModel : IDisposable
{
    // whisper_full_params and whisper_context_params, passed by value.
    [StructLayout(LayoutKind.Explicit, Size = 304)]
    private struct FullParams
    {
        [FieldOffset(4)] public int Threads;
        [FieldOffset(8)] public int MostContext;
        [FieldOffset(21)] public byte NoContext;
        [FieldOffset(23)] public byte SingleSegment;
        [FieldOffset(24)] public byte PrintSpecial;
        [FieldOffset(25)] public byte PrintProgress;
        [FieldOffset(26)] public byte PrintRealtime;
        [FieldOffset(27)] public byte PrintTimestamps;
        [FieldOffset(28)] public byte TokenTimestamps;
        [FieldOffset(48)] public int MaxTokens;
        [FieldOffset(56)] public int AudioContext;
        [FieldOffset(72)] public byte* Prompt;
        [FieldOffset(104)] public byte* Language;
        [FieldOffset(128)] public float TemperatureStep;
        [FieldOffset(132)] public float EntropyLimit;
        [FieldOffset(140)] public float NoSpeechLimit;
        [FieldOffset(144)] public int BestOf;
        [FieldOffset(208)] public delegate* unmanaged<void*, byte> Abort;
        [FieldOffset(216)] public void* AbortData;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct ContextParams
    {
        [FieldOffset(0)] public byte UseGpu;
        [FieldOffset(1)] public byte FlashAttention;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct TokenData
    {
        [FieldOffset(24)] public long Start;
        [FieldOffset(32)] public long End;
    }

    private const int Greedy = 0;

    private readonly nint _library;
    private readonly nint _context;
    private readonly byte[] _english = "en\0"u8.ToArray();
    private nint _state;

    /// <summary>Loads the native library, if it is not yet, and the model.</summary>
    /// <param name="modelPath">The model's file.</param>
    /// <param name="useGpu">Whether the model goes to a card, where the library that was loaded knows one.</param>
    /// <param name="flashAttention">Whether attention is worked out in one fused pass.</param>
    /// <param name="nativeLibraryPath">The library a host built itself; empty for the one Whisper.net chose.</param>
    /// <exception cref="InvalidOperationException">There is no library, it is another version's, or the model does not load.</exception>
    public WhisperModel(string modelPath, bool useGpu, bool flashAttention, string nativeLibraryPath = "")
    {
        _library = Library(nativeLibraryPath);
        Check(_library);

        var defaults = ((delegate* unmanaged<ContextParams*>)Export("whisper_context_default_params_by_ref"))();
        ContextParams parameters = *defaults;
        ((delegate* unmanaged<ContextParams*, void>)Export("whisper_free_context_params"))(defaults);
        parameters.UseGpu = Flag(useGpu);
        parameters.FlashAttention = Flag(flashAttention);

        fixed (byte* path = Encoding.UTF8.GetBytes(modelPath + '\0'))
            _context = ((delegate* unmanaged<byte*, ContextParams, nint>)Export("whisper_init_from_file_with_params_no_state"))(path, parameters);
        if (_context == 0) throw new InvalidOperationException($"whisper could not load {modelPath}");
    }

    /// <summary>Whether the working state stands, so that a pass takes no more memory of the card.</summary>
    public bool Ready => _state != 0;

    /// <summary>
    /// Runs one pass over 16 kHz mono samples and answers its text and, with <see cref="WhisperPass.TokenTimes"/>, its tokens.
    /// </summary>
    /// <exception cref="OperationCanceledException">It was cut short.</exception>
    /// <exception cref="InvalidOperationException">whisper could not run it.</exception>
    public (string Text, List<SpokenToken> Tokens) Run(ReadOnlySpan<float> samples, WhisperPass pass, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_state == 0)
            _state = ((delegate* unmanaged<nint, nint>)Export("whisper_init_state"))(_context);
        if (_state == 0) throw new InvalidOperationException("whisper could not make its working state");

        FullParams parameters = Defaults(_library);
        parameters.PrintSpecial = parameters.PrintProgress = parameters.PrintRealtime = parameters.PrintTimestamps = 0;
        parameters.NoContext = 1;
        parameters.SingleSegment = Flag(pass.SingleSegment);
        parameters.TokenTimestamps = Flag(pass.TokenTimes);
        parameters.MaxTokens = pass.MaxTokens;
        parameters.AudioContext = pass.AudioContextFrames;
        if (!pass.Retries) parameters.TemperatureStep = 0;

        int cut = 0;
        parameters.Abort = &Aborted;
        parameters.AbortData = &cut;
        nint flag = (nint)(&cut);
        int result;
        using (ct.Register(() => Volatile.Write(ref *(int*)flag, 1)))
        fixed (byte* language = _english, prompt = pass.Prompt.Length == 0 ? null : Encoding.UTF8.GetBytes(pass.Prompt + '\0'))
        fixed (float* audio = samples)
        {
            parameters.Language = language;
            parameters.Prompt = prompt;
            result = ((delegate* unmanaged<nint, nint, FullParams, float*, int, int>)Export("whisper_full_with_state"))(_context, _state, parameters, audio, samples.Length);
        }

        if (result != 0)
        {
            // It frees the state itself when it cannot grow it.
            const int freed = -7;
            if (result == freed) _state = 0;
            Rest();
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"whisper answered {result}");
        }

        return Said(pass.TokenTimes);
    }

    private (string, List<SpokenToken>) Said(bool times)
    {
        var text = new StringBuilder();
        var tokens = new List<SpokenToken>();
        int segments = ((delegate* unmanaged<nint, int>)Export("whisper_full_n_segments_from_state"))(_state);
        for (int i = 0; i < segments; i++)
        {
            text.Append(Marshal.PtrToStringUTF8(((delegate* unmanaged<nint, int, nint>)Export("whisper_full_get_segment_text_from_state"))(_state, i)));
            if (!times) continue;
            int count = ((delegate* unmanaged<nint, int, int>)Export("whisper_full_n_tokens_from_state"))(_state, i);
            for (int j = 0; j < count; j++)
            {
                string? word = Marshal.PtrToStringUTF8(((delegate* unmanaged<nint, nint, int, int, nint>)Export("whisper_full_get_token_text_from_state"))(_context, _state, i, j));
                TokenData data = ((delegate* unmanaged<nint, int, int, TokenData>)Export("whisper_full_get_token_data_from_state"))(_state, i, j);
                // whisper counts time in hundredths of a second.
                tokens.Add(new SpokenToken(word ?? "", (int)data.Start * 10, (int)data.End * 10));
            }
        }

        return (text.ToString(), tokens);
    }

    /// <summary>Gives the working state back; the next pass makes it anew.</summary>
    public void Rest()
    {
        if (_state != 0) ((delegate* unmanaged<nint, void>)Export("whisper_free_state"))(_state);
        _state = 0;
    }

    public void Dispose()
    {
        Rest();
        ((delegate* unmanaged<nint, void>)Export("whisper_free"))(_context);
    }

    /// <summary>
    /// The library this process has whisper from. Whisper.net loads it with all it rests on, and asking the system for it by name then answers that one.
    /// </summary>
    internal static nint Library(string path)
    {
        if (WhisperFactory.GetRuntimeInfo() is null) throw new InvalidOperationException("no whisper library could be loaded");
        string name = path.Length > 0 && File.Exists(path) ? path : OperatingSystem.IsWindows() ? "whisper.dll" : OperatingSystem.IsMacOS() ? "libwhisper.1.dylib" : "libwhisper.so.1";
        return NativeLibrary.Load(name);
    }

    /// <summary>Holds the places of the parameters against the values the library itself fills in.</summary>
    /// <exception cref="InvalidOperationException">They stand elsewhere: the library is built from a whisper.cpp this was not written for.</exception>
    internal static void Check(nint library)
    {
        FullParams p = Defaults(library);
        if (p.MostContext != 16384 || p.NoContext != 1 || p.PrintTimestamps != 1 || p.TemperatureStep != 0.2f || p.EntropyLimit != 2.4f || p.NoSpeechLimit != 0.6f || p.BestOf != 5
            || p.Threads is < 1 or > 4 || p.AudioContext != 0 || p.Prompt != null || Marshal.PtrToStringUTF8((nint)p.Language) != "en" || p.Abort != null)
            throw new InvalidOperationException("the whisper library is built from a version whose parameters are laid out differently");
    }

    private static FullParams Defaults(nint library)
    {
        var defaults = ((delegate* unmanaged<int, FullParams*>)NativeLibrary.GetExport(library, "whisper_full_default_params_by_ref"))(Greedy);
        FullParams copy = *defaults;
        ((delegate* unmanaged<FullParams*, void>)NativeLibrary.GetExport(library, "whisper_free_params"))(defaults);
        return copy;
    }

    private nint Export(string name) => NativeLibrary.GetExport(_library, name);

    private static byte Flag(bool on) => on ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte Aborted(void* cut) => Flag(Volatile.Read(ref *(int*)cut) != 0);
}
