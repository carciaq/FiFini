using Fifini.Core.Settings;
using Fifini.Runtime.Shading;
using NUnit.Framework;
using UnityEngine;

namespace Fifini.Tests.Shading
{
    public class ShadingTests
    {
        [TearDown]
        public void TearDown() => ShadingKeywords.Apply(ShadingMode.Pbr);

        [TestCase(ShadingMode.Flat, ShadingKeywords.Flat)]
        [TestCase(ShadingMode.Gouraud, ShadingKeywords.Gouraud)]
        [TestCase(ShadingMode.Phong, ShadingKeywords.Phong)]
        public void ApplyEnablesExactlyOneGlobalKeyword(ShadingMode mode, string keyword)
        {
            ShadingKeywords.Apply(mode);
            foreach (var k in ShadingKeywords.All)
                Assert.AreEqual(k == keyword, Shader.IsKeywordEnabled(k), k);
            Assert.AreEqual(mode, ShadingKeywords.Current());
        }

        [Test]
        public void PbrDisablesEveryKeyword()
        {
            ShadingKeywords.Apply(ShadingMode.Phong);
            ShadingKeywords.Apply(ShadingMode.Pbr);
            foreach (var k in ShadingKeywords.All) Assert.IsFalse(Shader.IsKeywordEnabled(k), k);
            Assert.AreEqual(ShadingMode.Pbr, ShadingKeywords.Current());
        }

        [Test]
        public void ShadersCompileAndAreSupported()
        {
            var shaded = Shader.Find(FifiniShadedMaterials.ShaderName);
            Assert.IsNotNull(shaded, "Fifini/Shaded not found");
            Assert.IsTrue(shaded.isSupported, "Fifini/Shaded has compile errors or is unsupported (see the shader inspector)");
            var wire = Shader.Find("Fifini/Wireframe");
            Assert.IsNotNull(wire, "Fifini/Wireframe not found");
            Assert.IsTrue(wire.isSupported, "Fifini/Wireframe has compile errors or is unsupported");
        }

        [Test]
        public void ShadedCopyOfALitMaterialKeepsItsValues()
        {
            var litShader = Shader.Find(FifiniShadedMaterials.UrpLitShaderName);
            if (litShader == null) Assert.Ignore("URP Lit not available");
            var lit = new Material(litShader);
            lit.SetColor("_BaseColor", new Color(0.2f, 0.4f, 0.6f, 1f));
            lit.SetFloat("_Smoothness", 0.8f);
            lit.SetFloat("_Metallic", 0.3f);
            lit.SetFloat("_AlphaClip", 1f);
            lit.SetFloat("_Cutoff", 0.4f);
            lit.EnableKeyword(FifiniShadedMaterials.AlphaTestKeyword);
            Assert.IsTrue(FifiniShadedMaterials.IsConvertible(lit));

            var copy = FifiniShadedMaterials.CreateShadedCopy(lit, null);
            try
            {
                Assert.IsNotNull(copy);
                Assert.AreEqual(FifiniShadedMaterials.ShaderName, copy.shader.name);
                // Per channel with a tolerance: in a linear-colour-space project Unity stores colours converted to
                // linear and converts them back on GetColor, so an exact struct comparison fails on float rounding.
                var baseColor = copy.GetColor("_BaseColor");
                Assert.AreEqual(0.2f, baseColor.r, 1e-4f);
                Assert.AreEqual(0.4f, baseColor.g, 1e-4f);
                Assert.AreEqual(0.6f, baseColor.b, 1e-4f);
                Assert.AreEqual(1f, baseColor.a, 1e-4f);
                Assert.AreEqual(0.8f, copy.GetFloat("_Smoothness"), 1e-5f);
                Assert.AreEqual(0.3f, copy.GetFloat("_Metallic"), 1e-5f);
                Assert.AreEqual(0.4f, copy.GetFloat("_Cutoff"), 1e-5f);
                Assert.IsTrue(copy.IsKeywordEnabled(FifiniShadedMaterials.AlphaTestKeyword));
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(lit);
            }
        }

        [Test]
        public void BarycentricMeshGivesEveryTriangleItsOwnCorners()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var source = go.GetComponent<MeshFilter>().sharedMesh;
            var wire = new Mesh();
            try
            {
                Assert.IsTrue(BarycentricMesh.Build(source, wire));
                int triangles = BarycentricMesh.TriangleCount(source);
                Assert.AreEqual(12, triangles);
                Assert.AreEqual(triangles * 3, wire.vertexCount);

                var bary = new System.Collections.Generic.List<Vector3>();
                wire.GetUVs(BarycentricMesh.Channel, bary);
                var indices = wire.GetTriangles(0);
                Assert.AreEqual(triangles * 3, indices.Length);
                for (int t = 0; t < indices.Length; t += 3)
                {
                    Vector3 sum = bary[indices[t]] + bary[indices[t + 1]] + bary[indices[t + 2]];
                    Assert.AreEqual(Vector3.one, sum, "each triangle needs the three one-hot corners");
                }
                Assert.AreEqual(source.bounds, wire.bounds);
            }
            finally
            {
                Object.DestroyImmediate(wire);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SwitcherFollowsItsEditModePreview()
        {
            var go = new GameObject("shading");
            try
            {
                var switcher = go.AddComponent<ShadingModeSwitcher>();
                switcher.ConvertUrpLitMaterials = false;
                switcher.EditModePreview = ShadingMode.Gouraud;
                Assert.AreEqual(ShadingMode.Gouraud, switcher.DesiredMode());
                go.SetActive(false);
                go.SetActive(true); // OnEnable applies the desired mode
                Assert.AreEqual(ShadingMode.Gouraud, ShadingKeywords.Current());
                go.SetActive(false); // OnDisable restores PBR
                Assert.AreEqual(ShadingMode.Pbr, ShadingKeywords.Current());
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
