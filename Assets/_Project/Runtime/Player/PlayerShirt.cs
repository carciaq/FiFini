using System.Collections.Generic;
using Fifini.Core.Player;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>How the player's shirt is animated.</summary>
    public enum ShirtSimulation
    {
        /// <summary>Our mass-spring cloth (<see cref="PlayerShirtCloth"/>) following the skinned shirt.</summary>
        FifiniCloth,
        /// <summary>Unity's built-in Cloth component on the skinned shirt (comparison).</summary>
        UnityCloth,
        /// <summary>Plain skinning, no simulation (reference).</summary>
        Skinned,
    }

    /// <summary>
    /// Switches the shirt between our cloth, Unity Cloth and plain skinning (the "our cloth vs Unity Cloth" comparison).
    /// All three use the same generated shirt mesh, kit material and body capsules.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerShirt : MonoBehaviour
    {
        static readonly List<PlayerShirt> All = new List<PlayerShirt>();

        [SerializeField] ShirtSimulation mode = ShirtSimulation.FifiniCloth;
        [SerializeField] PlayerShirtCloth fifiniCloth;
        [SerializeField] SkinnedMeshRenderer skinnedShirt;
        [SerializeField] UnityClothShirt unityCloth;

        public ShirtSimulation Mode
        {
            get => mode;
            set { mode = value; Apply(); }
        }

        public PlayerShirtCloth FifiniCloth => fifiniCloth;

        public void Configure(PlayerShirtCloth ours, SkinnedMeshRenderer skinned, UnityClothShirt unity, ShirtSimulation start)
        {
            fifiniCloth = ours;
            skinnedShirt = skinned;
            unityCloth = unity;
            mode = start;
            Apply();
        }

        void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            Apply();
        }

        void OnDisable() => All.Remove(this);

        void Apply()
        {
            bool ours = mode == ShirtSimulation.FifiniCloth;
            if (fifiniCloth != null && fifiniCloth.gameObject.activeSelf != ours) fifiniCloth.gameObject.SetActive(ours);
            if (skinnedShirt != null) skinnedShirt.enabled = !ours;
            if (unityCloth != null) unityCloth.SetSimulating(mode == ShirtSimulation.UnityCloth);
        }

        /// <summary>Cycles every shirt in the scene: ours → Unity Cloth → skinned → ours.</summary>
        public static ShirtSimulation CycleAll()
        {
            ShirtSimulation next = ShirtSimulation.FifiniCloth;
            if (All.Count > 0) next = (ShirtSimulation)(((int)All[0].mode + 1) % 3);
            foreach (var s in All) s.Mode = next;
            return next;
        }
    }
}
