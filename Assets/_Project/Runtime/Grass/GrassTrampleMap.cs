using System;
using System.Collections.Generic;
using Fifini.Core.Grass;
using UnityEngine;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Render texture over the grass area storing (dir.x·a, dir.z·a, a): how flat the grass is and which way
    /// it was pushed. Updated by Rendering/Grass/GrassTrample.compute (reference: <see cref="TrampleModel"/>)
    /// and exposed as the global <c>_FifiniTrampleMap</c> (area in <c>_FifiniGrassArea</c>).
    /// </summary>
    public sealed class GrassTrampleMap : IDisposable
    {
        public const int MaxStampers = 8;

        public struct Stamp
        {
            public Vector3 Center;
            public float Radius;
            public Vector2 Velocity;  // (x, z), m/s
        }

        static readonly int TargetId = Shader.PropertyToID("_TrampleTarget");
        static readonly int ResolutionId = Shader.PropertyToID("_TrampleResolution");
        static readonly int DecayId = Shader.PropertyToID("_TrampleDecay");
        static readonly int GrassHeightId = Shader.PropertyToID("_TrampleGrassHeight");
        static readonly int CountId = Shader.PropertyToID("_StamperCount");
        static readonly int StampersId = Shader.PropertyToID("_Stampers");
        static readonly int VelocitiesId = Shader.PropertyToID("_StamperVelocities");
        public static readonly int GlobalMapId = Shader.PropertyToID("_FifiniTrampleMap");
        public static readonly int GlobalAreaId = Shader.PropertyToID("_FifiniGrassArea");

        readonly ComputeShader _cs;
        readonly int _kernel;
        readonly Vector4[] _stampers = new Vector4[MaxStampers];
        readonly Vector4[] _velocities = new Vector4[MaxStampers];
        RenderTexture _rt;

        public GrassTrampleMap(ComputeShader trampleShader)
        {
            _cs = trampleShader;
            _kernel = _cs.FindKernel("Update");
        }

        public RenderTexture Texture => _rt;

        /// <summary>Creates (or recreates on resolution change) the texture; the area aspect ratio sets the Z size.</summary>
        public void Ensure(int resolutionX, GrassLayout layout)
        {
            int resX = Mathf.Clamp(resolutionX, 64, 4096);
            int resZ = Mathf.Clamp(Mathf.RoundToInt(resX * layout.SizeZ / layout.SizeX), 32, 4096);
            if (_rt != null && _rt.width == resX && _rt.height == resZ) return;
            Release();
            _rt = new RenderTexture(resX, resZ, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "FiFini Trample Map",
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _rt.Create();
            Clear();
        }

        public void Clear()
        {
            if (_rt == null) return;
            var previous = RenderTexture.active;
            RenderTexture.active = _rt;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = previous;
        }

        /// <param name="dt">Simulated seconds since the last step (0 while paused).</param>
        public void Step(float dt, float recoveryTime, float grassHeight, Vector4 area, IReadOnlyList<Stamp> stamps)
        {
            if (_rt == null) return;
            int count = 0;
            for (int i = 0; i < stamps.Count && count < MaxStampers; i++)
            {
                var s = stamps[i];
                _stampers[count] = new Vector4(s.Center.x, s.Center.y, s.Center.z, s.Radius);
                _velocities[count] = new Vector4(s.Velocity.x, s.Velocity.y, 0f, 0f);
                count++;
            }

            _cs.SetTexture(_kernel, TargetId, _rt);
            _cs.SetInts(ResolutionId, _rt.width, _rt.height);
            _cs.SetFloat(DecayId, TrampleModel.RecoveryFactor(dt, recoveryTime));
            _cs.SetFloat(GrassHeightId, grassHeight);
            _cs.SetInt(CountId, count);
            _cs.SetVectorArray(StampersId, _stampers);
            _cs.SetVectorArray(VelocitiesId, _velocities);
            _cs.SetVector(GlobalAreaId, area);
            _cs.Dispatch(_kernel, (_rt.width + 7) / 8, (_rt.height + 7) / 8, 1);

            Shader.SetGlobalTexture(GlobalMapId, _rt);
        }

        void Release()
        {
            if (_rt == null) return;
            _rt.Release();
            UnityEngine.Object.DestroyImmediate(_rt);
            _rt = null;
        }

        public void Dispose() => Release();
    }
}
