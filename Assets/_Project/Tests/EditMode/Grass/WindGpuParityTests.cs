using System.Collections.Generic;
using Fifini.Core.Wind;
using Fifini.Runtime.Grass;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Tests.Grass
{
    /// <summary>
    /// Plan step 8: the GPU wind (FifiniNoise.hlsl) must match the CPU reference (NoiseWindField) so grass,
    /// cloth and ball feel the same gust.
    /// Needs a GPU with compute shaders (skipped with -nographics).
    /// </summary>
    public class WindGpuParityTests
    {
        const float Tolerance = 1e-3f;
        const string ParityShaderPath = "Assets/_Project/Tests/EditMode/Grass/WindParity.compute";

        static IEnumerable<WindSettings> Cases()
        {
            yield return new WindSettings();
            yield return new WindSettings { Speed = 12f, DirectionDegrees = 225f, Turbulence = 1f, NoiseScale = 0.15f };
            yield return new WindSettings { Speed = 3f, DirectionDegrees = -40f, Turbulence = 0.2f, Evolution = 1.2f, DirectionJitterDegrees = 60f };
            yield return new WindSettings { Speed = 6f, DirectionDegrees = 90f, Turbulence = 0f };
            yield return new WindSettings { Speed = 0f };
        }

        static void RequireCompute()
        {
            if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("No compute-capable graphics device (run the editor with a GPU, not -nographics).");
        }

        [Test]
        public void GpuWindMatchesCpuReference()
        {
            RequireCompute();
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(ParityShaderPath);
            Assert.IsNotNull(cs, ParityShaderPath);
            int kernel = cs.FindKernel("Sample");

            // Points over and above the pitch, behind the goal, and at long sim times.
            var points = new List<Vector4>();
            var rng = new System.Random(1234);
            for (int i = 0; i < 512; i++)
            {
                float x = (float)(rng.NextDouble() * 80.0 - 40.0);
                float y = (float)(rng.NextDouble() * 6.0);
                float z = (float)(rng.NextDouble() * 50.0 - 5.0);
                float t = (float)(rng.NextDouble() * 120.0);
                points.Add(new Vector4(x, y, z, t));
            }
            points.Add(new Vector4(0f, 0f, 0f, 0f));
            points.Add(new Vector4(3f, 1f, 8f, 2f));

            var pointBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Count, 16);
            var resultBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Count, 16);
            try
            {
                pointBuffer.SetData(points);
                var result = new Vector4[points.Count];
                foreach (var settings in Cases())
                {
                    var field = new NoiseWindField(settings);
                    WindComputeParams.Push(cs, settings, 0f);
                    cs.SetInt("_Count", points.Count);
                    cs.SetBuffer(kernel, "_Points", pointBuffer);
                    cs.SetBuffer(kernel, "_Result", resultBuffer);
                    cs.Dispatch(kernel, (points.Count + 63) / 64, 1, 1);
                    resultBuffer.GetData(result);

                    float worst = 0f;
                    for (int i = 0; i < points.Count; i++)
                    {
                        var p = points[i];
                        NVector3 cpu = field.Sample(new NVector3(p.x, p.y, p.z), p.w);
                        float err = Mathf.Max(Mathf.Abs(cpu.X - result[i].x),
                            Mathf.Max(Mathf.Abs(cpu.Y - result[i].y), Mathf.Abs(cpu.Z - result[i].z)));
                        worst = Mathf.Max(worst, err);
                        Assert.LessOrEqual(err, Tolerance,
                            $"speed {settings.Speed} dir {settings.DirectionDegrees}: at {p} CPU {cpu} vs GPU {result[i]}");
                    }
                    Debug.Log($"[FiFini] Wind parity (speed {settings.Speed}, dir {settings.DirectionDegrees}, " +
                              $"turb {settings.Turbulence}): max |CPU − GPU| = {worst:E2} m/s over {points.Count} points");
                }
            }
            finally
            {
                pointBuffer.Release();
                resultBuffer.Release();
            }
        }
    }
}
