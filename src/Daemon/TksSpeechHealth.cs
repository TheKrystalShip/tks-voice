using Microsoft.Extensions.Logging;

using TheKrystalShip.Speech.Engine;

namespace TheKrystalShip.Speech.Daemon;

/// <summary>
/// Puts what the engine reports about this host's voice into the log, where journald carries it.
/// </summary>
/// <remarks>
/// The engine knows that a model failed to load, or that it loaded on the processor. This daemon
/// exits when idle and remembers nothing between wakes, so a fault is reported again on each wake it
/// recurs in and a recovery is reported by the first load that succeeds; <c>journalctl -p warning</c>
/// is the history.
/// </remarks>
internal sealed class TksSpeechHealth(ILogger logger) : ISpeechHealth
{
    public void MarkDegraded(string component, string detail) =>
        logger.LogWarning("Speech: {Component} degraded: {Detail}", component, detail);

    public void MarkRecovered(string component) =>
        logger.LogInformation("Speech: {Component} recovered", component);
}
