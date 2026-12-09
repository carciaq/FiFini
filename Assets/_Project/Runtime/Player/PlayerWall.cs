using System.Collections.Generic;
using Fifini.Runtime.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// Free-kick wall made of copies of the player (C2's <see cref="ISetPieceWallVisual"/>, priority 10 above the
    /// capsule mannequins). Each member is a <see cref="PlayerCharacter"/> stepped by the simulation clock: idle while
    /// the wall stands, the <c>WallJump</c> clip (from its take-off) when the director's jump starts. Visual only: the
    /// ball collides with the director's wall capsules, and the clip's own jump is not stretched to the capsules'
    /// jump profile (they differ by a few centimetres).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerWall : MonoBehaviour, ISetPieceWallVisual
    {
        [SerializeField] List<PlayerCharacter> members = new List<PlayerCharacter>();
        [Tooltip("Normalized time of the WallJump clip at take-off (the clip starts with a crouch).")]
        [SerializeField] float takeOffTime = 0.33f;

        int _shown;
        bool _jumping;

        public int Priority => 10;
        public IReadOnlyList<PlayerCharacter> Members => members;

        public void Configure(IEnumerable<PlayerCharacter> wallMembers)
        {
            members = new List<PlayerCharacter>(wallMembers);
            foreach (var m in members)
                if (m != null) m.gameObject.SetActive(false);
        }

        public void Show(IReadOnlyList<Vector3> feet, Vector3 lookAt)
        {
            _shown = 0;
            _jumping = false;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null) continue;
                bool on = feet != null && i < feet.Count;
                if (m.gameObject.activeSelf != on) m.gameObject.SetActive(on);
                if (!on) continue;
                Vector3 d = lookAt - feet[i];
                d.y = 0f;
                m.Teleport(feet[i], d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d.normalized) : m.transform.rotation);
                m.Play(PlayerAnimatorIds.Idle);
                _shown++;
            }
        }

        public void SetJumpHeight(float height)
        {
            bool jump = height > 0.01f;
            if (jump == _jumping) return;
            _jumping = jump;
            if (!jump) return; // the clip lands by itself; the next Show resets to idle
            for (int i = 0; i < _shown && i < members.Count; i++)
                if (members[i] != null && members[i].gameObject.activeSelf)
                    members[i].Play(PlayerAnimatorIds.WallJump, takeOffTime);
        }
    }
}
