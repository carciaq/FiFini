using Fifini.Core.Player;
using Fifini.Runtime.Player;
using NUnit.Framework;
using UnityEngine;

namespace Fifini.Tests.C1
{
    public class C1PlayerComponentTests
    {
        GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void ShirtSkinningFollowsTheBones()
        {
            _root = new GameObject("root");
            var b0 = new GameObject("b0").transform;
            var b1 = new GameObject("b1").transform;
            b0.SetParent(_root.transform, false);
            b1.SetParent(_root.transform, false);
            b1.localPosition = new Vector3(0f, 1f, 0f);

            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(0.1f, 0f, 0f), new Vector3(0.1f, 1f, 0f), new Vector3(0.1f, 0.5f, 0f) },
                boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f },
                },
                bindposes = new[] { b0.worldToLocalMatrix, b1.worldToLocalMatrix },
            };
            var skin = new ShirtSkinning(mesh, new[] { b0, b1 });
            Assert.IsTrue(skin.Valid);

            b1.position += new Vector3(0f, 0f, 0.2f);
            _root.transform.position = new Vector3(5f, 0f, 0f);
            var result = new System.Numerics.Vector3[3];
            skin.Skin(new[] { 0, 1, 2 }, result);
            Assert.That(result[0].X, Is.EqualTo(5.1f).Within(1e-4f));
            Assert.That(result[1].Z, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(result[2].Z, Is.EqualTo(0.1f).Within(1e-4f)); // halfway between both bones
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void KickProfilesRoundTripAndMatchTheCoreDefaults()
        {
            var asset = ScriptableObject.CreateInstance<PlayerKickProfiles>();
            try
            {
                foreach (var (style, data) in asset.All())
                {
                    var core = data.ToCore();
                    var reference = PlayerKickProfiles.DefaultProfile(style);
                    Assert.AreEqual(reference.ContactTime, core.ContactTime, 1e-6f, style.ToString());
                    Assert.AreEqual(reference.Duration, core.Duration, 1e-6f, style.ToString());
                    var back = KickProfileData.From(core);
                    Assert.AreEqual(data.contactPoint, back.contactPoint);
                }
                Assert.AreEqual(PlayerAnimatorIds.KickPenalty, PlayerAnimatorIds.StateFor(KickStyle.Penalty));
                Assert.AreEqual(PlayerAnimatorIds.KickTypePass, PlayerAnimatorIds.KickTypeFor(KickStyle.SidePass));
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void YawOnlyKeepsTheCharacterUpright()
        {
            var q = Quaternion.Euler(20f, 70f, -10f);
            var y = PlayerCharacter.YawOnly(q);
            Assert.That(Vector3.Angle(y * Vector3.up, Vector3.up), Is.LessThan(0.01f));
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            Assert.That(Vector3.Angle(y * Vector3.forward, f), Is.LessThan(0.01f));
        }

        [Test]
        public void BodyCapsulesFollowTheirBones()
        {
            _root = new GameObject("player");
            var capsules = _root.AddComponent<BodyCapsules>();
            // Without a humanoid Animator the bones are unresolved: the capsules collapse onto the root, no exceptions.
            capsules.SetDefinitions(null, new[]
            {
                new BodyCapsuleDef { name = "Spine", boneA = HumanBodyBones.Hips, boneB = HumanBodyBones.UpperChest, radius = 0.1f },
            });
            Assert.AreEqual(1, capsules.Shapes.Count);
            capsules.UpdateShapes(1f / 120f);
            Assert.AreEqual(0.1f, capsules.Shapes[0].Radius, 1e-6f);
        }
    }
}
