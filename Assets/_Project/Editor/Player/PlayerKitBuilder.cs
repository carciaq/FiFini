using System;
using System.Collections.Generic;
using System.Linq;
using Fifini.Core.Player;
using Fifini.Runtime;
using Fifini.Runtime.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using NVector3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace Fifini.EditorTools
{
    /// <summary>Body regions painted on the character mesh (submesh order of PlayerBodyKit.asset).</summary>
    public enum KitRegion { Skin = 0, ShirtBase = 1, Shorts = 2, Socks = 3, Boots = 4 }

    /// <summary>
    /// Builds the player's kit from the imported Mixamo "Beta" character (Player.fbx, bind pose = T-pose):
    /// <list type="bullet">
    /// <item><b>PlayerShirt.asset</b>: a T-shirt fitted around Beta_Surface (<see cref="ShirtMeshBuilder"/>: torso tube
    /// + short sleeves + collar, ~1.5 cm off the skin), skinned to the same bones by copying the nearest body
    /// vertex's weights (torso → spine chain only, sleeves → upper arm/shoulder). UV2 = (stiffness, part): the
    /// ripple mask read by the Fifini/Shirt shader (0 collar/shoulders … 1 hem/cuffs); no cloth simulation.</item>
    /// <item><b>PlayerBodyKit.asset</b>: a copy of Beta_Surface split into submeshes by region — skin, shirt colour
    /// under the shirt (hides poke-through), shorts, socks, boots — chosen from bind-pose height and the dominant bone.</item>
    /// <item><b>PlayerBodyData.asset</b>: collision capsules (chest, spine, upper/lower arms) fitted to the body (kept for
    /// optional <see cref="BodyCapsules"/>; the scene no longer uses them).</item>
    /// </list>
    /// </summary>
    public static class PlayerKitBuilder
    {
        public sealed class Result
        {
            public Mesh BodyKit, Shirt;
            public List<BodyCapsuleDef> Capsules = new List<BodyCapsuleDef>();
            public string Report;
        }

        static readonly HumanBodyBones[] TorsoBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        };

        static readonly HumanBodyBones[] ShirtTorsoWeightBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
        };

        public static Result Build(ShirtFitSettings fit = null)
        {
            fit ??= new ShirtFitSettings();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPaths.Model);
            if (model == null) throw new InvalidOperationException("Player.fbx not found at " + PlayerPaths.Model);
            var go = Object.Instantiate(model);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                return BuildFrom(go, fit);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        public static SkinnedMeshRenderer FindBody(GameObject root)
        {
            var all = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            return all.FirstOrDefault(s => s.name == "Beta_Surface") ??
                   all.Where(s => s.sharedMesh != null).OrderByDescending(s => s.sharedMesh.vertexCount).FirstOrDefault();
        }

        static Result BuildFrom(GameObject go, ShirtFitSettings fit)
        {
            var animator = go.GetComponent<Animator>();
            if (animator == null || !animator.isHuman) throw new InvalidOperationException("Player.fbx is not imported as Humanoid.");
            var body = FindBody(go);
            if (body == null || body.sharedMesh == null) throw new InvalidOperationException("No skinned body mesh in Player.fbx.");

            var mesh = body.sharedMesh;
            var verts = mesh.vertices;
            var weights = mesh.boneWeights;
            var bones = body.bones;
            Matrix4x4 meshToWorld = body.transform.localToWorldMatrix;
            Matrix4x4 worldToMesh = meshToWorld.inverse;

            // Bone → humanoid bone (walking up the hierarchy for helper bones such as *_End).
            var human = new Dictionary<Transform, HumanBodyBones>();
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                var t = animator.GetBoneTransform(hb);
                if (t != null && !human.ContainsKey(t)) human[t] = hb;
            }
            var boneHuman = new HumanBodyBones[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                boneHuman[i] = HumanBodyBones.LastBone;
                for (var t = bones[i]; t != null; t = t.parent)
                    if (human.TryGetValue(t, out var hb)) { boneHuman[i] = hb; break; }
            }

            int n = verts.Length;
            var world = new Vector3[n];
            var dominant = new HumanBodyBones[n];
            for (int i = 0; i < n; i++)
            {
                world[i] = meshToWorld.MultiplyPoint3x4(verts[i]);
                dominant[i] = weights.Length == n ? boneHuman[weights[i].boneIndex0] : HumanBodyBones.LastBone;
            }

            Vector3 P(HumanBodyBones b) => animator.GetBoneTransform(b) != null ? animator.GetBoneTransform(b).position : Vector3.zero;
            Vector3 forward = Vector3.forward;
            var toe = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            var footT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            if (toe != null && footT != null)
            {
                Vector3 f = toe.position - footT.position;
                f.y = 0f;
                if (f.sqrMagnitude > 1e-6f) forward = f.normalized;
            }

            var skeleton = new ShirtSkeleton
            {
                Hips = P(HumanBodyBones.Hips).ToNumerics(),
                Neck = P(HumanBodyBones.Neck).ToNumerics(),
                LeftShoulder = P(HumanBodyBones.LeftUpperArm).ToNumerics(),
                LeftElbow = P(HumanBodyBones.LeftLowerArm).ToNumerics(),
                RightShoulder = P(HumanBodyBones.RightUpperArm).ToNumerics(),
                RightElbow = P(HumanBodyBones.RightLowerArm).ToNumerics(),
                Forward = forward.ToNumerics(),
                Up = NVector3.UnitY,
            };

            // ---- shirt ----
            var points = new List<ShirtBodyPoint>(n);
            var parts = new ShirtBodyPart[n];
            for (int i = 0; i < n; i++)
            {
                var hb = dominant[i];
                var part = ShirtBodyPart.Other;
                if (Array.IndexOf(TorsoBones, hb) >= 0) part = ShirtBodyPart.Torso;
                else if (hb == HumanBodyBones.LeftUpperArm) part = ShirtBodyPart.LeftArm;
                else if (hb == HumanBodyBones.RightUpperArm) part = ShirtBodyPart.RightArm;
                parts[i] = part;
                if (part != ShirtBodyPart.Other) points.Add(new ShirtBodyPoint(world[i].ToNumerics(), part));
            }
            var shirt = ShirtMeshBuilder.Build(points, skeleton, fit);
            var shirtMesh = BuildShirtMesh(shirt, mesh, bones, boneHuman, world, parts, weights, worldToMesh);

            // ---- body kit regions ----
            float hemY = skeleton.Hips.Y - fit.HemBelowHips;
            float collarY = skeleton.Neck.Y;
            float kneeY = 0.5f * (P(HumanBodyBones.LeftLowerLeg).y + P(HumanBodyBones.RightLowerLeg).y);
            float ankleY = 0.5f * (P(HumanBodyBones.LeftFoot).y + P(HumanBodyBones.RightFoot).y);
            var region = new KitRegion[n];
            for (int i = 0; i < n; i++)
                region[i] = Classify(dominant[i], world[i], hemY, collarY, kneeY, ankleY, fit.SleeveLength, P);
            var bodyKit = BuildBodyKitMesh(mesh, region);

            // ---- capsules ----
            var capsules = FitCapsules(animator, world, dominant, forward);

            var counts = new int[5];
            foreach (var r in region) counts[(int)r]++;
            string report = $"shirt {shirt.VertexCount} vertices ({shirt.Triangles.Length / 3} triangles), body regions " +
                            $"skin {counts[0]} / shirt {counts[1]} / shorts {counts[2]} / socks {counts[3]} / boots {counts[4]} " +
                            $"vertices, {capsules.Count} capsules, height {world.Max(v => v.y):F2} m, forward {forward}";
            return new Result { Shirt = shirtMesh, BodyKit = bodyKit, Capsules = capsules, Report = report };
        }

        static Mesh BuildShirtMesh(ShirtMeshData shirt, Mesh bodyMesh, Transform[] bones, HumanBodyBones[] boneHuman,
                                   Vector3[] bodyWorld, ShirtBodyPart[] bodyParts, BoneWeight[] bodyWeights,
                                   Matrix4x4 worldToMesh)
        {
            int n = shirt.VertexCount;
            var vertices = new Vector3[n];
            var uv = new Vector2[n];
            var uv2 = new Vector2[n];
            var weights = new BoneWeight[n];

            // Candidate body vertices per shirt part.
            var torsoIdx = new List<int>();
            var leftIdx = new List<int>();
            var rightIdx = new List<int>();
            for (int i = 0; i < bodyWorld.Length; i++)
            {
                switch (bodyParts[i])
                {
                    case ShirtBodyPart.Torso: torsoIdx.Add(i); break;
                    case ShirtBodyPart.LeftArm: leftIdx.Add(i); break;
                    case ShirtBodyPart.RightArm: rightIdx.Add(i); break;
                }
            }

            int BoneIndex(HumanBodyBones hb)
            {
                for (int b = 0; b < boneHuman.Length; b++)
                    if (boneHuman[b] == hb && bones[b] != null && bones[b].name.IndexOf("_End", StringComparison.Ordinal) < 0) return b;
                return -1;
            }

            for (int v = 0; v < n; v++)
            {
                Vector3 p = shirt.Positions[v].ToUnity();
                vertices[v] = worldToMesh.MultiplyPoint3x4(p);
                uv[v] = new Vector2(shirt.UVs[v].X, shirt.UVs[v].Y);
                var part = shirt.Parts[v];
                uv2[v] = new Vector2(shirt.Stiffness[v], part == ShirtBodyPart.Torso ? 0f : part == ShirtBodyPart.LeftArm ? 1f : 2f);

                List<int> candidates;
                HashSet<HumanBodyBones> allowed;
                HumanBodyBones fallback;
                if (part == ShirtBodyPart.Torso)
                {
                    candidates = torsoIdx;
                    allowed = new HashSet<HumanBodyBones>(ShirtTorsoWeightBones);
                    // Nearest vertex weighted only to a thigh (hem): follow the spine bone at that height instead.
                    fallback = HumanBodyBones.UpperChest;
                    foreach (var hb in new[] { HumanBodyBones.Chest, HumanBodyBones.Spine, HumanBodyBones.Hips })
                    {
                        int bi = BoneIndex(hb);
                        if (bi >= 0 && p.y < bones[bi].position.y + 0.05f) fallback = hb;
                    }
                }
                else
                {
                    bool left = part == ShirtBodyPart.LeftArm;
                    candidates = left ? (leftIdx.Count > 0 ? leftIdx : torsoIdx) : (rightIdx.Count > 0 ? rightIdx : torsoIdx);
                    allowed = new HashSet<HumanBodyBones>
                    {
                        left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm,
                        left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder,
                        HumanBodyBones.UpperChest, HumanBodyBones.Chest,
                    };
                    fallback = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
                }

                int nearest = Nearest(bodyWorld, candidates, p);
                weights[v] = FilterWeights(nearest >= 0 && bodyWeights.Length > 0 ? bodyWeights[nearest] : default,
                                           boneHuman, allowed, BoneIndex(fallback) >= 0 ? BoneIndex(fallback) : 0);
            }

            var m = new Mesh { name = "FiFini Shirt" };
            m.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.vertices = vertices;
            m.uv = uv;
            m.uv2 = uv2;
            m.triangles = shirt.Triangles;
            m.boneWeights = weights;
            m.bindposes = bodyMesh.bindposes;
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        static int Nearest(Vector3[] points, List<int> candidates, Vector3 p)
        {
            int best = -1;
            float bestD = float.MaxValue;
            foreach (int i in candidates)
            {
                float d = (points[i] - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>Keeps only weights on allowed bones (renormalized); falls back to one bone if none is left.</summary>
        static BoneWeight FilterWeights(BoneWeight w, HumanBodyBones[] boneHuman, HashSet<HumanBodyBones> allowed, int fallbackBone)
        {
            var pairs = new List<(int bone, float weight)>
            {
                (w.boneIndex0, w.weight0), (w.boneIndex1, w.weight1), (w.boneIndex2, w.weight2), (w.boneIndex3, w.weight3),
            };
            pairs = pairs.Where(p => p.weight > 0f && p.bone >= 0 && p.bone < boneHuman.Length && allowed.Contains(boneHuman[p.bone]))
                         .OrderByDescending(p => p.weight).ToList();
            float sum = pairs.Sum(p => p.weight);
            if (sum < 1e-4f) return new BoneWeight { boneIndex0 = fallbackBone, weight0 = 1f };
            var r = new BoneWeight();
            for (int k = 0; k < pairs.Count; k++)
            {
                float wk = pairs[k].weight / sum;
                switch (k)
                {
                    case 0: r.boneIndex0 = pairs[k].bone; r.weight0 = wk; break;
                    case 1: r.boneIndex1 = pairs[k].bone; r.weight1 = wk; break;
                    case 2: r.boneIndex2 = pairs[k].bone; r.weight2 = wk; break;
                    case 3: r.boneIndex3 = pairs[k].bone; r.weight3 = wk; break;
                }
            }
            return r;
        }

        static KitRegion Classify(HumanBodyBones hb, Vector3 p, float hemY, float collarY, float kneeY, float ankleY,
                                  float sleeveLength, Func<HumanBodyBones, Vector3> joint)
        {
            switch (hb)
            {
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.RightFoot:
                case HumanBodyBones.LeftToes:
                case HumanBodyBones.RightToes:
                    return KitRegion.Boots;
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.RightLowerLeg:
                    if (p.y > kneeY - 0.07f) return KitRegion.Skin;
                    return p.y > ankleY + 0.045f ? KitRegion.Socks : KitRegion.Boots;
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.RightUpperLeg:
                    return p.y > kneeY + 0.14f ? KitRegion.Shorts : KitRegion.Skin;
                case HumanBodyBones.Hips:
                case HumanBodyBones.Spine:
                case HumanBodyBones.Chest:
                case HumanBodyBones.UpperChest:
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder:
                    return p.y >= hemY ? KitRegion.ShirtBase : KitRegion.Shorts;
                case HumanBodyBones.Neck:
                    return p.y >= collarY + 0.01f ? KitRegion.Skin : KitRegion.ShirtBase;
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm:
                {
                    bool left = hb == HumanBodyBones.LeftUpperArm;
                    Vector3 a = joint(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                    Vector3 e = joint(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                    Vector3 axis = e - a;
                    float len = axis.magnitude;
                    float t = len > 1e-4f ? Vector3.Dot(p - a, axis / len) / len : 0f;
                    return t < sleeveLength + 0.05f ? KitRegion.ShirtBase : KitRegion.Skin;
                }
                default:
                    return KitRegion.Skin;
            }
        }

        static Mesh BuildBodyKitMesh(Mesh source, KitRegion[] region)
        {
            var m = Object.Instantiate(source);
            m.name = "FiFini Player Body (kit regions)";
            var all = new List<int>();
            for (int s = 0; s < source.subMeshCount; s++) all.AddRange(source.GetTriangles(s));
            var lists = new List<int>[5];
            for (int r = 0; r < 5; r++) lists[r] = new List<int>();
            for (int t = 0; t + 2 < all.Count; t += 3)
            {
                KitRegion a = region[all[t]], b = region[all[t + 1]], c = region[all[t + 2]];
                // Majority of the three corners; otherwise the "outermost" layer (boots > socks > shorts > shirt > skin).
                KitRegion r = a == b || a == c ? a : b == c ? b : (KitRegion)Mathf.Max((int)a, Mathf.Max((int)b, (int)c));
                var list = lists[(int)r];
                list.Add(all[t]); list.Add(all[t + 1]); list.Add(all[t + 2]);
            }
            m.subMeshCount = 5;
            for (int r = 0; r < 5; r++) m.SetTriangles(lists[r], r, false);
            m.RecalculateBounds();
            return m;
        }

        static List<BodyCapsuleDef> FitCapsules(Animator animator, Vector3[] world, HumanBodyBones[] dominant, Vector3 forward)
        {
            var list = new List<BodyCapsuleDef>();
            Transform T(HumanBodyBones b) => animator.GetBoneTransform(b);
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            List<Vector3> PointsOf(params HumanBodyBones[] set)
            {
                var r = new List<Vector3>();
                for (int i = 0; i < world.Length; i++)
                    if (Array.IndexOf(set, dominant[i]) >= 0) r.Add(world[i]);
                return r;
            }

            void Add(string name, HumanBodyBones boneA, Vector3 a, HumanBodyBones boneB, Vector3 b, float radius)
            {
                var ta = T(boneA);
                var tb = T(boneB);
                if (ta == null || tb == null || radius <= 0.005f) return;
                list.Add(new BodyCapsuleDef
                {
                    name = name,
                    boneA = boneA, localA = Quaternion.Inverse(ta.rotation) * (a - ta.position),
                    boneB = boneB, localB = Quaternion.Inverse(tb.rotation) * (b - tb.position),
                    radius = radius,
                });
            }

            // Spine: vertical, hips → upper chest, radius from the narrowest direction (front/back) minus a margin.
            var chestBone = T(HumanBodyBones.UpperChest) != null ? HumanBodyBones.UpperChest : HumanBodyBones.Chest;
            {
                Vector3 a = T(HumanBodyBones.Hips).position + Vector3.up * 0.06f;
                Vector3 b = T(chestBone).position;
                var pts = PointsOf(HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Hips);
                pts = pts.Where(p => p.y > a.y - 0.02f && p.y < b.y + 0.02f).ToList();
                Add("Spine", HumanBodyBones.Hips, a, chestBone, b, Quantile(pts.Select(p => SegmentDistance(p, a, b)), 0.1f) - 0.005f);
            }
            // Chest: horizontal capsule across the upper chest.
            {
                var pts = PointsOf(HumanBodyBones.UpperChest, HumanBodyBones.Chest);
                if (pts.Count > 10)
                {
                    Vector3 c = Vector3.zero;
                    foreach (var p in pts) c += p;
                    c /= pts.Count;
                    float depth = Quantile(pts.Select(p => Mathf.Abs(Vector3.Dot(p - c, forward))), 0.85f);
                    float width = Quantile(pts.Select(p => Mathf.Abs(Vector3.Dot(p - c, right))), 0.9f);
                    float radius = depth - 0.01f;
                    float half = Mathf.Max(0f, width - radius - 0.01f);
                    Add("Chest", chestBone, c - right * half, chestBone, c + right * half, radius);
                }
            }
            foreach (bool left in new[] { true, false })
            {
                var upper = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
                var lower = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
                var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                if (T(upper) == null || T(lower) == null || T(hand) == null) continue;
                Vector3 s = T(upper).position, e = T(lower).position, w = T(hand).position;
                Add(left ? "Left upper arm" : "Right upper arm", upper, s, lower, e,
                    Quantile(PointsOf(upper).Select(p => SegmentDistance(p, s, e)), 0.1f) - 0.003f);
                Add(left ? "Left forearm" : "Right forearm", lower, e, hand, w,
                    Quantile(PointsOf(lower).Select(p => SegmentDistance(p, e, w)), 0.1f) - 0.003f);
            }
            return list;
        }

        static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        static float Quantile(IEnumerable<float> values, float q)
        {
            var sorted = values.OrderBy(v => v).ToList();
            if (sorted.Count == 0) return 0f;
            int i = Mathf.Clamp(Mathf.RoundToInt(q * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[i];
        }

        /// <summary>Saves (or overwrites in place, keeping GUIDs) the generated meshes and body data.</summary>
        public static void Save(Result result)
        {
            PlayerPaths.EnsureFolder(PlayerPaths.ArtFolder);
            SaveMesh(result.Shirt, PlayerPaths.ShirtMesh);
            SaveMesh(result.BodyKit, PlayerPaths.BodyKitMesh);
            var data = AssetDatabase.LoadAssetAtPath<PlayerBodyData>(PlayerPaths.BodyData);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<PlayerBodyData>();
                AssetDatabase.CreateAsset(data, PlayerPaths.BodyData);
            }
            data.capsules = new List<BodyCapsuleDef>(result.Capsules);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }

        static void SaveMesh(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return;
            }
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
        }
    }
}
