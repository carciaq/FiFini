using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fifini.Core.Player;
using Fifini.Runtime.Player;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools
{
    /// <summary>Paths of the player's source and generated assets.</summary>
    public static class PlayerPaths
    {
        public const string SourceFolder = "Assets/_Project/Art/Characters/Player";
        public const string ClipFolder = SourceFolder + "/Animations";
        public const string Model = SourceFolder + "/Player.fbx";

        public const string ArtFolder = "Assets/_Project/Art/Player";
        public const string Controller = ArtFolder + "/PlayerAnimator.controller";
        public const string Profiles = ArtFolder + "/PlayerKickProfiles.asset";
        public const string BodyData = ArtFolder + "/PlayerBodyData.asset";
        public const string BodyKitMesh = ArtFolder + "/PlayerBodyKit.asset";
        public const string ShirtMesh = ArtFolder + "/PlayerShirt.asset";

        public const string RenderingFolder = "Assets/_Project/Rendering/Player";
        public const string TextureFolder = RenderingFolder + "/Textures";
        public const string MaterialFolder = RenderingFolder + "/Materials";

        public static string Clip(string fileName) => $"{ClipFolder}/{fileName}.fbx";

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }

    /// <summary>What each imported clip is for (file name → role) and how it must be imported.</summary>
    public static class PlayerClips
    {
        public enum RootMode { InPlace, RootMotion }

        public sealed class Role
        {
            public string File;
            public string ClipName;
            public bool Loop;
            public RootMode Root;
            /// <summary>Kick clips get the foot-contact event.</summary>
            public KickStyle? Kick;
        }

        public static readonly Role[] Roles =
        {
            new Role { File = "OffensiveIdle", ClipName = "Idle", Loop = true, Root = RootMode.InPlace },
            new Role { File = "JogForward", ClipName = "Jog", Loop = true, Root = RootMode.RootMotion },
            new Role { File = "JogForwardDiagonal", ClipName = "JogDiagonal", Loop = true, Root = RootMode.RootMotion },
            new Role { File = "StrikeFowardJog", ClipName = "InstepStrike", Root = RootMode.RootMotion, Kick = KickStyle.InstepStrike },
            new Role { File = "SoccerPenaltyKick", ClipName = "Penalty", Root = RootMode.RootMotion, Kick = KickStyle.Penalty },
            new Role { File = "SoccerPass", ClipName = "SidePass", Root = RootMode.RootMotion, Kick = KickStyle.SidePass },
            new Role { File = "GoalkeeperIdle", ClipName = "KeeperIdle", Loop = true, Root = RootMode.InPlace },
            new Role { File = "GoalkeeperDivingLeft", ClipName = "KeeperDiveA", Root = RootMode.RootMotion },
            new Role { File = "GoalkeeperDivingRight", ClipName = "KeeperDiveB", Root = RootMode.RootMotion },
            new Role { File = "GoalkeeperCatch", ClipName = "KeeperCatch", Root = RootMode.RootMotion },
            new Role { File = "Jumping", ClipName = "WallJump", Root = RootMode.InPlace },
        };

        public static Role ForPath(string assetPath)
        {
            string file = Path.GetFileNameWithoutExtension(assetPath);
            return Roles.FirstOrDefault(r => r.File == file);
        }

        public static Role ForKick(KickStyle style) => Roles.First(r => r.Kick == style);

        /// <summary>The main clip of an imported FBX (the longest non-preview clip).</summary>
        public static AnimationClip Load(string fileName)
        {
            return AssetDatabase.LoadAllAssetsAtPath(PlayerPaths.Clip(fileName))
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .OrderByDescending(c => c.length)
                .FirstOrDefault();
        }

        /// <summary>Normalized contact time for a kick: the detected value from the profiles asset, or the default.</summary>
        public static float ContactTime(KickStyle style)
        {
            var profiles = AssetDatabase.LoadAssetAtPath<PlayerKickProfiles>(PlayerPaths.Profiles);
            return profiles != null ? profiles.For(style).contactTime : PlayerKickProfiles.DefaultProfile(style).ContactTime;
        }
    }

    /// <summary>
    /// Import rules for everything under Art/Characters/Player (applied by <see cref="PlayerModelPostprocessor"/> on
    /// every import and by FiFini ▸ Player ▸ Build Player Assets, which also saves them in the .meta files):
    /// <list type="bullet">
    /// <item>Humanoid rig. Player.fbx creates the avatar (and is readable, so the kit tools can read the body mesh);
    /// every clip copies Player's avatar.</item>
    /// <item>Idle and jog clips loop; idles are in place; jogs, kicks and keeper moves keep their horizontal root
    /// motion (no "In Place"), with rotation and height baked into the pose (based on the original).</item>
    /// <item>The kick clips get the <c>OnFootContact</c> animation event at the foot-contact time.</item>
    /// </list>
    /// </summary>
    public static class PlayerImportRules
    {
        public static bool IsPlayerAsset(string path) =>
            path.Replace('\\', '/').StartsWith(PlayerPaths.SourceFolder + "/") &&
            path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

        public static bool IsModel(string path) => path.Replace('\\', '/') == PlayerPaths.Model;

        /// <summary>Rig settings. Returns false if a clip could not get Player's avatar yet.</summary>
        public static bool ApplyRig(ModelImporter importer, string path)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            if (IsModel(path))
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.isReadable = true;
                importer.importAnimation = false;
                return true;
            }
            importer.importAnimation = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            var avatar = AssetDatabase.LoadAllAssetsAtPath(PlayerPaths.Model).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isHuman) return false;
            importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            importer.sourceAvatar = avatar;
            return true;
        }

        /// <summary>Clip settings (loop, root motion, contact event) for a clip file.</summary>
        public static ModelImporterClipAnimation[] ClipSettings(ModelImporter importer, string path)
        {
            var role = PlayerClips.ForPath(path);
            if (role == null) return null;
            var source = importer.clipAnimations;
            if (source == null || source.Length == 0) source = importer.defaultClipAnimations;
            if (source == null || source.Length == 0) return null;

            // Keep the longest take (Mixamo files may carry an extra empty one).
            var clip = source.OrderByDescending(c => c.lastFrame - c.firstFrame).First();
            clip.name = role.ClipName;
            clip.loopTime = role.Loop;
            clip.loopPose = role.Loop;
            clip.lockRootRotation = true;
            clip.keepOriginalOrientation = true;
            clip.lockRootHeightY = true;
            clip.keepOriginalPositionY = true;
            clip.lockRootPositionXZ = role.Root == PlayerClips.RootMode.InPlace;
            clip.keepOriginalPositionXZ = true;

            var events = new List<AnimationEvent>();
            if (clip.events != null)
                events.AddRange(clip.events.Where(e => e.functionName != PlayerAnimatorIds.FootContactEvent));
            if (role.Kick.HasValue)
            {
                events.Add(new AnimationEvent
                {
                    functionName = PlayerAnimatorIds.FootContactEvent,
                    time = Mathf.Clamp01(PlayerClips.ContactTime(role.Kick.Value)), // normalized in the importer
                });
            }
            clip.events = events.ToArray();
            return new[] { clip };
        }

        /// <summary>Applies every rule to an importer and saves + reimports it (persists them in the .meta).</summary>
        public static void ApplyAndReimport(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) return;
            ApplyRig(importer, path);
            var clips = IsModel(path) ? null : ClipSettings(importer, path);
            if (clips != null) importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }
    }

    /// <summary>
    /// Applies <see cref="PlayerImportRules"/> to every FBX under Art/Characters/Player when it is imported, so the user
    /// only has to reimport the folder (right-click ▸ Reimport). The FBX files themselves are never modified.
    /// </summary>
    public sealed class PlayerModelPostprocessor : AssetPostprocessor
    {
        static bool _retryScheduled;

        public override uint GetVersion() => 3;

        void OnPreprocessModel()
        {
            if (!PlayerImportRules.IsPlayerAsset(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            if (!PlayerImportRules.ApplyRig(importer, assetPath)) ScheduleClipRetry();
        }

        void OnPreprocessAnimation()
        {
            if (!PlayerImportRules.IsPlayerAsset(assetPath) || PlayerImportRules.IsModel(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            var clips = PlayerImportRules.ClipSettings(importer, assetPath);
            if (clips != null) importer.clipAnimations = clips;
        }

        /// <summary>A clip imported before Player.fbx had an avatar: reimport the clips once Player is done.</summary>
        static void ScheduleClipRetry()
        {
            if (_retryScheduled) return;
            _retryScheduled = true;
            EditorApplication.delayCall += () =>
            {
                _retryScheduled = false;
                var avatar = AssetDatabase.LoadAllAssetsAtPath(PlayerPaths.Model).OfType<Avatar>().FirstOrDefault();
                if (avatar == null || !avatar.isHuman)
                {
                    Debug.LogWarning("[FiFini] Player.fbx has no humanoid avatar yet; reimport Art/Characters/Player " +
                                     "(or run FiFini ▸ Player ▸ Build Player Assets).");
                    return;
                }
                foreach (var role in PlayerClips.Roles)
                    PlayerImportRules.ApplyAndReimport(PlayerPaths.Clip(role.File));
            };
        }
    }
}
