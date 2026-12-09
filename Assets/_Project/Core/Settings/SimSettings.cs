using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;

namespace Fifini.Core.Settings
{
    public enum ShadingMode { Flat, Gouraud, Phong, Pbr }

    public enum FocusTarget { Full, Flag, Net, Player, Ball, Grass }

    [System.Flags]
    public enum DebugOverlay
    {
        None = 0,
        Wireframe = 1 << 0,
        Springs = 1 << 1,
        PinnedParticles = 1 << 2,
        Normals = 1 << 3,
        WindVectors = 1 << 4,
        BallForces = 1 << 5,
        Trajectory = 1 << 6,
        SolverTrials = 1 << 7,
        Colliders = 1 << 8,
        Skeleton = 1 << 9,
    }

    public enum QualityLevel { Low, High }

    /// <summary>
    /// Single source of truth for every user-tweakable parameter. The UI writes here; systems read from here.
    /// The Unity side wraps it in a ScriptableObject / component (workstream B6) without duplicating fields.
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

        // Rendering / presentation
        public ShadingMode Shading = ShadingMode.Pbr;
        public FocusTarget Focus = FocusTarget.Full;
        public DebugOverlay Overlays = DebugOverlay.None;
        public QualityLevel Quality = QualityLevel.High;

        /// <summary>Grass blades per m² near the camera.</summary>
        public float GrassDensity = 600f;

        public SimSettings()
        {
            Physics = new PhysicsEnvironment(new NoiseWindField(Wind));
        }

        public bool Has(DebugOverlay overlay) => (Overlays & overlay) != 0;
    }
}
