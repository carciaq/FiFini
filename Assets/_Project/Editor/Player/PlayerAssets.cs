using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fifini.Runtime.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Fifini.EditorTools
{
    /// <summary>
    /// One entry point for every generated player asset, in dependency order:
    /// <list type="number">
    /// <item>Import rules on Art/Characters/Player (Humanoid, avatar copy, loops, root motion) — saved to the .meta files.</item>
    /// <item>Contact detection on the kick clips → PlayerKickProfiles.asset → clips reimported with the
    /// <c>OnFootContact</c> event at the detected frame.</item>
    /// <item>PlayerAnimator.controller.</item>
    /// <item>Shirt mesh, body kit mesh, capsules (PlayerKitBuilder) and kit textures/materials (two kits).</item>
    /// </list>
    /// Menu: FiFini ▸ Player ▸ Build Player Assets (rebuilds everything). The scene step only builds what is missing.
    /// </summary>
    public static class PlayerAssets
    {
        public sealed class Bundle
        {
            public AnimatorController Controller;
            public PlayerKickProfiles Profiles;
            public PlayerBodyData Body;
            public Mesh BodyKit, Shirt;
            public PlayerKitMaterials.KitMaterials KickerKit, KeeperKit, DefenderKit;
            public bool Valid => Controller != null && BodyKit != null && Shirt != null && Body != null &&
                                 KickerKit != null && KeeperKit != null && DefenderKit != null;
        }

        [MenuItem("FiFini/Player/Build Player Assets", priority = 700)]
        public static void BuildAllFromMenu()
        {
            var log = new StringBuilder();
            var bundle = Ensure(true, log);
            Debug.Log($"[FiFini] Player assets {(bundle.Valid ? "built" : "INCOMPLETE")}:\n{log}");
            if (bundle.Profiles != null) Selection.activeObject = bundle.Profiles;
        }

        [MenuItem("FiFini/Player/Reimport Player Animations", priority = 701)]
        public static void ReimportFromMenu()
        {
            ApplyImportRules(true);
            Debug.Log("[FiFini] Player.fbx and its clips reimported as Humanoid (contact events from PlayerKickProfiles).");
        }

        [MenuItem("FiFini/Player/Detect Kick Contact Frames", priority = 702)]
        public static void DetectFromMenu()
        {
            var profiles = EnsureProfiles();
            var report = PlayerContactDetection.Detect(profiles);
            AssetDatabase.SaveAssets();
            ReimportKickClips();
            Debug.Log("[FiFini] Kick contact frames:\n" + string.Join("\n", report) +
                      "\nCheck them in the clip preview (Inspector ▸ Animation ▸ Events) and edit PlayerKickProfiles if needed, " +
                      "then run FiFini ▸ Player ▸ Reimport Player Animations.");
        }

        /// <summary>Builds what is missing (or everything when <paramref name="force"/>). Never throws.</summary>
        public static Bundle Ensure(bool force, StringBuilder log = null)
        {
            log ??= new StringBuilder();
            var bundle = new Bundle();
            if (!File.Exists(PlayerPaths.Model))
            {
                log.AppendLine($"missing {PlayerPaths.Model}");
                return bundle;
            }

            // 1. Import rules.
            bool reimported = ApplyImportRules(force);
            if (reimported) log.AppendLine("reimported Player.fbx and clips as Humanoid");

            // 2. Contact detection.
            bundle.Profiles = EnsureProfiles();
            bool needDetection = force || reimported || bundle.Profiles.All().Any(p => !p.data.detected);
            if (needDetection)
            {
                var before = bundle.Profiles.All().Select(p => p.data.contactTime).ToArray();
                foreach (var line in PlayerContactDetection.Detect(bundle.Profiles)) log.AppendLine("contact: " + line);
                AssetDatabase.SaveAssets();
                var after = bundle.Profiles.All().Select(p => p.data.contactTime).ToArray();
                if (force || reimported || !before.SequenceEqual(after)) ReimportKickClips();
            }

            // 3. Animator controller.
            bundle.Controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerPaths.Controller);
            if (force || reimported || bundle.Controller == null)
            {
                bundle.Controller = PlayerAnimatorBuilder.Build();
                log.AppendLine("animator controller: " + PlayerPaths.Controller);
            }

            // 4. Kit meshes, capsules, materials.
            bundle.BodyKit = AssetDatabase.LoadAssetAtPath<Mesh>(PlayerPaths.BodyKitMesh);
            bundle.Shirt = AssetDatabase.LoadAssetAtPath<Mesh>(PlayerPaths.ShirtMesh);
            bundle.Body = AssetDatabase.LoadAssetAtPath<PlayerBodyData>(PlayerPaths.BodyData);
            if (force || bundle.BodyKit == null || bundle.Shirt == null || bundle.Body == null)
            {
                try
                {
                    var result = PlayerKitBuilder.Build();
                    PlayerKitBuilder.Save(result);
                    log.AppendLine("kit: " + result.Report);
                }
                catch (System.Exception e)
                {
                    log.AppendLine("kit FAILED: " + e.Message);
                    Debug.LogException(e);
                }
                bundle.BodyKit = AssetDatabase.LoadAssetAtPath<Mesh>(PlayerPaths.BodyKitMesh);
                bundle.Shirt = AssetDatabase.LoadAssetAtPath<Mesh>(PlayerPaths.ShirtMesh);
                bundle.Body = AssetDatabase.LoadAssetAtPath<PlayerBodyData>(PlayerPaths.BodyData);
            }
            bundle.KickerKit = PlayerKitMaterials.Ensure(KitDesign.Kicker(), force);
            bundle.KeeperKit = PlayerKitMaterials.Ensure(KitDesign.Goalkeeper(), force);
            bundle.DefenderKit = PlayerKitMaterials.Ensure(KitDesign.Defender(), force);
            AssetDatabase.SaveAssets();
            return bundle;
        }

        static PlayerKickProfiles EnsureProfiles()
        {
            PlayerPaths.EnsureFolder(PlayerPaths.ArtFolder);
            var profiles = AssetDatabase.LoadAssetAtPath<PlayerKickProfiles>(PlayerPaths.Profiles);
            if (profiles != null) return profiles;
            profiles = ScriptableObject.CreateInstance<PlayerKickProfiles>();
            AssetDatabase.CreateAsset(profiles, PlayerPaths.Profiles);
            AssetDatabase.SaveAssets();
            return profiles;
        }

        /// <summary>Applies the import rules where they differ (or everywhere when forced). Returns true if anything was reimported.</summary>
        static bool ApplyImportRules(bool force)
        {
            bool any = false;
            var model = AssetImporter.GetAtPath(PlayerPaths.Model) as ModelImporter;
            if (model == null) return false;
            bool modelOk = model.animationType == ModelImporterAnimationType.Human &&
                           model.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel && model.isReadable;
            if (force || !modelOk)
            {
                PlayerImportRules.ApplyAndReimport(PlayerPaths.Model);
                any = true;
            }
            foreach (var role in PlayerClips.Roles)
            {
                string path = PlayerPaths.Clip(role.File);
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;
                bool ok = importer.animationType == ModelImporterAnimationType.Human &&
                          importer.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && importer.sourceAvatar != null &&
                          importer.clipAnimations != null && importer.clipAnimations.Length == 1 &&
                          importer.clipAnimations[0].name == role.ClipName;
                if (!force && ok) continue;
                PlayerImportRules.ApplyAndReimport(path);
                any = true;
            }
            return any;
        }

        static void ReimportKickClips()
        {
            foreach (var role in PlayerClips.Roles.Where(r => r.Kick.HasValue))
                PlayerImportRules.ApplyAndReimport(PlayerPaths.Clip(role.File));
        }
    }
}
