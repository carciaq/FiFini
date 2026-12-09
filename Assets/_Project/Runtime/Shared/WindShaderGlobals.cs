using Fifini.Core.Wind;
using UnityEngine;

namespace Fifini.Runtime
{
    /// <summary>Uploads the wind parameters to the global shader properties declared in FifiniNoise.hlsl.</summary>
    public static class WindShaderGlobals
    {
        static readonly int Speed = Shader.PropertyToID("_FifiniWindSpeed");
        static readonly int Direction = Shader.PropertyToID("_FifiniWindDirection");
        static readonly int Turbulence = Shader.PropertyToID("_FifiniWindTurbulence");
        static readonly int NoiseScale = Shader.PropertyToID("_FifiniWindNoiseScale");
        static readonly int Advection = Shader.PropertyToID("_FifiniWindAdvection");
        static readonly int Evolution = Shader.PropertyToID("_FifiniWindEvolution");
        static readonly int Jitter = Shader.PropertyToID("_FifiniWindJitter");
        static readonly int SimTime = Shader.PropertyToID("_FifiniSimTime");

        public static void Push(WindSettings w, float simTime)
        {
            Shader.SetGlobalFloat(Speed, w.Speed);
            Shader.SetGlobalFloat(Direction, w.DirectionDegrees);
            Shader.SetGlobalFloat(Turbulence, w.Turbulence);
            Shader.SetGlobalFloat(NoiseScale, w.NoiseScale);
            Shader.SetGlobalFloat(Advection, w.GustAdvection);
            Shader.SetGlobalFloat(Evolution, w.Evolution);
            Shader.SetGlobalFloat(Jitter, w.DirectionJitterDegrees);
            Shader.SetGlobalFloat(SimTime, simTime);
        }
    }
}
