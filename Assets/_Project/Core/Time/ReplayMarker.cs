namespace Fifini.Core.Time
{
    /// <summary>What happened at a <see cref="ReplayMarker"/>.</summary>
    public enum ReplayMarkerKind { Kick, NetContact, Bounce, Custom }

    /// <summary>A moment worth jumping to on the replay timeline (simulated time, s).</summary>
    public readonly struct ReplayMarker
    {
        public readonly float Time;
        public readonly ReplayMarkerKind Kind;
        public readonly string Label;

        public ReplayMarker(float time, ReplayMarkerKind kind, string label = null)
        {
            Time = time;
            Kind = kind;
            Label = label;
        }

        public override string ToString() => $"{Kind} @ {Time:F3}s{(string.IsNullOrEmpty(Label) ? "" : " (" + Label + ")")}";
    }
}
