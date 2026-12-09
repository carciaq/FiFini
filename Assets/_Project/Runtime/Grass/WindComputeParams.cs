using Fifini.Core.Wind;
using UnityEngine;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Sets the wind parameters declared in Rendering/Shared/FifiniNoise.hlsl on a compute shader.
    /// Same values and names as <see cref="WindShaderGlobals.Push"/>, but set explicitly on the compute
    /// shader so it never depends on global-property propagation to compute kernels.
    /// </summary>
    public static class WindComputeParams
    {
        static readonly int Speed = Shader.PropertyToID("_FifiniWindSpeed");
        static readonly int Direction = Shader.PropertyToID("_FifiniWindDirection");
        static readonly int Turbulence = Shader.PropertyToID("_FifiniWindTurbulence");
        static readonly int NoiseScale = Shader.PropertyToID("_FifiniWindNoiseScale");
        static readonly int Advection = Shader.PropertyToID("_FifiniWindAdvection");
        static readonly int Evolution = Shader.PropertyToID("_FifiniWindEvolution");
        static readonly int Jitter = Shader.PropertyToID("_FifiniWindJitter");
        static readonly int SimTime = Shader.PropertyToID("_FifiniSimTime");

        public static void Push(ComputeShader cs, WindSettings w, float simTime)
        {
            w ??= new WindSettings();
            cs.SetFloat(Speed, w.Speed);
            cs.SetFloat(Direction, w.DirectionDegrees);
            cs.SetFloat(Turbulence, w.Turbulence);
            cs.SetFloat(NoiseScale, w.NoiseScale);
            cs.SetFloat(Advection, w.GustAdvection);
            cs.SetFloat(Evolution, w.Evolution);
            cs.SetFloat(Jitter, w.DirectionJitterDegrees);
            cs.SetFloat(SimTime, simTime);
        }
    }
}
