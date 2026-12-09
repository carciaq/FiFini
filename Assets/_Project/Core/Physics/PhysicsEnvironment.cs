using System.Numerics;
using Fifini.Core.Wind;

namespace Fifini.Core.Physics
{
    /// <summary>Global physical quantities shared by every simulated system (cloth, ball, grass).</summary>
    public sealed class PhysicsEnvironment
    {
        /// <summary>Gravity acceleration, m/s². Default Earth: (0, -9.81, 0).</summary>
        public Vector3 Gravity = new Vector3(0f, -9.81f, 0f);

        /// <summary>Air density ρ, kg/m³ (sea level ≈ 1.225).</summary>
        public float AirDensity = 1.225f;

        /// <summary>Global multiplier for air drag on every system (UI "Air drag" slider). 1 = physical.</summary>
        public float DragMultiplier = 1f;

        public IWindField Wind;

        public PhysicsEnvironment(IWindField wind = null) { Wind = wind; }

        public Vector3 WindAt(Vector3 p, float t) => Wind != null ? Wind.Sample(p, t) : Vector3.Zero;
    }
}
