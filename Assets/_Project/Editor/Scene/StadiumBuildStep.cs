using Fifini.Runtime.Stadium;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 130: stadium surroundings — four stands with a procedural crowd (open corners), LED advertising
    /// boards with generic text, and four floodlight towers in the corners (spot lights + emissive lamp banks,
    /// driven by <see cref="LightingPresets"/>). Low-poly, built to read well from the broadcast camera.
    /// </summary>
    public sealed class StadiumBuildStep : ISceneBuildStep
    {
        public int Order => 130;
        public string Name => "B4 Stadium (stands, ad boards, floodlight towers)";

        /// <summary>Registry key (B4-internal) of the floodlight towers root.</summary>
        public const string FloodlightsKey = "B4.Floodlights";

        public const string StandMaterialPath = SceneAssets.EnvironmentMaterials + "/StadiumStand.mat";

        public void Build(SceneBuildContext ctx)
        {
            var root = ctx.Create("Stadium", ctx.Environment);
            BuildStands(root.transform);
            BuildBoards(root.transform);
            var towers = BuildFloodlights(root.transform);
            ctx.Register(FloodlightsKey, towers);
            SceneAssets.MarkStatic(root);
        }

        // ---------------------------------------------------------------------------------------------------
        static void BuildStands(Transform parent)
        {
            var mat = SceneAssets.LoadOrCreateMaterial(StandMaterialPath, "Fifini/StadiumStand", null);
            var stands = new GameObject("Stands");
            stands.transform.SetParent(parent, false);

            float hw = StadiumLayout.HalfWidth, L = StadiumLayout.PitchLength;
            float sideFront = hw + StadiumLayout.StandSetbackSide;
            float endFront = StadiumLayout.StandSetbackEnd;
            float sideLength = L + 4f;
            float endLength = 2f * sideFront;

            var main = new StandProfile();                                         // broadcast side (−X), two tiers
            var opposite = new StandProfile { LowerRows = 22, UpperRows = 14 };    // +X side
            var end = new StandProfile { LowerRows = 30, LowerTread = 0.8f, LowerRiser = 0.45f, UpperRows = 0, RoofCover = 0.7f };

            Place(stands.transform, "Main Stand (-X)", StandMeshBuilder.Build(main, sideLength, "Main Stand"), mat,
                new Vector3(-sideFront, 0f, L * 0.5f), Vector3.left);
            Place(stands.transform, "Opposite Stand (+X)", StandMeshBuilder.Build(opposite, sideLength, "Opposite Stand"), mat,
                new Vector3(sideFront, 0f, L * 0.5f), Vector3.right);
            var endMesh = StandMeshBuilder.Build(end, endLength, "End Stand");
            Place(stands.transform, "End Stand (behind goal)", endMesh, mat, new Vector3(0f, 0f, -endFront), Vector3.back);
            Place(stands.transform, "End Stand (far)", endMesh, mat, new Vector3(0f, 0f, L + endFront), Vector3.forward);
        }

        static void Place(Transform parent, string name, Mesh mesh, Material mat, Vector3 front, Vector3 outward)
        {
            var go = SceneAssets.MeshObject(name, parent, mesh, mat, ShadowCastingMode.On);
            go.transform.localPosition = front;
            go.transform.localRotation = Quaternion.LookRotation(outward, Vector3.up);
        }

        // ---------------------------------------------------------------------------------------------------
        static void BuildBoards(Transform parent)
        {
            var tex = AdBoardTexture.LoadOrCreate();
            var mat = SceneAssets.LitMaterial("AdBoards", Color.white, 0f, 0.55f, m =>
            {
                if (tex != null) m.SetTexture("_BaseMap", tex);
                SceneAssets.EnableEmission(m, new Color(0.9f, 0.9f, 0.9f), tex);
            });
            var boards = new GameObject("Advertising Boards");
            boards.transform.SetParent(parent, false);

            float hw = StadiumLayout.HalfWidth, L = StadiumLayout.PitchLength;
            float sx = hw + StadiumLayout.BoardOffsetSide;
            float ez = StadiumLayout.BoardOffsetEnd;
            float ex = hw - 4f;

            // Each run: start → end (on the ground), boards face toward the pitch.
            AddRun(boards.transform, "Boards -X", mat, new Vector3(-sx, 0f, -1f), new Vector3(-sx, 0f, L + 1f), Vector3.right, 0);
            AddRun(boards.transform, "Boards +X", mat, new Vector3(sx, 0f, -1f), new Vector3(sx, 0f, L + 1f), Vector3.left, 3);
            AddRun(boards.transform, "Boards behind goal", mat, new Vector3(-ex, 0f, -ez), new Vector3(ex, 0f, -ez), Vector3.forward, 1);
            AddRun(boards.transform, "Boards far end", mat, new Vector3(-ex, 0f, L + ez), new Vector3(ex, 0f, L + ez), Vector3.back, 5);
        }

        static void AddRun(Transform parent, string name, Material mat, Vector3 start, Vector3 end, Vector3 facing, int adOffset)
        {
            var b = new SceneMeshBuilder();
            Vector3 along = (end - start).normalized;
            float total = Vector3.Distance(start, end);
            int count = Mathf.Max(1, Mathf.RoundToInt(total / StadiumLayout.BoardSegment));
            float seg = total / count;
            float h = StadiumLayout.BoardHeight;
            float thick = 0.12f;
            Vector3 back = -facing.normalized;
            Vector3 lean = back * (h * Mathf.Tan(8f * Mathf.Deg2Rad));   // boards lean back slightly
            Vector2 darkV = AdBoardTexture.RowV(AdBoardTexture.AdCount);
            Vector2 darkUv = new Vector2(0.5f, (darkV.x + darkV.y) * 0.5f);
            var white = Color.white;

            for (int i = 0; i < count; i++)
            {
                Vector3 a = start + along * (i * seg + 0.03f);
                Vector3 c = start + along * ((i + 1) * seg - 0.03f);
                Vector3 up = Vector3.up * h;
                Vector2 v = AdBoardTexture.RowV((i + adOffset) % AdBoardTexture.AdCount);

                // Front (textured). u runs along the board as seen from the pitch.
                Vector3 frontNormal = Vector3.Cross(up + lean, along).normalized;
                if (Vector3.Dot(frontNormal, facing) < 0f) frontNormal = -frontNormal;
                bool flipU = Vector3.Dot(Vector3.Cross(Vector3.up, facing), along) > 0f; // keep text left-to-right for the viewer
                float u0 = flipU ? 1f : 0f, u1 = flipU ? 0f : 1f;
                b.AddQuad(a, c, c + up + lean, a + up + lean, frontNormal, white,
                    new Vector2(u0, v.x), new Vector2(u1, v.x), new Vector2(u1, v.y), new Vector2(u0, v.y));

                // Top, back and ends (dark).
                Vector3 bt = back * thick;
                b.AddQuad(a + up + lean, c + up + lean, c + up + lean + bt, a + up + lean + bt, Vector3.up, white,
                    darkUv, darkUv, darkUv, darkUv);
                b.AddQuad(a + bt, c + bt, c + up + lean + bt, a + up + lean + bt, -frontNormal, white,
                    darkUv, darkUv, darkUv, darkUv);
                b.AddQuad(a, a + bt, a + up + lean + bt, a + up + lean, -along, white, darkUv, darkUv, darkUv, darkUv);
                b.AddQuad(c, c + bt, c + up + lean + bt, c + up + lean, along, white, darkUv, darkUv, darkUv, darkUv);
            }
            SceneAssets.MeshObject(name, parent, b.ToMesh(name), mat, ShadowCastingMode.On);
        }

        // ---------------------------------------------------------------------------------------------------
        static GameObject BuildFloodlights(Transform parent)
        {
            var steel = SceneAssets.LitMaterial("FloodlightSteel", new Color(0.45f, 0.47f, 0.5f), 0.7f, 0.45f);
            var lamp = SceneAssets.LitMaterial("FloodlightLamp", new Color(0.9f, 0.9f, 0.88f), 0f, 0.8f,
                m => SceneAssets.EnableEmission(m, new Color(1f, 0.97f, 0.9f) * 0.5f));

            var root = new GameObject("Floodlight Towers");
            root.transform.SetParent(parent, false);
            float hw = StadiumLayout.HalfWidth, L = StadiumLayout.PitchLength;
            float x = hw + StadiumLayout.StandSetbackSide + 7f;
            float zNear = -StadiumLayout.StandSetbackEnd - 5f, zFar = L + StadiumLayout.StandSetbackEnd + 5f;
            const float height = 45f;

            var towers = new[]
            {
                (new Vector3(x, 0f, zNear), new Vector3(0f, 0f, 22f)),
                (new Vector3(-x, 0f, zNear), new Vector3(0f, 0f, 22f)),
                (new Vector3(x, 0f, zFar), new Vector3(0f, 0f, L - 22f)),
                (new Vector3(-x, 0f, zFar), new Vector3(0f, 0f, L - 22f)),
            };
            int n = 0;
            foreach (var (basePos, aim) in towers)
            {
                var tower = new GameObject($"Floodlight Tower {++n}");
                tower.transform.SetParent(root.transform, false);
                tower.transform.localPosition = basePos;

                SceneAssets.Tube("Mast", tower.transform, Vector3.zero, Vector3.up * height, 0.8f, steel);
                SceneAssets.Tube("Mast Upper", tower.transform, Vector3.up * (height * 0.6f), Vector3.up * (height + 1f), 0.55f, steel);

                Vector3 headPos = basePos + Vector3.up * (height + 2.5f);
                var head = new GameObject("Head");
                head.transform.SetParent(tower.transform, false);
                head.transform.localPosition = Vector3.up * (height + 2.5f);
                head.transform.rotation = Quaternion.LookRotation((aim - headPos).normalized, Vector3.up);

                var frame = SceneAssets.Primitive(PrimitiveType.Cube, "Frame", head.transform, steel);
                frame.transform.localScale = new Vector3(10f, 5.5f, 0.8f);
                var panel = SceneAssets.Primitive(PrimitiveType.Cube, "Lamp Panel", head.transform, lamp);
                panel.transform.localPosition = new Vector3(0f, 0f, 0.45f);
                panel.transform.localScale = new Vector3(9.4f, 4.9f, 0.12f);
                panel.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

                var lightGo = new GameObject("Spot");
                lightGo.transform.SetParent(head.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0f, 1f);
                var spot = lightGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(0.95f, 0.97f, 1f);
                spot.range = 260f;
                spot.spotAngle = 62f;
                spot.innerSpotAngle = 35f;
                spot.shadows = LightShadows.None;
                spot.intensity = 0f;
                spot.enabled = false;
            }
            return root;
        }
    }
}
