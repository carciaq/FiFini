using System.Collections.Generic;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// Body measurements fitted to the character mesh by FiFini ▸ Player ▸ Build Player Assets
    /// (Art/Player/PlayerBodyData.asset): the shirt's collision capsules.
    /// </summary>
    public sealed class PlayerBodyData : ScriptableObject
    {
        public List<BodyCapsuleDef> capsules = new List<BodyCapsuleDef>();
    }
}
