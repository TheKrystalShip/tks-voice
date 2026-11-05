using Microsoft.Extensions.Logging;

using TheKrystalShip.Gpu;
using TheKrystalShip.Speech.Engine;

namespace TheKrystalShip.Speech.Daemon;

/// <summary>
/// Shares the host's card with the other services that use it, through the GPU lease broker.
/// </summary>
/// <remarks>
/// <b>The broker is optional.</b> With none on the host, <see cref="GpuClient"/> grants every job at once,
/// so this daemon behaves as it would alone. Each piece of work that needs the models is a ticket of the
/// <c>voice</c> tenant; the memory it asks for is the measured peak of recognising and speaking at the
/// same time, so the two share one hold.
/// </remarks>
internal sealed class GpuSpeechCard(GpuClient client, int budgetMiB) : ISpeechCard, IAsyncDisposable
{
    /// <summary>The tenant id the broker's settings declare for this daemon.</summary>
    public const string Tenant = "voice";

    /// <inheritdoc/>
    public bool Arbitrated => true;

    /// <inheritdoc/>
    public async ValueTask<IAsyncDisposable> BeginAsync(string job, CancellationToken cancellationToken) =>
        await client.AcquireAsync(job, budgetMiB, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public void OnReleasing(Func<CancellationToken, Task> release) =>
        client.Releasing = (_, cancellationToken) => release(cancellationToken);

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => client.DisposeAsync();

    /// <summary>The card this daemon shares, or null for a daemon that does not use the card.</summary>
    public static GpuSpeechCard? For(SpeechOptions options, ILoggerFactory loggers)
    {
        if (string.IsNullOrWhiteSpace(options.GpuSocketPath) || !(options.UseGpu || options.SpeakUseGpu)) return null;

        var client = new GpuClient(
            new GpuClientOptions { SocketPath = options.GpuSocketPath, Tenant = Tenant },
            loggers.CreateLogger<GpuClient>());

        return new GpuSpeechCard(client, options.GpuBudgetMiB);
    }
}
