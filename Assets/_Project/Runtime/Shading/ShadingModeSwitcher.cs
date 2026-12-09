using System;
using Fifini.Core.Settings;
using UnityEngine;

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// Sets the global shading keyword from <see cref="SimSettings.Shading"/> (read every frame, so the UI changes it
    /// live): Flat, Gouraud, Phong or PBR (CONTRACTS.md § 6). Every <c>Fifini/*</c> shader follows the keyword.
    ///
    /// Objects still drawn with URP Lit (materials of other workstreams that have not moved to Fifini/Shaded yet) are
    /// switched to Fifini/Shaded copies while a classic mode is active and get their own materials back in PBR mode,
    /// so the whole scene shows the evolution (<see cref="convertUrpLitMaterials"/>; play mode only, assets untouched).
    ///
    /// In edit mode (no simulation) the Scene view shows <see cref="EditModePreview"/>. Optional shortcuts in play
    /// mode: F1 Flat, F2 Gouraud, F3 Phong, F4 PBR (they write SimSettings, like the UI).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class ShadingModeSwitcher : MonoBehaviour
    {
        [Tooltip("Fifini/Shaded. Assigned by the scene build so player builds include the shader.")]
        [SerializeField] Shader shadedShader;

        [Tooltip("Mode shown in edit mode, and in play mode when there is no SimulationHost.")]
        [SerializeField] ShadingMode editModePreview = ShadingMode.Pbr;

        [Tooltip("Play mode: show URP Lit objects with Fifini/Shaded copies while Flat/Gouraud/Phong is active.")]
        [SerializeField] bool convertUrpLitMaterials = true;

        [Tooltip("Seconds between scans for renderers created after the mode changed (cloth, spawned objects).")]
        [SerializeField] float rescanInterval = 2f;

        [Tooltip("F1 Flat, F2 Gouraud, F3 Phong, F4 PBR (play mode).")]
        [SerializeField] bool keyboardShortcuts = true;

        LitMaterialSwap _swap;
        bool _applied;
        float _nextScan;

        /// <summary>The mode applied last (valid once the component has been enabled).</summary>
        public ShadingMode CurrentMode { get; private set; } = ShadingMode.Pbr;

        /// <summary>Raised after the global keyword changed.</summary>
        public event Action<ShadingMode> ModeChanged;

        public Shader ShadedShader
        {
            get => shadedShader;
            set { shadedShader = value; if (_swap != null) _swap.Shader = value; }
        }

        public ShadingMode EditModePreview
        {
            get => editModePreview;
            set => editModePreview = value;
        }

        public bool ConvertUrpLitMaterials
        {
            get => convertUrpLitMaterials;
            set => convertUrpLitMaterials = value;
        }

        public bool KeyboardShortcuts
        {
            get => keyboardShortcuts;
            set => keyboardShortcuts = value;
        }

        /// <summary>Renderers currently showing Fifini/Shaded copies of their URP Lit materials.</summary>
        public int SwappedRenderers => _swap != null ? _swap.SwappedRenderers : 0;

        void OnEnable()
        {
            if (shadedShader == null) shadedShader = FifiniShadedMaterials.FindShader();
            _swap = new LitMaterialSwap(shadedShader);
            _applied = false;
            Apply(DesiredMode());
        }

        void OnDisable()
        {
            _swap?.Dispose();
            _swap = null;
            ShadingKeywords.Apply(ShadingMode.Pbr);
            CurrentMode = ShadingMode.Pbr;
            _applied = false;
        }

        void Update()
        {
            if (Application.isPlaying && keyboardShortcuts) HandleShortcuts();

            var mode = DesiredMode();
            if (!_applied || mode != CurrentMode)
            {
                Apply(mode);
                return;
            }
            // Keyword state is global: re-assert it if something else (e.g. a domain reload) cleared it.
            if (ShadingKeywords.Current() != mode) ShadingKeywords.Apply(mode);

            if (SwapActive(mode) && Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + Mathf.Max(0.25f, rescanInterval);
                _swap.SwapScene();
            }
        }

        /// <summary>The mode from SimSettings in play mode, else <see cref="EditModePreview"/>.</summary>
        public ShadingMode DesiredMode()
        {
            if (Application.isPlaying)
            {
                var host = SimulationHost.Instance;
                if (host != null && host.Settings != null) return host.Settings.Shading;
            }
            return editModePreview;
        }

        void Apply(ShadingMode mode)
        {
            ShadingKeywords.Apply(mode);
            bool changed = !_applied || mode != CurrentMode;
            CurrentMode = mode;
            _applied = true;

            if (_swap != null)
            {
                _swap.Shader = shadedShader;
                if (SwapActive(mode))
                {
                    _swap.SwapScene();
                    _nextScan = Time.unscaledTime + Mathf.Max(0.25f, rescanInterval);
                }
                else _swap.RestoreAll();
            }
            if (changed) ModeChanged?.Invoke(mode);
        }

        bool SwapActive(ShadingMode mode) =>
            Application.isPlaying && convertUrpLitMaterials && mode != ShadingMode.Pbr && _swap != null && shadedShader != null;

        void HandleShortcuts()
        {
            ShadingMode? pick = null;
            if (ShadingInput.FunctionKeyPressed(1)) pick = ShadingMode.Flat;
            else if (ShadingInput.FunctionKeyPressed(2)) pick = ShadingMode.Gouraud;
            else if (ShadingInput.FunctionKeyPressed(3)) pick = ShadingMode.Phong;
            else if (ShadingInput.FunctionKeyPressed(4)) pick = ShadingMode.Pbr;
            if (pick == null) return;

            var host = SimulationHost.Instance;
            if (host != null && host.Settings != null) host.Settings.Shading = pick.Value;
            else editModePreview = pick.Value;
        }
    }
}
