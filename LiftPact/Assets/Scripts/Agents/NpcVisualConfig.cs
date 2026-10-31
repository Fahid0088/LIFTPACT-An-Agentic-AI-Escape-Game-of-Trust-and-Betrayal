using UnityEngine;

namespace LiftPact.Agents
{
    /// <summary>Where a character's eyes go during an idle tell (04 §3).</summary>
    public enum NpcTellLook { Down, Player, Iris, Exit }

    /// <summary>Personality data stored on a character prefab, read by NpcAnimator.</summary>
    public class NpcVisualConfig : MonoBehaviour
    {
        [SerializeField] private NpcTellLook tellLook;

        public NpcTellLook TellLook => tellLook;

        public void Configure(NpcTellLook look) => tellLook = look;
    }
}
