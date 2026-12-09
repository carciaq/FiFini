using Fifini.Core.Settings;

namespace Fifini.Core.Focus
{
    /// <summary>Static text of one info card: technique name, key equations (plain text) and presentation section.</summary>
    public sealed class FocusCardText
    {
        public FocusCardText(FocusTarget target, string title, string technique, string[] equations, string section)
        {
            Target = target;
            Title = title;
            Technique = technique;
            Equations = equations;
            Section = section;
        }

        public FocusTarget Target { get; }
        public string Title { get; }
        public string Technique { get; }
        public string[] Equations { get; }

        /// <summary>Where the technique is explained in the presentation (PLAN phase / step).</summary>
        public string Section { get; }
    }

    /// <summary>The info-card texts of the focus modes (step 49). Full view has no card.</summary>
    public static class FocusCards
    {
        static readonly FocusCardText[] Cards =
        {
            null,
            new FocusCardText(FocusTarget.Flag, "Corner flag", "Mass-spring cloth · Verlet + constraint iterations",
                new[]
                {
                    "Verlet: x' = x + (1 − k_d)(x − x_prev) + a·Δt²",
                    "springs: k iterations of |p_a − p_b| → L₀ (stiffness s)",
                    "aero per triangle: drag along n + lift, v_rel = v − wind",
                    "wind: f(x,t) = d · speed · max(0, 1 + turb · fbm(x', t))",
                },
                "Presentation · Cloth I: flag (PLAN phase 1 steps 8–9, phase 3)"),
            new FocusCardText(FocusTarget.Net, "Goal net", "Cloth with sphere collisions and momentum transfer",
                new[]
                {
                    "contact: particle pushed out of the ball sphere (and faces)",
                    "momentum: J = Σ m_p Δv_p  →  ball gets −J (conservation)",
                    "rebound ≤ (1 − absorption) · incoming normal speed",
                    "friction: |J_t| ≤ μ |J_n|  (Coulomb)",
                },
                "Presentation · Cloth II: net & collisions (PLAN phase 1 step 10, phase 3)"),
            new FocusCardText(FocusTarget.Player, "Kicker", "Skinned character + IK, simulated shirt",
                new[]
                {
                    "two-bone IK: cos θ = (a² + b² − c²) / 2ab",
                    "shirt: |x − x_skin| ≤ d_max  (max-distance constraint)",
                    "limbs: capsule colliders follow the bones every step",
                },
                "Presentation · Player & shirt (PLAN phase 6 steps 34–38)"),
            new FocusCardText(FocusTarget.Ball, "Ball flight", "Rigid sphere: gravity, quadratic drag, Magnus",
                new[]
                {
                    "F_drag   = −½ ρ C_d A |v_rel| v_rel,  v_rel = v − wind",
                    "F_magnus = ½ ρ C_L A |v|² · dir(ω × v),  C_L = S / (2 + 1/(rω/|v|))",
                    "m dv/dt  = m g + F_drag + F_magnus",
                    "spin:    dω/dt = −k ω",
                },
                "Presentation · Ball physics & shot solver (PLAN phase 1 steps 11–12, phase 4)"),
            new FocusCardText(FocusTarget.Grass, "Grass", "GPU blades bent by the shared wind field",
                new[]
                {
                    "bend: b = B_max (1 − exp(−k |v|² / stiffness)) along v",
                    "sway: v = w(t) + o (w(t) − w(t − lag))",
                    "trample: a ← a · exp(−Δt / τ), stamped by ball and feet",
                },
                "Presentation · Grass & wind on the GPU (PLAN phase 5)"),
        };

        /// <summary>The card of a focus, or null for <see cref="FocusTarget.Full"/>.</summary>
        public static FocusCardText Get(FocusTarget target)
        {
            for (int i = 0; i < Cards.Length; i++)
                if (Cards[i] != null && Cards[i].Target == target) return Cards[i];
            return null;
        }
    }
}
