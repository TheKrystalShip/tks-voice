using System.Runtime.InteropServices;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// Whether the card has the free video memory a recognition pass is about to take.
/// </summary>
/// <remarks>
/// <para>
/// Whisper builds its working state, a few hundred megabytes of compute buffers, for each pass and frees it
/// at the end. When the card cannot give those buffers, whisper hands back a null state and the managed
/// wrapper passes it straight on to the native pass, which dereferences it: the process dies of a
/// segmentation fault. Nothing in the process can catch that, so the pass is not started when the memory is
/// not there, and the request fails instead.
/// </para>
/// <para>
/// Reading the driver's own count of free memory is cheap and says nothing about who will ask next, so this
/// narrows the window and does not close it; what closes it is the daemon staying inside its lease. A host
/// with no readable card, or one running on the processor, never refuses.
/// </para>
/// </remarks>
internal sealed class CardRoom(Func<int?> freeMiB, int neededMiB)
{
    /// <summary>The video memory in MiB one recognition pass takes at its peak, measured.</summary>
    public const int PassMiB = 320;

    /// <summary>The card as the driver reports it, device 0; unknown when it cannot be read.</summary>
    public static CardRoom OfTheDriver { get; } = new(Nvml.FreeMiB, PassMiB);

    /// <summary>Whether a pass may start. <paramref name="free"/> is what the card had, when it could be read.</summary>
    public bool Enough(out int? free)
    {
        free = freeMiB();
        return free is null || free >= neededMiB;
    }

    /// <summary>What a pass needs, for the line that says why one was turned away.</summary>
    public int NeededMiB => neededMiB;

    private static class Nvml
    {
        private const string Library = "libnvidia-ml.so.1";
        private static readonly object Gate = new();
        private static IntPtr _device;
        private static bool _ready;
        private static bool _failed;

        public static int? FreeMiB()
        {
            lock (Gate)
            {
                if (_failed) return null;

                try
                {
                    if (!_ready)
                    {
                        if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0)
                        {
                            _failed = true;
                            return null;
                        }

                        _ready = true;
                    }

                    if (nvmlDeviceGetMemoryInfo(_device, out Memory memory) != 0) return null;
                    return (int)(memory.Free / (1024 * 1024));
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    _failed = true;
                    return null;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        [DllImport(Library)]
        private static extern int nvmlInit_v2();

        [DllImport(Library)]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport(Library)]
        private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);
    }
}
