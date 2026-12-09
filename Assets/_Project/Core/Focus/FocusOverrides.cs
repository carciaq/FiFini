using Fifini.Core.Settings;

namespace Fifini.Core.Focus
{
    /// <summary>
    /// Adds a focus mode's overlays on top of the user's own overlay choice and gives the user's choice back when the
    /// focus ends. While a focus is active the user may still toggle overlays: call <see cref="Sync"/> with the
    /// current value every frame so those changes are kept after leaving (a focus overlay the user switches off
    /// stays off for the rest of that focus).
    /// </summary>
    public sealed class FocusOverlayState
    {
        DebugOverlays _user;
        DebugOverlays _forced;      // bits added by the focus that the user did not have on
        DebugOverlays _lastWritten;

        public bool Active { get; private set; }

        /// <summary>The user's own overlays (what is restored on <see cref="Leave"/>).</summary>
        public DebugOverlays UserOverlays => Active ? _user : _lastWritten;

        /// <summary>Overlays currently added by the focus.</summary>
        public DebugOverlays Forced => Active ? _forced : DebugOverlays.None;

        /// <summary>Starts (or switches to) a focus. Returns the value to write to <c>SimSettings.Overlays</c>.</summary>
        public DebugOverlays Enter(DebugOverlays current, DebugOverlays focusOverlays)
        {
            DebugOverlays user = Active ? Leave(current) : current;
            _user = user;
            _forced = focusOverlays & ~user;
            _lastWritten = user | _forced;
            Active = true;
            return _lastWritten;
        }

        /// <summary>Records changes the user made while the focus was active. Returns the value to keep.</summary>
        public DebugOverlays Sync(DebugOverlays current)
        {
            if (!Active || current == _lastWritten) return current;
            _forced &= current;          // focus overlays the user switched off stay off
            _user = current & ~_forced;  // everything else is the user's choice
            _lastWritten = current;
            return current;
        }

        /// <summary>Ends the focus. Returns the user's own overlays to write back.</summary>
        public DebugOverlays Leave(DebugOverlays current)
        {
            if (!Active) return current;
            Sync(current);
            Active = false;
            _forced = DebugOverlays.None;
            _lastWritten = _user;
            return _user;
        }
    }

    /// <summary>
    /// Optional slow motion for close-ups: lowers <c>SimSettings.TimeScale</c> to the focus's factor and restores the
    /// previous value on leave, unless the user changed the slow-motion slider in between (then their value stays).
    /// </summary>
    public sealed class FocusTimeScaleState
    {
        float _previous = 1f;
        float _written = float.NaN;

        public bool Active { get; private set; }

        /// <summary>Returns the time scale to write. <paramref name="focusScale"/> ≥ 1 means "no slow motion".</summary>
        public float Enter(float current, float focusScale)
        {
            if (Active) current = Leave(current);
            _previous = current;
            if (focusScale >= 1f || current <= focusScale)
            {
                Active = false;
                _written = float.NaN;
                return current;
            }
            Active = true;
            _written = focusScale;
            return focusScale;
        }

        /// <summary>Returns the time scale to write when the focus ends.</summary>
        public float Leave(float current)
        {
            if (!Active) return current;
            Active = false;
            bool untouched = System.MathF.Abs(current - _written) < 1e-4f;
            _written = float.NaN;
            return untouched ? _previous : current;
        }
    }
}
