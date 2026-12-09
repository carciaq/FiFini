using System.Globalization;
using System.Text;
using Fifini.Core.Cloth;
using Fifini.Core.Settings;
using Fifini.Runtime.Replay;
using UnityEngine;

namespace Fifini.Runtime.Focus
{
    /// <summary>Formats the live parameter block of a focus info card from SimSettings and the running simulators.</summary>
    public static class FocusLiveValues
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Describe(FocusTarget focus, SimSettings s, FocusDirector director, ReplayController replay,
            StringBuilder sb)
        {
            sb.Clear();
            if (s == null) return "waiting for the simulation host…";

            switch (focus)
            {
                case FocusTarget.Flag:
                    ClothLines(sb, s.Flag, director != null && director.Flag != null ? director.Flag.Cloth : null);
                    WindLine(sb, s);
                    break;

                case FocusTarget.Net:
                    ClothLines(sb, s.Net, director != null && director.Net != null ? director.Net.Cloth : null);
                    Line(sb, "impact absorption", s.Net.ImpactAbsorption, "F2");
                    BallSpeedLine(sb, director);
                    break;

                case FocusTarget.Player:
                    if (director != null && director.Kicker != null)
                        sb.Append("kicker: ").Append(director.Kicker.name)
                          .Append(" (").Append(director.KickerSource).Append(")\n");
                    else
                        sb.Append("kicker: not in the scene yet — framing the penalty spot\n");
                    sb.Append("shirt preset: ").Append(s.Shirt.Name).Append('\n');
                    sb.Append("shirt stiffness struct/shear/bend: ").Append(F(s.Shirt.StructuralStiffness)).Append(" / ").Append(F(s.Shirt.ShearStiffness))
                      .Append(" / ").Append(F(s.Shirt.BendStiffness)).Append('\n');
                    Line(sb, "shirt iterations", s.Shirt.Iterations);
                    break;

                case FocusTarget.Ball:
                    BallLines(sb, s, director);
                    break;

                case FocusTarget.Grass:
                    Line(sb, "density (blades/m²)", s.GrassDensity, "F0");
                    var grass = director != null ? director.Grass : null;
                    if (grass != null)
                    {
                        Line(sb, "candidate blades", grass.CandidateBlades);
                        Line(sb, "visible chunks", grass.VisibleChunks);
                        Line(sb, "blade height (m)", grass.bladeHeight, "F3");
                        Line(sb, "trample recovery τ (s)", grass.recoveryTime, "F1");
                    }
                    else sb.Append("grass system: not in the scene\n");
                    WindLine(sb, s);
                    break;
            }

            sb.Append("time scale ").Append(F(s.TimeScale)).Append('×');
            if (s.Paused) sb.Append(" · paused");
            if (replay != null && replay.InReplay) sb.Append(" · REPLAY");
            return sb.ToString();
        }

        static void ClothLines(StringBuilder sb, ClothSettings c, ClothSystem cloth)
        {
            sb.Append("preset: ").Append(c.Name).Append('\n');
            sb.Append("stiffness struct/shear/bend: ").Append(F(c.StructuralStiffness)).Append(" / ")
              .Append(F(c.ShearStiffness)).Append(" / ").Append(F(c.BendStiffness)).Append('\n');
            Line(sb, "damping", c.Damping, "F2");
            Line(sb, "iterations", c.Iterations);
            sb.Append("drag / lift coeff.: ").Append(F(c.DragCoefficient)).Append(" / ").Append(F(c.LiftCoefficient)).Append('\n');
            if (cloth != null)
            {
                Line(sb, "particles", cloth.ParticleCount);
                Line(sb, "springs", cloth.Springs.Count);
            }
            else sb.Append("cloth: not in the scene\n");
        }

        static void BallLines(StringBuilder sb, SimSettings s, FocusDirector director)
        {
            var sim = director != null && director.Ball != null ? director.Ball.Simulator : null;
            var p = s.Ball;
            if (sim == null)
            {
                sb.Append("ball: not in the scene\n");
            }
            else
            {
                var st = sim.State;
                float speed = st.Velocity.Length();
                float spin = st.AngularVelocity.Length();
                var f = sim.LastForces;
                Line(sb, "speed (m/s)", speed, "F2");
                sb.Append("spin: ").Append(F(spin)).Append(" rad/s (")
                  .Append((spin * 60f / (2f * Mathf.PI)).ToString("F0", Inv)).Append(" rpm)\n");
                Line(sb, "height (m)", st.Position.Y, "F2");
                Line(sb, "|F_gravity| (N)", f.Gravity.Length(), "F2");
                Line(sb, "|F_drag| (N)", f.Drag.Length(), "F2");
                Line(sb, "|F_magnus| (N)", f.Magnus.Length(), "F2");
                Line(sb, "on ground", sim.OnGround ? "yes" : "no");
            }
            sb.Append("mass ").Append(F(p.Mass)).Append(" kg · C_d ").Append(F(p.DragCoefficient))
              .Append(" · Magnus ×").Append(F(p.MagnusScale)).Append('\n');
            Line(sb, "air density (kg/m³)", s.Physics.AirDensity, "F3");
            WindLine(sb, s);
        }

        static void BallSpeedLine(StringBuilder sb, FocusDirector director)
        {
            var sim = director != null && director.Ball != null ? director.Ball.Simulator : null;
            if (sim != null) Line(sb, "ball speed (m/s)", sim.State.Velocity.Length(), "F2");
        }

        static void WindLine(StringBuilder sb, SimSettings s)
        {
            sb.Append("wind: ").Append(F(s.Wind.Speed)).Append(" m/s toward ")
              .Append(s.Wind.DirectionDegrees.ToString("F0", Inv)).Append("° · turbulence ")
              .Append(F(s.Wind.Turbulence)).Append('\n');
        }

        static void Line(StringBuilder sb, string name, float value, string format) =>
            sb.Append(name).Append(": ").Append(value.ToString(format, Inv)).Append('\n');

        static void Line(StringBuilder sb, string name, int value) =>
            sb.Append(name).Append(": ").Append(value.ToString(Inv)).Append('\n');

        static void Line(StringBuilder sb, string name, string value) =>
            sb.Append(name).Append(':').Append(value != null ? " " + value : "").Append('\n');

        static string F(float v) => v.ToString("F2", Inv);
    }
}
