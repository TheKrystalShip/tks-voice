using System.Runtime.InteropServices;
using System.Text;

namespace TheKrystalShip.Voice.Engine.Sherpa;

/// <summary>
/// sherpa-onnx's offline recogniser, called through its C interface by the places of its structures.
/// </summary>
/// <remarks>
/// <para>
/// <b>Bound to one version.</b> The configuration is passed as one structure whose layout is sherpa-onnx's own, and a library
/// built from another version lays it out differently, so one that is not <see cref="Version"/> is refused rather than handed
/// a structure it would misread. The places are those of the 2.0.4 header on 64-bit systems, where they are the same on
/// Linux and Windows.
/// </para>
/// <para>
/// <b>Its own ONNX Runtime beside it.</b> The library is built against one ONNX Runtime and asks for that version's symbols by
/// name, so it keeps the runtime it came with, in its folder, apart from any other runtime the process has loaded. It is
/// loaded by path, with no <c>DllImport</c>, so a single-file program needs nothing to find it.
/// </para>
/// </remarks>
internal sealed unsafe class SherpaNatives
{
    /// <summary>The sherpa-onnx release the structures below are laid out for.</summary>
    public const string Version = "2.0.4";

    /// <summary>The library's file name on this system.</summary>
    public static string FileName =>
        OperatingSystem.IsWindows() ? "sherpa-onnx-c-api.dll"
        : OperatingSystem.IsMacOS() ? "libsherpa-onnx-c-api.dylib"
        : "libsherpa-onnx-c-api.so";

    // SherpaOnnxOfflineRecognizerConfig: the fields a transducer with hotwords sets, at their places; the rest zero, which the
    // library reads as its defaults.
    [StructLayout(LayoutKind.Explicit, Size = 640)]
    internal struct RecognizerConfig
    {
        [FieldOffset(0)] public int SampleRate;
        [FieldOffset(4)] public int FeatureDim;
        [FieldOffset(8)] public byte* Encoder;
        [FieldOffset(16)] public byte* Decoder;
        [FieldOffset(24)] public byte* Joiner;
        [FieldOffset(104)] public byte* Tokens;
        [FieldOffset(112)] public int Threads;
        [FieldOffset(120)] public byte* Provider;
        [FieldOffset(128)] public byte* ModelType;
        [FieldOffset(136)] public byte* ModelingUnit;
        [FieldOffset(144)] public byte* BpeVocab;
        [FieldOffset(544)] public byte* DecodingMethod;
        [FieldOffset(552)] public int MaxActivePaths;
        [FieldOffset(568)] public float HotwordsScore;
    }

    // SherpaOnnxOfflineRecognizerResult: the text, and each token with the time it starts, in seconds.
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct RecognizerResult
    {
        [FieldOffset(0)] public byte* Text;
        [FieldOffset(8)] public float* Timestamps;
        [FieldOffset(16)] public int Count;
        [FieldOffset(32)] public byte** Tokens;
    }

    private readonly nint _library;

    private SherpaNatives(nint library) => _library = library;

    /// <summary>The library in <paramref name="folder"/>.</summary>
    /// <exception cref="InvalidOperationException">It is missing, will not load, or is another version.</exception>
    public static SherpaNatives Load(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) throw new InvalidOperationException($"no sherpa-onnx library at '{path}'");

        var natives = new SherpaNatives(NativeLibrary.Load(path));
        string version = natives.LoadedVersion;
        if (version != Version)
            throw new InvalidOperationException($"the sherpa-onnx library at '{path}' is {version}; this recogniser is written for {Version}");
        return natives;
    }

    /// <summary>The version of the library that loaded.</summary>
    public string LoadedVersion => Marshal.PtrToStringUTF8(((delegate* unmanaged<nint>)Export("SherpaOnnxGetVersionStr"))()) ?? "";

    /// <summary>The ONNX Runtime the library is running on.</summary>
    public string OnnxRuntimeVersion =>
        Marshal.PtrToStringUTF8(((delegate* unmanaged<nint>)Export("SherpaOnnxGetOnnxruntimeVersionStr"))()) ?? "";

    /// <summary>Makes a recogniser; zero when the library could not.</summary>
    public nint CreateRecognizer(RecognizerConfig* config) =>
        ((delegate* unmanaged<RecognizerConfig*, nint>)Export("SherpaOnnxCreateOfflineRecognizer"))(config);

    public void DestroyRecognizer(nint recognizer) =>
        ((delegate* unmanaged<nint, void>)Export("SherpaOnnxDestroyOfflineRecognizer"))(recognizer);

    /// <summary>
    /// Decodes one clip, with <paramref name="hotwords"/> (joined by <c>/</c>) preferred, or none when it is empty, and hands
    /// the result to <paramref name="read"/> before it is freed.
    /// </summary>
    public T Decode<T>(nint recognizer, ReadOnlySpan<float> samples, string hotwords, Func<nint, T> read)
    {
        nint stream;
        if (hotwords.Length == 0)
        {
            stream = ((delegate* unmanaged<nint, nint>)Export("SherpaOnnxCreateOfflineStream"))(recognizer);
        }
        else
        {
            fixed (byte* words = Encoding.UTF8.GetBytes(hotwords + '\0'))
                stream = ((delegate* unmanaged<nint, byte*, nint>)Export("SherpaOnnxCreateOfflineStreamWithHotwords"))(recognizer, words);
        }

        if (stream == 0) throw new InvalidOperationException("sherpa-onnx could not make a stream");
        try
        {
            fixed (float* audio = samples)
                ((delegate* unmanaged<nint, int, float*, int, void>)Export("SherpaOnnxAcceptWaveformOffline"))(stream, 16000, audio, samples.Length);
            ((delegate* unmanaged<nint, nint, void>)Export("SherpaOnnxDecodeOfflineStream"))(recognizer, stream);

            nint result = (nint)((delegate* unmanaged<nint, RecognizerResult*>)Export("SherpaOnnxGetOfflineStreamResult"))(stream);
            if (result == 0) throw new InvalidOperationException("sherpa-onnx gave no result");
            try
            {
                return read(result);
            }
            finally
            {
                ((delegate* unmanaged<nint, void>)Export("SherpaOnnxDestroyOfflineRecognizerResult"))(result);
            }
        }
        finally
        {
            ((delegate* unmanaged<nint, void>)Export("SherpaOnnxDestroyOfflineStream"))(stream);
        }
    }

    /// <summary>A result's text.</summary>
    public static string Text(nint result) => Marshal.PtrToStringUTF8((nint)((RecognizerResult*)result)->Text) ?? "";

    /// <summary>A result's tokens and the second each starts at.</summary>
    public static List<(string Token, float Start)> Tokens(nint result)
    {
        var r = (RecognizerResult*)result;
        var tokens = new List<(string, float)>(Math.Max(0, r->Count));
        for (int i = 0; i < r->Count && r->Tokens != null; i++)
        {
            string token = Marshal.PtrToStringUTF8((nint)r->Tokens[i]) ?? "";
            float start = r->Timestamps == null ? 0 : r->Timestamps[i];
            tokens.Add((token, start));
        }

        return tokens;
    }

    private nint Export(string name) => NativeLibrary.GetExport(_library, name);
}
