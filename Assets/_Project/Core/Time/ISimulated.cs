namespace Fifini.Core.Time
{
    /// <summary>Anything advanced by the <see cref="SimClock"/> at a fixed timestep.</summary>
    public interface ISimulated
    {
        /// <param name="dt">Fixed step in simulated seconds (already includes slow motion).</param>
        /// <param name="time">Simulated time at the start of the step.</param>
        void Step(float dt, float time);
    }
}
