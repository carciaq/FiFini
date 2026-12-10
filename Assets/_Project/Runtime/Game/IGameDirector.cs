using System;
using Fifini.Core.Game;

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// The runtime side of a run (implemented by G2c's <c>GameDirector</c>): owns the <see cref="IGameSession"/>,
    /// places ball, kicker, keeper and wall for each shot, turns the swipe into a kick and reports outcomes.
    /// HUD (G3a), cameras (G2d) and feel (G3b) read <see cref="Session"/> and its events only.
    /// </summary>
    public interface IGameDirector
    {
        IGameSession Session { get; }

        /// <summary>True while the game is paused (simulation and input frozen). Not a <see cref="GamePhase"/>.</summary>
        bool Paused { get; set; }

        void StartRun();
        void ReturnToMenu();
    }

    /// <summary>Where other components find the director (set by the director in OnEnable, cleared in OnDisable).</summary>
    public static class GameDirectorLocator
    {
        public static IGameDirector Current { get; private set; }

        /// <summary>Raised when <see cref="Current"/> changes (may be null).</summary>
        public static event Action<IGameDirector> Changed;

        public static void Set(IGameDirector director)
        {
            if (ReferenceEquals(Current, director)) return;
            Current = director;
            Changed?.Invoke(director);
        }

        /// <summary>Clears <see cref="Current"/> only if it is still <paramref name="director"/>.</summary>
        public static void Clear(IGameDirector director)
        {
            if (!ReferenceEquals(Current, director)) return;
            Current = null;
            Changed?.Invoke(null);
        }
    }
}
