using System.Collections.Generic;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Interaction;
using LiftPact.Items;
using LiftPact.World;

namespace LiftPact.UI
{
    /// <summary>
    /// One-time contextual hints: the first item, the first locked door, the first person you can talk to, the first promise,
    /// the first betrayal you witness. Each shows once ever (PlayerPrefs; Settings can bring them back), one at a time.
    /// </summary>
    public class HintDirector
    {
        public const float Seconds = 7f;

        private readonly HudView hud;
        private readonly UITheme theme;
        private readonly Queue<(string id, Sprite icon, string text)> queue = new Queue<(string, Sprite, string)>();
        private readonly HashSet<string> queued = new HashSet<string>();

        public HintDirector(HudView hud, UITheme theme)
        {
            this.hud = hud;
            this.theme = theme;
        }

        public void Tick(IInteractable target, bool pactCardOpen)
        {
            if (target is PickupItem) Request("item");
            else if (target is LockedDoor door && !door.IsDone) Request("door");
            else if (target is NpcInteractable) Request("npc");
            if (pactCardOpen) Request("promise");

            if (queue.Count == 0 || hud.HintVisible) return;
            var (id, icon, text) = queue.Dequeue();
            GameSettings.MarkHintSeen(id);
            hud.ShowHint(icon, text, Seconds);
        }

        public void OnEvent(WorldEvent e)
        {
            if (e.type == WorldEventType.PromiseBroken && e.witnesses.Contains(CharacterIdentity.PlayerId)) Request("betrayal");
        }

        public void Request(string id)
        {
            if (GameSettings.HintSeen(id) || !queued.Add(id)) return;
            var (icon, text) = id switch
            {
                "item" => (theme.iconKey, "Pick it up with E. Others notice who holds what, and things can be traded or kept back."),
                "door" => (theme.iconDoor, "Locked. Someone may have the key, or know where it is. Ask around."),
                "npc" => (theme.iconTalk, "Talk with E. Type anything you like, or use the plaques. They remember."),
                "promise" => (theme.iconPact, "Seal the pact, and the hotel itself checks it. Keep it, or be found out."),
                _ => (theme.iconEvidence, "Someone saw that… Witnesses remember a broken pact, and they talk."),
            };
            queue.Enqueue((id, icon, text));
        }
    }
}
