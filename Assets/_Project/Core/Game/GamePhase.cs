namespace Fifini.Core.Game
{
    /// <summary>
    /// Where a run is. Run states (<see cref="Menu"/>, <see cref="LevelIntro"/>, <see cref="LevelComplete"/>,
    /// <see cref="LevelFailed"/>, <see cref="GameOver"/>) belong to the rules (<see cref="IGameSession"/>); the shot
    /// states (<see cref="Aim"/> → <see cref="RunUp"/> → <see cref="Flight"/> → <see cref="Result"/>) are reported by
    /// the runtime director. Pausing is a separate flag, not a phase. Cameras and HUD react to phase changes.
    /// </summary>
    public enum GamePhase
    {
        Menu,
        LevelIntro,
        Aim,
        RunUp,
        Flight,
        Result,
        LevelComplete,
        LevelFailed,
        GameOver,
    }
}
