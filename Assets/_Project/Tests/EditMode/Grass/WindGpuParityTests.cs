using System.Collections.Generic;
using Fifini.Core.Grass;
using Fifini.Core.Wind;
using Fifini.Runtime.Grass;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;
using NVector2 = System.Numerics.Vector2;

namespace Fifini.Tests.Grass
{
    /// <summary>
    /// Plan step 8: the GPU wind (FifiniNoise.hlsl) must match the CPU reference (NoiseWindField) so grass,
    /// cloth and ball feel the same gust. Also checks the trample compute shader against TrampleModel.
    /// Needs a GPU with compute shaders (skipped with -nographics).
    /// </summary>
    public class WindGpuParityTests
    {
        const float Tolerance = 1e-3f;
        const string ParityShaderPath = "Assets/_Project/Tests/EditMode/Grass/WindParity.compute";
        const string TrampleShaderPath = "Assets/_Project/Rendering/Grass/GrassTrample.compute";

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

        [Test]
        public void TrampleComputeMatchesCoreModel()
        {
            RequireCompute();
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(TrampleShaderPath);
            Assert.IsNotNull(cs, TrampleShaderPath);

            var layout = new GrassLayout();
            var area = new Vector4(layout.MinX, layout.MinZ, layout.SizeX, layout.SizeZ);
            var map = new GrassTrampleMap(cs);
            try
            {
                map.Ensure(256, layout);
                var ball = new GrassTrampleMap.Stamp { Center = new Vector3(5f, 0.11f, 11f), Radius = 0.11f, Velocity = new Vector2(3f, 0f) };
                map.Step(0f, 2.5f, 0.07f, area, new[] { ball });
                const float dt = 1.25f;
                map.Step(dt, 2.5f, 0.07f, area, new GrassTrampleMap.Stamp[0]);

                var rt = map.Texture;
                var readback = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                readback.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                readback.Apply();
                RenderTexture.active = previous;

                int checkedTexels = 0;
                for (int y = 0; y < rt.height; y++)
                for (int x = 0; x < rt.width; x++)
                {
                    float wx = layout.MinX + (x + 0.5f) / rt.width * layout.SizeX;
                    float wz = layout.MinZ + (y + 0.5f) / rt.height * layout.SizeZ;
                    if (Mathf.Abs(wx - 5f) > 1f || Mathf.Abs(wz - 11f) > 1f) continue;

                    var expected = NVector3.Zero;
                    if (TrampleModel.Stamp(new NVector2(wx, wz), new NVector3(5f, 0.11f, 11f), 0.11f, new NVector2(3f, 0f), 0.07f,
                            out var dir, out var amount))
                        expected = TrampleModel.Apply(expected, dir, amount);
                    expected *= TrampleModel.RecoveryFactor(dt, 2.5f);

                    Color c = readback.GetPixel(x, y);
                    Assert.AreEqual(expected.Z, c.b, 2e-3f, $"amount at ({wx}, {wz})");
                    Assert.AreEqual(expected.X, c.r, 2e-3f, $"dir.x at ({wx}, {wz})");
                    Assert.AreEqual(expected.Y, c.g, 2e-3f, $"dir.z at ({wx}, {wz})");
                    checkedTexels++;
                }
                Assert.Greater(checkedTexels, 0);
                Object.DestroyImmediate(readback);
            }
            finally
            {
                map.Dispose();
            }
        }
    }
}
