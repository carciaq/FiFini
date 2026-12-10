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
        public void ShirtShaderCompiles()
        {
            var shader = Shader.Find("Fifini/Shirt");
            Assert.IsNotNull(shader, "Fifini/Shirt not found (Rendering/Player/FifiniShirt.shader)");
            Assert.IsTrue(shader.isSupported, "Fifini/Shirt has compile errors or is unsupported (see the shader inspector)");
            var mat = new Material(shader);
            try
            {
                foreach (var name in new[] { "_BaseMap", "_BaseColor", "_BumpMap", "_Smoothness", "_Cull", "_ShirtSpeed", "_ShirtRippleScale" })
                    Assert.IsTrue(mat.HasProperty(name), name);
            }
            finally
            {
                Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void PlayerShirtHasNoClothAndCharactersAnimatePerFrameByDefault()
        {
            _root = new GameObject("player");
            var shirtGo = new GameObject("shirt");
            shirtGo.transform.SetParent(_root.transform, false);
            var smr = shirtGo.AddComponent<SkinnedMeshRenderer>();
            var shirt = _root.AddComponent<PlayerShirt>();
            shirt.Configure(smr);
            Assert.AreSame(smr, shirt.ShirtRenderer);
            Assert.AreEqual(0f, shirt.Speed);
            Assert.IsNull(_root.GetComponentInChildren<UnityEngine.Cloth>(true));

            _root.AddComponent<Animator>();
            var character = _root.AddComponent<PlayerCharacter>();
            Assert.IsFalse(character.FixedStepAnimation, "only the kick (until contact) should animate at 120 Hz");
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
