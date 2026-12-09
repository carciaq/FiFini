namespace Fifini.Core.Time
{
    /// <summary>
    /// Optional hook around every system step of <see cref="SimClock"/> (set <see cref="SimClock.StepObserver"/>).
    /// The runtime uses it to wrap each simulation in a Unity ProfilerMarker and to time it for the HUD and the
    /// benchmark, without the systems knowing. Implementations must not allocate and must not throw.
    /// Owned by Stage D (integration).
    /// </summary>
    public interface ISimStepObserver
    {
        void BeforeStep(ISimulated system);
        void AfterStep(ISimulated system);
    }
}
