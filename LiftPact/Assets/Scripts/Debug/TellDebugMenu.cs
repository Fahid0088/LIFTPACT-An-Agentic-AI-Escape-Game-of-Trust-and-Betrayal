using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.Tasks;
using LiftPact.World;

namespace LiftPact.DebugTools
{
    /// <summary>
    /// F3 — temporary "Tell" menu (replaced by real dialogue in Phase 7): the player tells an NPC in the same room
    /// "[subject] [predicate] [object]", optionally SHOWING evidence the player witnessed. Goes through the
    /// engine's validated ShareInformation action exactly like NPC gossip.
    /// </summary>
    public class TellDebugMenu : MonoBehaviour
    {
        private bool visible;
        private int listenerIndex, subjectIndex, objectIndex;
        private ClaimPredicate predicate = ClaimPredicate.Stole;
        private string promiseId = "";
        private float confidence = 0.9f;
        private bool withProof;
        private string result;
        private Vector2 scroll;
        private GUIStyle label, small, header, box, button;

        private void Update()
        {
            if (!InputReader.TellMenuPressed) return;
            visible = !visible;
            FirstPersonController.InputBlocked = visible;
            FirstPersonController.SetCursorLocked(!visible);
            result = null;
        }

        private void BuildStyles()
        {
            if (label != null) return;
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.05f, 0.03f, 0.02f, 0.92f));
            bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
            label = new GUIStyle(GUI.skin.label) { fontSize = 17, richText = true, wordWrap = true, normal = { textColor = new Color(0.95f, 0.9f, 0.82f) } };
            small = new GUIStyle(label) { fontSize = 15, normal = { textColor = new Color(0.7f, 0.68f, 0.62f) } };
            header = new GUIStyle(label) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.75f, 0.4f) } };
            button = new GUIStyle(GUI.skin.button) { fontSize = 15 };
        }

        private void OnGUI()
        {
            if (!visible || RoundManager.Instance == null) return;
            BuildStyles();
            var round = RoundManager.Instance;
            var world = round.World;
            string me = CharacterIdentity.PlayerId;

            var rect = new Rect(12, 12, Mathf.Min(620f, Screen.width * 0.45f), Screen.height - 24);
            GUI.Box(rect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(rect.x + 12, rect.y + 8, rect.width - 24, rect.height - 16));
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("TELL SOMEONE (debug · F3 closes)", header);

            string room = world.GetCharacterRoom(me);
            var listeners = AgentController.All.Where(a => world.GetCharacterRoom(a.AgentId) == room)
                                               .OrderBy(a => a.AgentId, StringComparer.Ordinal).ToList();
            GUILayout.Label($"<b>Listener</b> (NPCs in the {RoomZone.DisplayNameOf(room)}):", label);
            if (listeners.Count == 0)
            {
                GUILayout.Label("<i>Nobody is here. Walk into a room with an NPC.</i>", small);
                GUILayout.EndScrollView();
                GUILayout.EndArea();
                return;
            }
            listenerIndex = Mathf.Clamp(listenerIndex, 0, listeners.Count - 1);
            listenerIndex = GUILayout.SelectionGrid(listenerIndex, listeners.Select(a => a.Profile.displayName).ToArray(), 3, button);

            var characters = new List<string> { me };
            characters.AddRange(AgentController.All.Select(a => a.AgentId).OrderBy(id => id, StringComparer.Ordinal));
            GUILayout.Label("<b>Subject</b>:", label);
            subjectIndex = Mathf.Clamp(subjectIndex, 0, characters.Count - 1);
            subjectIndex = GUILayout.SelectionGrid(subjectIndex, characters.Select(c => ClaimText.Name(c, world)).ToArray(), 3, button);

            GUILayout.Label("<b>Claim</b>:", label);
            var predicates = (ClaimPredicate[])Enum.GetValues(typeof(ClaimPredicate));
            predicate = predicates[GUILayout.SelectionGrid(Array.IndexOf(predicates, predicate), predicates.Select(p => p.ToString()).ToArray(), 4, button)];

            string objectId = DrawObjectPicker(world);

            GUILayout.Label($"<b>How sure do you sound?</b> {confidence:0.00}", label);
            confidence = GUILayout.HorizontalSlider(confidence, 0.5f, 1f);
            GUILayout.Space(10);

            var draft = new Claim { subjectId = characters[subjectIndex], predicate = predicate, objectId = objectId };
            var support = ClaimVerifier.WitnessedSupport(draft, me, round.Events.History).LastOrDefault();
            if (support != null)
                withProof = GUILayout.Toggle(withProof, $" Show evidence: <i>{support.description}</i>", label);
            else
            {
                withProof = false;
                GUILayout.Label("<i>No event you witnessed proves this. It will be your word against theirs.</i>", small);
            }

            string listenerId = listeners[listenerIndex].AgentId;
            GUILayout.Label($"→ Tell {ClaimText.Name(listenerId, world)}: \"{ClaimText.Describe(draft, world)}\"", label);
            if (GUILayout.Button("Tell", button, GUILayout.Height(34)))
            {
                float baseRate = listeners[listenerIndex].TrustConfig.claimBaseRate;
                draft.statedConfidence = confidence;
                draft.assertedOpinion = new Opinion(confidence, 0f, 1f - confidence, baseRate);
                if (withProof && support != null)
                {
                    draft.originEvidenceEventId = support.eventId;
                    draft.evidencePresented = true;
                }
                var claim = round.Exchange.TryShare(me, listenerId, draft, out var reason);
                result = claim != null
                    ? $"<color=#9CFF9C>Told ({claim.claimId}).</color> Open the Inspector (F2) → Beliefs to see how they took it."
                    : $"<color=#FF8A80>{reason}</color>";
            }
            if (result != null) GUILayout.Label(result, label);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private string DrawObjectPicker(WorldState world)
        {
            string[] ids;
            string[] names;
            switch (predicate)
            {
                case ClaimPredicate.Stole:
                case ClaimPredicate.Holds:
                    var items = world.AllItems.OrderBy(i => i.itemId).ToList();
                    ids = items.Select(i => i.itemId).ToArray();
                    names = items.Select(i => i.displayName).ToArray();
                    break;
                case ClaimPredicate.WasIn:
                    var rooms = RoomZone.All.OrderBy(z => z.RoomId).ToList();
                    ids = rooms.Select(z => z.RoomId).ToArray();
                    names = rooms.Select(z => z.DisplayName).ToArray();
                    break;
                case ClaimPredicate.Did:
                    var tasks = FindObjectsByType<RepairStation>(FindObjectsSortMode.None).OrderBy(t => t.Order).ToList();
                    ids = tasks.Select(t => t.TaskId).ToArray();
                    names = tasks.Select(t => t.DisplayName).ToArray();
                    break;
                case ClaimPredicate.Broke:
                case ClaimPredicate.Promised:
                    GUILayout.Label("<b>Promise id</b>:", label);
                    promiseId = GUILayout.TextField(promiseId);
                    return promiseId;
                default:
                    return "";
            }
            if (ids.Length == 0) return "";
            GUILayout.Label("<b>Object</b>:", label);
            objectIndex = Mathf.Clamp(objectIndex, 0, ids.Length - 1);
            objectIndex = GUILayout.SelectionGrid(objectIndex, names, 2, button);
            return ids[objectIndex];
        }
    }
}
