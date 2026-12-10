using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// Asset helpers for B4's build steps. Materials and textures are created once, at fixed paths inside B4's
    /// folders, and reused on later builds, so tweaks made by eye in the Inspector survive a rebuild
    /// (delete the asset to get the defaults back). Commit them, with their .meta files, after the first build.
    /// </summary>
    public static class SceneAssets
    {
        public const string PitchMaterials = "Assets/_Project/Rendering/Pitch/Materials";
        public const string EnvironmentMaterials = "Assets/_Project/Rendering/Environment/Materials";
        public const string EnvironmentTextures = "Assets/_Project/Rendering/Environment/Textures";
        public const string SettingsFolder = "Assets/_Project/Rendering/Settings";

        public const string UrpLit = "Universal Render Pipeline/Lit";

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        public static Shader FindShader(string name)
        {
            var shader = Shader.Find(name);
            if (shader == null)
            {
                Debug.LogWarning($"[FiFini] Shader '{name}' not found; using URP Lit instead.");
                shader = Shader.Find(UrpLit);
            }
            return shader;
        }

        /// <summary>Loads the material at <paramref name="path"/> or creates it with <paramref name="shaderName"/>
        /// and runs <paramref name="init"/> on it (only on creation). If the asset exists but uses another shader
        /// (e.g. a missing custom shader fell back to Lit earlier), it is re-created.</summary>
        public static Material LoadOrCreateMaterial(string path, string shaderName, Action<Material> init)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = FindShader(shaderName);
            if (mat != null && mat.shader == shader) return EnableInstancing(mat);
            if (mat != null)
            {
                mat.shader = shader;
                init?.Invoke(mat);
                EnableInstancing(mat);
                EditorUtility.SetDirty(mat);
                return mat;
            }
            EnsureFolder(System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/'));
            mat = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            init?.Invoke(mat);
            EnableInstancing(mat);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>GPU instancing on (G1d): repeated objects that are not static-batched (or when the SRP batcher
        /// is off) draw in one call. Applied on every build, also to existing materials.</summary>
        public static Material EnableInstancing(Material m)
        {
            if (m != null && !m.enableInstancing)
            {
                m.enableInstancing = true;
                EditorUtility.SetDirty(m);
            }
            return m;
        }

        /// <summary>URP Lit material with the given colour / metallic / smoothness (created once).</summary>
        public static Material LitMaterial(string fileName, Color color, float metallic, float smoothness,
            Action<Material> extra = null)
        {
            return LoadOrCreateMaterial($"{EnvironmentMaterials}/{fileName}.mat", UrpLit, m =>
            {
                SetColor(m, "_BaseColor", color);
                SetFloat(m, "_Metallic", metallic);
                SetFloat(m, "_Smoothness", smoothness);
                extra?.Invoke(m);
            });
        }

        /// <summary>Turns on URP Lit emission with an HDR colour (and optional emission map).</summary>
        public static void EnableEmission(Material m, Color hdrColor, Texture map = null)
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            SetColor(m, "_EmissionColor", hdrColor);
            if (map != null && m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", map);
        }

        /// <summary>URP Lit: render both faces (flags, thin sheets).</summary>
        public static void DoubleSided(Material m)
        {
            SetFloat(m, "_Cull", (float)CullMode.Off);
            m.doubleSidedGI = true;
        }

        public static void SetFloat(Material m, string prop, float value)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, value);
        }

        public static void SetColor(Material m, string prop, Color value)
        {
            if (m.HasProperty(prop)) m.SetColor(prop, value);
        }

        /// <summary>Removes the collider a primitive comes with (decoration should not take part in physics).</summary>
        public static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material mat,
            bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            if (!keepCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.DestroyImmediate(col);
            }
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>Cylinder primitive from <paramref name="a"/> to <paramref name="b"/> (world space under parent).</summary>
        public static GameObject Tube(string name, Transform parent, Vector3 a, Vector3 b, float radius, Material mat,
            bool keepCollider = false)
        {
            var go = Primitive(PrimitiveType.Cylinder, name, parent, mat, keepCollider);
            Vector3 d = b - a;
            go.transform.localPosition = (a + b) * 0.5f;
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d.normalized);
            go.transform.localScale = new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f);
            return go;
        }

        public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material mat,
            ShadowCastingMode shadows = ShadowCastingMode.On)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows;
            r.receiveShadows = true;
            return go;
        }

        /// <summary>Marks decoration that never moves as static, including batching-static (G1d): Unity merges the
        /// meshes that share a material when the scene loads / at build time, which cuts the stadium's draw calls.
        /// Don't use it on objects that move or are enabled/disabled per frame.</summary>
        public static void MarkStatic(GameObject go)
        {
            GameObjectUtility.SetStaticEditorFlags(go,
                StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic | StaticEditorFlags.OccludeeStatic);
            foreach (Transform child in go.transform) MarkStatic(child.gameObject);
        }
    }
}
