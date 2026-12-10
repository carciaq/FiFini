using System;
using System.Numerics;

namespace Fifini.Core.Player
{
    /// <summary>
    /// Smoothed ground speed of a player, fed to the shirt shader's ripple (the shirt is a plain skinned mesh; its
    /// motion is a vertex-shader ripple driven by wind and this speed). Measured on simulated time, so pause and slow
    /// motion behave like the rest of the simulation: no time passing keeps the last value, time going backwards
    /// (clock reset, replay seek) or a jump farther than <see cref="TeleportDistance"/> (placement) restarts at rest.
    /// </summary>
    public sealed class ShirtMotion
    {
        /// <summary>Time constant of the exponential smoothing, s (0 = no smoothing).</summary>
        public float SmoothingTime = 0.2f;

        /// <summary>A horizontal move longer than this in one update is a teleport, m.</summary>
        public float TeleportDistance = 1f;

        /// <summary>Raw speeds are clamped to this, m/s.</summary>
        public float MaxSpeed = 12f;

        bool _has;
        Vector3 _last;
        float _lastTime;

        /// <summary>Smoothed horizontal speed, m/s (≥ 0).</summary>
        public float Speed { get; private set; }

        /// <summary>Forgets the last position; the next <see cref="Update"/> starts at rest.</summary>
        public void Reset()
        {
            _has = false;
            Speed = 0f;
        }

        /// <summary>Feeds the player's position at simulated time <paramref name="time"/>; returns <see cref="Speed"/>.</summary>
        public float Update(Vector3 position, float time)
        {
            if (!IsFinite(position) || float.IsNaN(time) || float.IsInfinity(time)) return Speed;
            if (!_has || time < _lastTime)
            {
                _has = true;
                _last = position;
                _lastTime = time;
                Speed = 0f;
                return Speed;
            }

            float dt = time - _lastTime;
            if (dt <= 1e-5f) return Speed; // paused, or a second update in the same frame

            Vector3 d = position - _last;
            d.Y = 0f;
            _last = position;
            _lastTime = time;
            float distance = d.Length();
            if (distance > TeleportDistance)
            {
                Speed = 0f;
                return Speed;
            }

            float raw = MathF.Min(distance / dt, MathF.Max(0f, MaxSpeed));
            float a = SmoothingTime <= 0f ? 1f : 1f - MathF.Exp(-dt / SmoothingTime);
            Speed += (raw - Speed) * a;
            if (Speed < 0f) Speed = 0f;
            return Speed;
        }

        static bool IsFinite(Vector3 v) =>
            !(float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z) ||
              float.IsInfinity(v.X) || float.IsInfinity(v.Y) || float.IsInfinity(v.Z));
    }
}
