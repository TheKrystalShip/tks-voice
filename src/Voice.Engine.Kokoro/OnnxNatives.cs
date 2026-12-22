using System.Runtime.InteropServices;

namespace TheKrystalShip.Voice.Engine.Kokoro;

/// <summary>Where the ONNX Runtime's native library is on this host.</summary>
internal static class OnnxNatives
{
    /// <summary>
    /// Teaches the ONNX Runtime's P/Invokes where their library actually is on this host.
    /// </summary>
    /// <remarks>
    /// ONNX imports the literal name <c>onnxruntime.dll</c> on every platform, and .NET's default
    /// probing appends rather than replaces: it tries <c>onnxruntime.dll.so</c> and
    /// <c>libonnxruntime.dll.so</c> and never <c>libonnxruntime.so</c>, which is what is actually
    /// shipped. An ordinary publish papers over that with the RID asset mapping out of deps.json; a
    /// single-file one does not, and the symptom is a daemon that reports having no synthesiser while
    /// the library sits beside it.
    /// </remarks>
    static OnnxNatives()
    {
        NativeLibrary.SetDllImportResolver(
            typeof(Microsoft.ML.OnnxRuntime.SessionOptions).Assembly,
            (name, _, _) =>
            {
                if (!name.StartsWith("onnxruntime", StringComparison.OrdinalIgnoreCase))
                    return IntPtr.Zero;

                string library = $"lib{Path.GetFileNameWithoutExtension(name)}.so";
                string beside = Path.Combine(AppContext.BaseDirectory, library);

                // Beside the binary first, then however the host resolves it — a packaged install may
                // well have it on the loader path instead.
                if (NativeLibrary.TryLoad(beside, out IntPtr handle)) return handle;
                return NativeLibrary.TryLoad(library, out handle) ? handle : IntPtr.Zero;
            });
    }

    /// <summary>
    /// Has the resolver in place. A resolver is registered once for an assembly and a second one throws, so
    /// every synthesiser in the process comes through here.
    /// </summary>
    public static void Resolve()
    {
    }
}
