using Fifini.Core.SetPieces;
using Fifini.Runtime.Cloth;
using NUnit.Framework;
using UnityEngine;

namespace Fifini.Tests.Cloth
{
    public class ClothComponentTests
    {
        GameObject _go;

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
        }

        [Test]
        public void GoalNetBuildsADoubleSidedMeshInEditMode()
        {
            _go = new GameObject("net", typeof(MeshFilter), typeof(MeshRenderer));
            var net = _go.AddComponent<GoalNetCloth>();
            net.Setup(ClothPresetSlot.Net, "goal-net");
            var renderer = _go.AddComponent<ClothMeshRenderer>();
            renderer.Source = net;

            Assert.NotNull(net.Cloth, "cloth should be built in edit mode for preview");
            var mesh = _go.GetComponent<MeshFilter>().sharedMesh;
            Assert.NotNull(mesh);
            Assert.AreEqual(net.Cloth.ParticleCount * 2, mesh.vertexCount);
            Assert.AreEqual(net.Cloth.Triangles.Length * 2, mesh.triangles.Length);

            var b = mesh.bounds;
            Assert.AreEqual(PitchGeometry.GoalWidth + PitchGeometry.PostDiameter, b.size.x, 0.01f);
            Assert.AreEqual(PitchGeometry.GoalDepthBottom - PitchGeometry.PostDiameter / 2f, b.size.z, 0.01f);
        }

        [Test]
        public void CornerFlagIsPinnedAlongThePoleAtTheTransform()
        {
            _go = new GameObject("flag", typeof(MeshFilter), typeof(MeshRenderer));
            _go.transform.position = new Vector3(PitchGeometry.PitchWidth / 2f, 0f, 0f);
            var flag = _go.AddComponent<CornerFlagCloth>();
            flag.Setup(ClothPresetSlot.Flag, "corner-flag");
            var cloth = flag.Cloth;
            Assert.NotNull(cloth);
            int pinned = 0;
            for (int k = 0; k < cloth.ParticleCount; k++)
            {
                if (!cloth.IsPinned(k)) continue;
                pinned++;
                var p = cloth.Positions[k];
                Assert.Less(Mathf.Abs(p.X - PitchGeometry.PitchWidth / 2f), 0.05f);
                Assert.LessOrEqual(p.Y, PitchGeometry.CornerFlagHeight + 1e-3f);
            }
            Assert.Greater(pinned, 1);
        }
    }
}
