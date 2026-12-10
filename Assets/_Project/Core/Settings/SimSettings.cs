using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;

namespace Fifini.Core.Settings
{
    public enum SimQuality { Low, High }

    /// <summary>
    /// Single source of truth for every tweakable parameter. The game writes here; systems read from here every step.
    /// </summary>
    public sealed class SimSettings
    {
        // Physics
        public readonly PhysicsEnvironment Physics;
        public readonly WindSettings Wind = new WindSettings();
        public BallParams Ball = new BallParams();

        // Cloth materials
        public ClothSettings Flag = ClothPresets.NylonFlag();
        public ClothSettings Net = ClothPresets.GoalNet();
        public ClothSettings Shirt = ClothPresets.CottonShirt();

        // Time
        /// <summary>1 = real time; 0.1–1 slow motion.</summary>
        public float TimeScale = 1f;
        public bool Paused;

        // Set piece
        public SetPieceConfig SetPiece = new SetPieceConfig();

        // Rendering
        public SimQuality Quality = SimQuality.High;

        /// <summary>Grass blades per m² near the camera.</summary>
        public float GrassDensity = 600f;

        public SimSettings()
        {
            Physics = new PhysicsEnvironment(new NoiseWindField(Wind));
        }
    }
}
