namespace TheKrystalShip.Speech.Engine;

/// <summary>
/// Where the engine reports that a part of a host's voice has stopped working, or started again.
/// </summary>
/// <remarks>
/// <para>
/// <b>Degradation, not lifecycle.</b> The engine says nothing about starting or stopping — a host
/// knows when its own process began. What it cannot know from outside is the difference between a
/// model that loaded and one that did not, or between a model on the card and the same model on the
/// processor, which is the same answer arriving forty times slower. Both are invisible to every
/// surface waiting on the socket, so they are reported here.
/// </para>
/// <para>
/// A host that has nowhere to put this implements it as nothing. The engine logs either way.
/// </para>
/// </remarks>
public interface ISpeechHealth
{
    /// <summary>Reports that a component is impaired, with a reason worth reading.</summary>
    void MarkDegraded(string component, string detail);

    /// <summary>Reports that a component is working again.</summary>
    void MarkRecovered(string component);
}

/// <summary>An <see cref="ISpeechHealth"/> for a host with nowhere to report to.</summary>
public sealed class NullSpeechHealth : ISpeechHealth
{
    /// <summary>The one instance; it holds nothing.</summary>
    public static readonly NullSpeechHealth Instance = new();

    private NullSpeechHealth() { }

    /// <inheritdoc />
    public void MarkDegraded(string component, string detail) { }

    /// <inheritdoc />
    public void MarkRecovered(string component) { }
}
