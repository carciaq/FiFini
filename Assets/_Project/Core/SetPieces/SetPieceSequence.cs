using System;
using System.Collections.Generic;
using Fifini.Core.Time;

namespace Fifini.Core.SetPieces
{
    /// <summary>
    /// State machine of one set piece, driven by simulated time:
    /// <c>Setup → Aim → RunUp → Contact → Flight → Result → Replay</c> (and back to Setup with <see cref="Reset"/>).
    /// <list type="bullet">
    /// <item>Setup / Aim: the user places the ball and picks the target (<see cref="BeginAim"/>); no time limit.</item>
    /// <item><see cref="RequestKick"/> → RunUp. The kicker (any implementation, also one without animation) calls
    /// <see cref="NotifyContact"/> when its foot meets the ball; after <see cref="RunUpTimeout"/> the contact is forced.</item>
    /// <item>Contact lasts <see cref="ContactDuration"/> (the frame where the ball is launched), then Flight.</item>
    /// <item>Flight ends with <see cref="ReportOutcome"/> or after <see cref="MaxFlightTime"/> (outcome from
    /// <see cref="TimeoutOutcome"/>).</item>
    /// <item>Result is shown for <see cref="ResultDuration"/>, then Replay, which stays until <see cref="Reset"/>.</item>
    /// </list>
    /// Calls made from inside an event handler (e.g. an instant kicker that calls <see cref="NotifyContact"/> from
    /// <see cref="RunUpStarted"/>) are queued and run after the current transition, so events always arrive in phase
    /// order. Register it with the simulation clock (it implements <see cref="ISimulated"/>) or call <see cref="Step"/>.
    /// Owned by workstream C2.
    /// </summary>
    public sealed class SetPieceSequence : ISimulated
    {
        /// <summary>Longest run-up before the contact is forced, s.</summary>
        public float RunUpTimeout = 5f;

        /// <summary>Time spent in Contact before Flight, s (0 = next step).</summary>
        public float ContactDuration = 0f;

        /// <summary>Longest flight before the result is forced, s.</summary>
        public float MaxFlightTime = 6f;

        /// <summary>How long the result is held before the replay, s.</summary>
        public float ResultDuration = 1.5f;

        /// <summary>Gives the outcome when the flight times out (default: <see cref="ShotOutcome.Wide"/>).</summary>
        public Func<ShotOutcome> TimeoutOutcome;

        public SequencePhase Phase { get; private set; } = SequencePhase.Setup;

        /// <summary>Simulated time when the current phase started.</summary>
        public float PhaseStartTime { get; private set; }

        /// <summary>Latest simulated time seen (Step or an explicit time argument).</summary>
        public float Now { get; private set; }

        public float TimeInPhase => Now - PhaseStartTime;

        /// <summary>Simulated time of the last contact (NaN before the first one).</summary>
        public float ContactTime { get; private set; } = float.NaN;

        public ShotOutcome Outcome { get; private set; } = ShotOutcome.None;

        /// <summary>True between RunUp and Result (a kick is being played).</summary>
        public bool Busy => Phase == SequencePhase.RunUp || Phase == SequencePhase.Contact || Phase == SequencePhase.Flight;

        /// <summary>(from, to, time) after every transition.</summary>
        public event Action<SequencePhase, SequencePhase, float> PhaseChanged;

        public event Action<float> AimStarted;
        public event Action<float> RunUpStarted;
        /// <summary>The foot meets the ball: launch it now. Argument: time; second: true if forced by the timeout.</summary>
        public event Action<float, bool> ContactReached;
        public event Action<float> FlightStarted;
        public event Action<ShotOutcome, float> ResultReached;
        public event Action<float> ReplayStarted;
        /// <summary>Back to Setup (after <see cref="Reset"/>).</summary>
        public event Action<float> SetupStarted;

        readonly Queue<Action> _pending = new Queue<Action>();
        bool _dispatching;

        // ---------------------------------------------------------------------------------------------------
        // Commands

        /// <summary>Setup → Aim (placement done). Ignored in other phases.</summary>
        public bool BeginAim(float? time = null)
        {
            Touch(time);
            if (Phase != SequencePhase.Setup) return false;
            Run(() => Go(SequencePhase.Aim));
            return true;
        }

        /// <summary>Setup/Aim → RunUp. From Setup it passes through Aim. Ignored while a kick is in progress.</summary>
        public bool RequestKick(float? time = null)
        {
            Touch(time);
            if (Phase != SequencePhase.Setup && Phase != SequencePhase.Aim) return false;
            Run(() =>
            {
                if (Phase == SequencePhase.Setup) Go(SequencePhase.Aim);
                Go(SequencePhase.RunUp);
            });
            return true;
        }

        /// <summary>The kicker's foot touched the ball (RunUp → Contact). Ignored in other phases.</summary>
        public bool NotifyContact(float? time = null)
        {
            Touch(time);
            if (Phase != SequencePhase.RunUp) return false;
            Run(() =>
            {
                if (Phase == SequencePhase.RunUp) EnterContact(false);
            });
            return true;
        }

        /// <summary>The shot is decided (Flight → Result; also accepted during Contact).</summary>
        public bool ReportOutcome(ShotOutcome outcome, float? time = null)
        {
            Touch(time);
            if (outcome == ShotOutcome.None) return false;
            if (Phase != SequencePhase.Flight && Phase != SequencePhase.Contact) return false;
            Run(() =>
            {
                if (Phase == SequencePhase.Contact) Go(SequencePhase.Flight);
                if (Phase == SequencePhase.Flight) EnterResult(outcome);
            });
            return true;
        }

        /// <summary>Back to Setup from any phase (clears the outcome).</summary>
        public void Reset(float? time = null)
        {
            Touch(time);
            Run(() =>
            {
                Outcome = ShotOutcome.None;
                Go(SequencePhase.Setup);
            });
        }

        /// <summary>Advances the timers (called by the simulation clock every fixed step).</summary>
        public void Step(float dt, float time)
        {
            Now = time;
            Run(CheckTimers);
        }

        // ---------------------------------------------------------------------------------------------------

        void Touch(float? time)
        {
            if (time.HasValue) Now = time.Value;
        }

        void CheckTimers()
        {
            switch (Phase)
            {
                case SequencePhase.RunUp:
                    if (TimeInPhase >= RunUpTimeout) EnterContact(true);
                    break;
                case SequencePhase.Contact:
                    if (TimeInPhase >= ContactDuration) Go(SequencePhase.Flight);
                    break;
                case SequencePhase.Flight:
                    if (TimeInPhase >= MaxFlightTime)
                    {
                        var o = TimeoutOutcome != null ? TimeoutOutcome() : ShotOutcome.Wide;
                        EnterResult(o == ShotOutcome.None ? ShotOutcome.Wide : o);
                    }
                    break;
                case SequencePhase.Result:
                    if (TimeInPhase >= ResultDuration) Go(SequencePhase.Replay);
                    break;
            }
        }

        void EnterContact(bool forced)
        {
            ContactTime = Now;
            Go(SequencePhase.Contact, () => ContactReached?.Invoke(Now, forced));
        }

        void EnterResult(ShotOutcome outcome)
        {
            Outcome = outcome;
            Go(SequencePhase.Result, () => ResultReached?.Invoke(outcome, Now));
        }

        /// <summary>Runs <paramref name="action"/> now, or after the current transition if called from an event handler.</summary>
        void Run(Action action)
        {
            if (_dispatching)
            {
                _pending.Enqueue(action);
                return;
            }
            _dispatching = true;
            try
            {
                action();
                while (_pending.Count > 0) _pending.Dequeue()();
            }
            finally
            {
                _dispatching = false;
                _pending.Clear();
            }
        }

        void Go(SequencePhase to, Action specific = null)
        {
            var from = Phase;
            Phase = to;
            PhaseStartTime = Now;
            PhaseChanged?.Invoke(from, to, Now);
            if (specific != null) { specific(); return; }
            switch (to)
            {
                case SequencePhase.Setup: SetupStarted?.Invoke(Now); break;
                case SequencePhase.Aim: AimStarted?.Invoke(Now); break;
                case SequencePhase.RunUp: RunUpStarted?.Invoke(Now); break;
                case SequencePhase.Flight: FlightStarted?.Invoke(Now); break;
                case SequencePhase.Replay: ReplayStarted?.Invoke(Now); break;
            }
        }
    }
}
