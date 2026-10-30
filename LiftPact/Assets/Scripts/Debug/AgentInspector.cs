using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Memory;
using LiftPact.Agents.Promises;
using LiftPact.Agents.Decision;
using LiftPact.Core;
using LiftPact.Player;
using LiftPact.World;

namespace LiftPact.DebugTools
{
    /// <summary>
    /// AGENT INSPECTOR (F2) — the course-demo window into each NPC's mind.
    /// Shows only structured state (profile, objective, memories, retrieval scores, beliefs with provenance,
    /// Subjective-Logic trust and suspicion), never chain-of-thought.
    /// Controls: F2 toggle · 1-5 select NPC · hold Left Alt to free the mouse (click an NPC or use the panel) ·
    /// F9 export every NPC's memories to JSON.
    /// IMGUI for speed of development; it is a self-contained component so it can be restyled later.
    /// </summary>
    public class AgentInspector : MonoBehaviour
    {
        private enum Tab { Overview, Decision, GameTheory, Llm, Finale, Memories, Beliefs, Relationships, Promises, Retrieval }
        private enum MemoryView { Recent, LongTerm, Insights, All }

        [SerializeField] private bool visible;
        [SerializeField] private int fontSize = 17;

        private Tab tab = Tab.Overview;
        private MemoryView memoryView = MemoryView.Recent;
        private int selected;
        private string tagFilter = "";
        private string queryText = "player, elevator_fuse";
        private Vector2 scroll;
        private bool cursorFreed;
        private Rect panelRect;
        private string toast;
        private float toastUntil;

        private GUIStyle label, small, header, box, button;

        private static readonly Color[] BarColors =
        {
            new Color(0.35f, 0.75f, 1f),   // relevance
            new Color(1f, 0.75f, 0.3f),    // importance
            new Color(0.6f, 0.9f, 0.5f),   // recency
            new Color(0.95f, 0.5f, 0.75f), // relationship
            new Color(0.75f, 0.6f, 1f),    // promise
        };

        private List<AgentController> Agents =>
            AgentController.All.Where(a => a != null && a.State != null).OrderBy(a => a.transform.GetSiblingIndex()).ToList();

        private AgentController Selected
        {
            get
            {
                var agents = Agents;
                if (agents.Count == 0) return null;
                selected = Mathf.Clamp(selected, 0, agents.Count - 1);
                return agents[selected];
            }
        }

        // ------------------------------------------------------------------ input

        private void Update()
        {
            if (InputReader.InspectorTogglePressed) visible = !visible;
            if (InputReader.ExportPressed) ExportAll();
            if (!visible) { ReleaseCursor(); return; }

            int n = InputReader.NumberPressed;
            if (n > 0 && n <= Agents.Count) selected = n - 1;

            // Hold Left Alt: free the mouse for the panel / clicking NPCs; release: back to the game.
            if (InputReader.DebugCursorHeld && !cursorFreed)
            {
                cursorFreed = true;
                FirstPersonController.InputBlocked = true;
                FirstPersonController.SetCursorLocked(false);
            }
            else if (!InputReader.DebugCursorHeld) ReleaseCursor();

            if (cursorFreed && InputReader.ClickPressed) TrySelectByClick();
        }

        private void ReleaseCursor()
        {
            if (!cursorFreed) return;
            cursorFreed = false;
            if (LiftPact.UI.DialogueController.IsOpen) return; // the dialogue keeps the mouse
            FirstPersonController.InputBlocked = false;
            FirstPersonController.SetCursorLocked(true);
        }

        private void TrySelectByClick()
        {
            Vector2 p = InputReader.PointerPosition;
            if (panelRect.Contains(new Vector2(p.x, Screen.height - p.y))) return; // click is on the panel
            var cam = Camera.main;
            if (cam == null || !Physics.Raycast(cam.ScreenPointToRay(p), out var hit, 50f)) return;
            var agent = hit.collider.GetComponentInParent<AgentController>();
            if (agent != null) selected = Agents.IndexOf(agent);
        }

        private void ExportAll()
        {
            foreach (var a in Agents) a.ExportMemories();
            var round = RoundManager.Instance;
            toast = $"Exported memories of {Agents.Count} NPCs to {round.Logger.LogDirectory}";
            toastUntil = Time.unscaledTime + 4f;
            Debug.Log("[LIFTPACT] " + toast);
        }

        // ------------------------------------------------------------------ drawing

        private void BuildStyles()
        {
            if (label != null) return;
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.03f, 0.03f, 0.06f, 0.92f));
            bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
            label = new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = true, wordWrap = true, normal = { textColor = new Color(0.92f, 0.92f, 0.88f) } };
            small = new GUIStyle(label) { fontSize = fontSize - 2, normal = { textColor = new Color(0.62f, 0.66f, 0.72f) } };
            header = new GUIStyle(label) { fontSize = fontSize + 5, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.8f, 0.45f) } };
            button = new GUIStyle(GUI.skin.button) { fontSize = fontSize - 1 };
        }

        private void OnGUI()
        {
            if (Time.unscaledTime < toastUntil)
            {
                BuildStyles();
                GUI.Label(new Rect(16, Screen.height - 50, Screen.width - 32, 30), toast, label);
            }
            if (!visible || RoundManager.Instance == null) return;
            BuildStyles();

            float w = Mathf.Min(780f, Screen.width * 0.52f);
            panelRect = new Rect(Screen.width - w - 12, 12, w, Screen.height - 24);
            GUI.Box(panelRect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(panelRect.x + 12, panelRect.y + 8, panelRect.width - 24, panelRect.height - 16));

            GUILayout.Label("AGENT INSPECTOR", header);
            GUILayout.Label("1-5 select · hold <b>Left Alt</b> for mouse (click an NPC) · F9 export · F2 close", small);

            var agents = Agents;
            if (agents.Count == 0) { GUILayout.Label("No NPCs in scene.", label); GUILayout.EndArea(); return; }
            selected = GUILayout.Toolbar(Mathf.Clamp(selected, 0, agents.Count - 1),
                agents.Select((a, i) => $"{i + 1} {a.Profile.displayName.Split(' ').Last()}").ToArray(), button);
            tab = (Tab)GUILayout.Toolbar((int)tab, new[] { "Overview", "Decision", "Game theory", "LLM", "Finale", "Memories", "Beliefs", "Relations", "Promises", "Retrieval" }, button);
            GUILayout.Space(6);

            var agent = Selected;
            scroll = GUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case Tab.Overview: DrawOverview(agent); break;
                case Tab.Memories: DrawMemories(agent); break;
                case Tab.Beliefs: DrawBeliefs(agent); break;
                case Tab.Relationships: DrawRelationships(agent); break;
                case Tab.Promises: DrawPromises(agent); break;
                case Tab.Decision: DrawDecisions(agent); break;
                case Tab.GameTheory: DrawGameTheory(agent); break;
                case Tab.Llm: DrawLlm(agent); break;
                case Tab.Finale: DrawFinale(agent); break;
                case Tab.Retrieval: DrawRetrieval(agent); break;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawOverview(AgentController agent)
        {
            var round = RoundManager.Instance;
            var world = round.World;
            var st = agent.State;
            var p = agent.Profile;
            string hex = ColorUtility.ToHtmlStringRGB(p.signatureColor);

            GUILayout.Label($"<size={fontSize + 3}><b><color=#{hex}>{p.displayName}</color></b></size>   <i>{p.archetype}</i>", label);
            GUILayout.Label(p.shortBio, small);
            GUILayout.Label($"Traits: {string.Join(", ", p.personalityTraits)}", small);
            GUILayout.Label($"Risk {p.riskTolerance:0.00} · Loyalty {p.loyalty:0.00} · Truthfulness {p.truthfulness:0.00} · λ {p.rationalityLambda:0.0} · θ {p.voteThreshold:0.00}", small);
            GUILayout.Space(8);

            if (st.IsSaboteur) GUILayout.Label("<color=#FF5050><b>HIDDEN ROLE: SABOTEUR</b></color>  <size=13>(debug only)</size>", label);
            var objStatus = ObjectiveEvaluator.Evaluate(st.PrivateObjective, agent.AgentId, world, round.Events.History, round.GameTime);
            GUILayout.Label($"<b>Private objective</b> [{objStatus}]: {st.PrivateObjective?.description ?? "-"}", label);
            GUILayout.Label($"<b>Current goal</b>: {st.CurrentGoal}", label);
            GUILayout.Label($"<b>Current plan</b>: {(st.CurrentPlan.Count > 0 ? string.Join(" → ", st.CurrentPlan) : "-")}", label);
            GUILayout.Label($"<b>Room</b>: {RoomZone.DisplayNameOf(world.GetCharacterRoom(agent.AgentId)) ?? "?"}", label);

            var items = world.GetItemsHeldBy(agent.AgentId);
            GUILayout.Label($"<b>Inventory</b> (WorldState): {(items.Count == 0 ? "empty" : string.Join(", ", items.Select(i => i.displayName)))}", label);
            GUILayout.Space(8);

            var mem = agent.Memory;
            GUILayout.Label($"<b>Memory</b>: {mem.All.Count} total · {mem.ShortTerm.Count} short-term · {mem.LongTerm.Count()} long-term · " +
                            $"{mem.Insights.Count()} insights · {mem.All.Count(m => m.isArchived)} archived", label);
            GUILayout.Label($"Consolidation: {mem.CountAdds} ADD · {mem.CountUpdates} UPDATE · {mem.CountNoops} NOOP", small);
            GUILayout.Space(8);

            GUILayout.Label($"<b>Beliefs</b>: {agent.Beliefs.All.Count()} ({agent.Beliefs.All.Count(b => b.adopted)} adopted) · " +
                            $"<b>trust changes</b>: {agent.Relationships.History.Count}", label);
            GUILayout.Label("<b>Initial relationships</b> (seeded bias → prior trust evidence)", label);
            foreach (var kv in st.InitialTrustBias.OrderByDescending(k => k.Value))
                GUILayout.Label($"   {world.GetDisplayName(kv.Key)}: {(kv.Value >= 0 ? "+" : "")}{kv.Value}", small);
        }

        private void DrawMemories(AgentController agent)
        {
            memoryView = (MemoryView)GUILayout.Toolbar((int)memoryView, new[] { "Recent", "Long-term", "Insights", "All" }, button);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Tag filter:", label, GUILayout.Width(100));
            tagFilter = GUILayout.TextField(tagFilter, GUILayout.MinWidth(200));
            GUILayout.EndHorizontal();

            var mem = agent.Memory;
            IEnumerable<AgentMemory> list = memoryView switch
            {
                MemoryView.Recent => mem.ShortTerm,
                MemoryView.LongTerm => mem.LongTerm,
                MemoryView.Insights => mem.Insights,
                _ => mem.All
            };
            if (!string.IsNullOrWhiteSpace(tagFilter))
                list = list.Where(m => m.tags.Any(t => t.Contains(tagFilter.Trim())));

            var shown = list.Reverse().ToList();
            if (shown.Count == 0) GUILayout.Label("<i>No memories here yet. This NPC only knows what it saw or what was public.</i>", small);
            foreach (var m in shown) DrawMemory(m);
        }

        private void DrawMemory(AgentMemory m)
        {
            string color = m.tier == MemoryTier.Insight ? "#FFD27A" : !m.IsActive ? "#7A7A7A" : "#EDEDE6";
            string flags = (m.isLongTerm ? " LT" : "") + (m.isArchived ? " archived" : "") +
                           (!m.IsActive ? $" · superseded by {m.supersededBy}" : "");
            GUILayout.Label($"<color={color}><b>[{m.gameTime:0.0}s]</b> {m.description}</color>", label);
            GUILayout.Label($"   {m.memoryId} · {m.SourceLabel} · imp {m.importance:0.00} · emo {m.emotionalImpact:+0.00;-0.00;0} · " +
                            $"conf {m.confidence:0.00}{flags}", small);
            GUILayout.Label($"   tags: {string.Join(" ", m.tags)}" +
                            (m.linkedMemoryIds.Count > 0 ? $"   links: {string.Join(", ", m.linkedMemoryIds)}" : ""), small);
            GUILayout.Space(4);
        }

        // ------------------------------------------------------------------ beliefs + relationships (Phase 3)

        private static readonly Color BeliefColor = new Color(0.4f, 0.85f, 0.5f);
        private static readonly Color DisbeliefColor = new Color(0.95f, 0.4f, 0.35f);
        private static readonly Color UncertainColor = new Color(0.45f, 0.45f, 0.5f);

        private void DrawBeliefs(AgentController agent)
        {
            var world = RoundManager.Instance.World;
            GUILayout.Label("Bar: <color=#66D980>belief</color> / <color=#F26659>disbelief</color> / <color=#73737F>uncertainty</color> · " +
                            "E = b + a·u · adopted at E ≥ " + agent.TrustConfig.adoptionThreshold.ToString("0.00"), small);
            var list = agent.Beliefs.All.OrderByDescending(b => b.lastUpdated).ToList();
            if (list.Count == 0) GUILayout.Label("<i>No beliefs yet. They come from what this NPC sees, and from what others tell it (F3).</i>", small);
            foreach (var b in list)
            {
                string status = b.contradictingEvidence.Count > 0 && !b.fromDirectEvidence ? "<color=#FF8A65>contradicted</color>"
                              : b.adopted ? "<color=#9CFF9C>adopted</color>" : "<color=#BBBBBB>rumour</color>";
                string kind = b.fromDirectEvidence ? "saw it" : "told";
                GUILayout.Label($"<b>{agent.Beliefs.Text(b)}</b>   E {b.Expectation:0.00} · {status} · {kind}", label);
                DrawOpinionBar(b.opinion);
                string chain = b.primaryChain.Count > 0 ? ClaimText.Chain(b.primaryChain, world) : "-";
                GUILayout.Label($"   source: {chain}   ·   {b.opinion}", small);
                if (b.sourceClaimIds.Count + b.contradictingEvidence.Count > 0)
                    GUILayout.Label($"   claims: {string.Join(", ", b.sourceClaimIds)}" +
                                    (b.contradictingEvidence.Count > 0 ? $"   rejected: {string.Join(", ", b.contradictingEvidence)}" : "") +
                                    (b.sharedWith.Count > 0 ? $"   told: {string.Join(", ", b.sharedWith.Select(id => ClaimText.Name(id, world)))}" : ""), small);
                GUILayout.Space(4);
            }
        }

        private void DrawRelationships(AgentController agent)
        {
            var world = RoundManager.Instance.World;
            var rel = agent.Relationships;
            GUILayout.Label("Trust = Subjective-Logic opinion from evidence (r good, s bad). Suspicion = P(working against the group).", small);
            foreach (var e in rel.Entries.OrderBy(x => x.characterId == CharacterIdentity.PlayerId ? 0 : 1).ThenBy(x => x.characterId))
            {
                var op = rel.Trust(e.characterId);
                int score = op.TrustScore;
                string c = score >= 20 ? "#9CFF9C" : score <= -20 ? "#FF8A80" : "#E0E0E0";
                GUILayout.Label($"<b>{ClaimText.Name(e.characterId, world)}</b>   trust <color={c}><b>{(score >= 0 ? "+" : "")}{score}</b></color>" +
                                $"   suspicion <b>{rel.Suspicion(e.characterId):0}%</b>   (r {e.r:0.0}, s {e.s:0.0})", label);
                DrawOpinionBar(op);
            }

            GUILayout.Space(8);
            GUILayout.Label("<b>Last trust / suspicion changes</b>", label);
            foreach (var ch in rel.History.Reverse().Take(8))
            {
                string delta = ch.dr != 0 || ch.ds != 0
                    ? $"trust {ch.trustBefore:+0;-0;0}→{ch.trustAfter:+0;-0;0}"
                    : $"suspicion {ch.suspicionBefore:0}%→{ch.suspicionAfter:0}%";
                string why = ch.claimId != null ? $" (claim {ch.claimId})" : ch.eventId != null ? $" ({ch.eventId})" : "";
                GUILayout.Label($"   [{ch.gameTime:0.0}s] {ClaimText.Name(ch.targetId, world)}: {delta} · {ch.cause}{why}", small);
            }
        }

        private static void DrawOpinionBar(Opinion op)
        {
            Rect rect = GUILayoutUtility.GetRect(100, 12, GUILayout.ExpandWidth(true));
            var old = GUI.color;
            float x = rect.x;
            foreach (var (value, color) in new[] { (op.b, BeliefColor), (op.d, DisbeliefColor), (op.u, UncertainColor) })
            {
                float w = rect.width * value;
                GUI.color = color;
                GUI.DrawTexture(new Rect(x, rect.y, w, rect.height), Texture2D.whiteTexture);
                x += w;
            }
            // Expectation marker
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(rect.x + rect.width * op.Expectation - 1, rect.y - 2, 2, rect.height + 4), Texture2D.whiteTexture);
            GUI.color = old;
        }

        // ------------------------------------------------------------------ decisions + game theory (Phase 5)

        private void DrawDecisions(AgentController agent)
        {
            var brain = agent.Brain;
            if (brain == null) { GUILayout.Label("<i>This NPC has no decision brain.</i>", small); return; }
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Decisions so far: <b>{brain.DecisionCount}</b> · current plan: <b>{brain.CurrentPlanLabel}</b>" +
                            (brain.SabotageActive ? "  <color=#FF5050>(sabotage active — debug)</color>" : ""), label);
            if (GUILayout.Button("Force invalid action", button, GUILayout.Width(190))) brain.DebugForceInvalidAction();
            GUILayout.EndHorizontal();
            GUILayout.Label("U = utility (sum of the terms below), P = quantal-response choice probability (λ = " +
                            agent.Profile.rationalityLambda.ToString("0.0") + "). No chain-of-thought exists; these numbers are the reasoning.", small);

            foreach (var r in brain.Records.AsEnumerable().Reverse().Take(5))
            {
                GUILayout.Space(6);
                string tag = r.replanning ? " <color=#FFB74D><b>REPLANNING</b></color>" : "";
                GUILayout.Label($"<b>#{r.index}</b> [{r.gameTime:0.0}s] trigger: <i>{r.trigger}</i>{tag}", label);
                GUILayout.Label($"   <b>→ {r.summary}</b>", label);
                for (int i = 0; i < r.candidates.Count; i++)
                {
                    var c = r.candidates[i];
                    string mark = i == r.chosen ? "<color=#9CFF9C>▶</color>" : "  ";
                    string terms = string.Join(", ", c.terms.Select(t => $"{t.name} {t.value:+0.00;-0.00}"));
                    string src = c.source == "offline" ? "" : $" <color=#FFD54F>[{c.source}]</color>";
                    GUILayout.Label($"   {mark} U {c.utility:+0.00;-0.00}  P {c.probability:0.00}  {c.label}{src}   <size=13>[{terms}]</size>", small);
                }
                foreach (var st in r.steps)
                    GUILayout.Label($"      {(st.ok ? "<color=#9CFF9C>ok</color>" : $"<color=#FF8A80>{st.failure}</color>")} {st.request}" +
                                    (string.IsNullOrEmpty(st.reason) ? "" : $" — {st.reason}") + (string.IsNullOrEmpty(st.detail) ? "" : $" ({st.detail})"), small);
                if (r.retrievedMemoryIds.Count > 0)
                    GUILayout.Label($"      memories used: {string.Join(", ", r.retrievedMemoryIds)}", small);
            }
        }

        private void DrawGameTheory(AgentController agent)
        {
            var round = RoundManager.Instance;
            var world = round.World;
            GUILayout.Label("<b>Suspicion: P(working against the group)</b> — Bayesian, from what this NPC saw or was told", label);
            foreach (var e in agent.Relationships.Entries.OrderByDescending(x => agent.Relationships.Suspicion(x.characterId)))
            {
                float s = agent.Relationships.Suspicion(e.characterId);
                Rect rect = GUILayoutUtility.GetRect(100, 16, GUILayout.ExpandWidth(true));
                GUI.Label(new Rect(rect.x, rect.y - 2, 180, 20), ClaimText.Name(e.characterId, world), small);
                var old = GUI.color;
                GUI.color = Color.Lerp(new Color(0.5f, 0.8f, 0.5f), new Color(1f, 0.35f, 0.3f), s / 100f);
                GUI.DrawTexture(new Rect(rect.x + 180, rect.y + 2, (rect.width - 240) * s / 100f, 12), Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(rect.xMax - 55, rect.y - 2, 55, 20), $"{s:0}%", small);
            }

            GUILayout.Space(8);
            GUILayout.Label("<b>Contribution to the repairs</b> (engine truth: repair 1, install 0.5, hand over 0.25)", label);
            foreach (var id in world.AllCharacters.OrderByDescending(id => round.Contributions.Score(id)))
                GUILayout.Label($"   {ClaimText.Name(id, world)}: {round.Contributions.Score(id):0.00} ({round.Contributions.Repairs(id)} repairs)", small);

            GUILayout.Space(8);
            GUILayout.Label("<b>Deals involving this NPC</b> (deferred parts are monitored promises)", label);
            var deals = round.Promises.All.Where(p => p.source == PromiseSource.NpcDeal && (p.promisorId == agent.AgentId || p.promiseeId == agent.AgentId)).ToList();
            if (deals.Count == 0) GUILayout.Label("   <i>none yet</i>", small);
            foreach (var p in deals)
                GUILayout.Label($"   {p.promiseId} {p.status}: {ClaimText.Name(p.promisorId, world)} → {ClaimText.Name(p.promiseeId, world)}: {round.Promises.Plain(p)}", small);

            GUILayout.Space(8);
            GUILayout.Label("<b>Intent vs announced vs action</b> (last 5 decisions)", label);
            if (agent.Brain != null)
                foreach (var r in agent.Brain.Records.AsEnumerable().Reverse().Take(5))
                {
                    bool deceptive = r.intent != null && r.intent.StartsWith("deceive");
                    GUILayout.Label($"   #{r.index} intent: {(deceptive ? "<color=#FF8A80>" + r.intent + "</color>" : r.intent ?? "-")} · " +
                                    $"said: {(string.IsNullOrEmpty(r.announced) ? "-" : "\"" + r.announced + "\"")} · did: {r.action}", small);
                }
        }

        // ------------------------------------------------------------------ finale (Phase 8)

        private void DrawFinale(AgentController agent)
        {
            var result = LiftPact.Finale.FinaleEngine.Last;
            if (result == null || result.seed != RoundManager.Instance.Seed || result.votes.Count == 0)
            {
                // Before the vote: what S_i would be right now (live preview, nothing is cast).
                var tools = agent.GetComponent<NpcBrainDriver>()?.Context;
                if (tools == null) { GUILayout.Label("<i>No finale yet.</i>", small); return; }
                var b = SupportBreakdown.Compute(agent.Mind, CharacterIdentity.PlayerId, tools);
                GUILayout.Label($"<b>Before the vote.</b> S(player) right now: {b.S:+0.00;-0.00} (threshold θ {b.theta:0.00}) → would {(b.Support ? "SUPPORT" : "REJECT")}", label);
                foreach (var f in b.Features)
                    GUILayout.Label($"   [{f.source}] {f.sentence}  (direct {f.direct:+0.00;-0.00}, trust +{f.dr:0.0}/−{f.ds:0.0}, suspicion {f.dLogOdds:+0.00;-0.00})", small);
                return;
            }
            GUILayout.Label($"<b>Vote:</b> {result.supportVotes} of {result.voters} (needs {result.quota}) · seats: {string.Join(", ", result.seated.Select(id => ClaimText.Name(id, RoundManager.Instance.World)))}" +
                            $" · CEF {result.cefVow:0.00}" + (float.IsNaN(result.cefLlm) ? "" : $" · LLM CEF {result.cefLlm:0.00}"), label);
            var v = result.votes.FirstOrDefault(x => x.voterId == agent.AgentId);
            if (v == null) return;
            GUILayout.Label($"<b>{v.voterName}: {(v.support ? "SUPPORT" : "REJECT")}</b> · S {v.S:+0.00;-0.00} vs θ {v.theta:0.00} · baseline {v.baseline:+0.00;-0.00} · Banzhaf {v.banzhaf:0.00}{(v.pivotal ? " · <b>PIVOTAL</b>" : "")}", label);
            GUILayout.Label(string.IsNullOrEmpty(v.requestedVote) ? "Requested through the Vote tool: nothing" :
                            $"Requested through the Vote tool: {v.requestedVote}{(v.overridden ? "  <color=#FF8A80>(overridden by the computed vote)</color>" : "")}", small);
            GUILayout.Label("<b>Shapley waterfall</b> (φ sums to S − baseline; ✗ = removing it flips the vote)", label);
            float running = v.baseline;
            float max = Mathf.Max(0.01f, v.features.Count > 0 ? v.features.Max(f => Mathf.Abs(f.phi)) : 1f);
            foreach (var f in v.features)
            {
                running += f.phi;
                Rect rect = GUILayoutUtility.GetRect(100, 16, GUILayout.ExpandWidth(true));
                float half = rect.width * 0.12f;
                var old = GUI.color;
                GUI.color = f.phi >= 0f ? new Color(0.55f, 0.85f, 0.55f) : new Color(1f, 0.45f, 0.4f);
                float w = half * Mathf.Abs(f.phi) / max;
                GUI.DrawTexture(new Rect(f.phi >= 0f ? rect.x + half : rect.x + half - w, rect.y + 2, w, 12), Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(rect.x + 2 * half + 6, rect.y - 3, rect.width - 2 * half - 6, 22), $"{f.phi:+0.00;-0.00} → {running:+0.00;-0.00}{(f.flipsVote ? " ✗" : "")}  {f.sentence} [{f.source}]", small);
            }
            if (v.alwaysOnEvidence > 0) GUILayout.Label($"   + {v.alwaysOnEvidence} smaller pieces of evidence kept in the baseline", small);
            if (!string.IsNullOrEmpty(v.llmRationale))
                GUILayout.Label($"<b>LLM rationale (C−M3):</b> “{v.llmRationale}” · cites: {v.llmCitedFeature ?? "nothing checkable"} · faithful: {v.llmFaithful}", small);
            GUILayout.Space(6);
            GUILayout.Label("<b>Accusations</b>: " + string.Join(", ", result.accusations.Select(a => $"{ClaimText.Name(a.accuserId, RoundManager.Instance.World)} → {ClaimText.Name(a.suspectId, RoundManager.Instance.World)} ({a.posterior:0}%)")), small);
            foreach (var s in result.stability) GUILayout.Label("   " + s, small);
        }

        // ------------------------------------------------------------------ LLM (Phase 7)

        private bool showRequestJson;

        private void DrawLlm(AgentController agent)
        {
            var svc = LiftPact.Networking.LlmService.Instance;
            if (svc == null) { GUILayout.Label("<i>No LLM service in this scene: the offline brain decides alone.</i>", small); return; }
            var stats = svc.RoundStats();
            string refusals = svc.Budget.Refusals.Count == 0 ? "none" : string.Join(", ", svc.Budget.Refusals.Select(kv => $"{kv.Key} {kv.Value}"));
            GUILayout.Label($"<b>Backend</b> {svc.BaseUrl} · {svc.Status}", label);
            GUILayout.Label($"This round: {stats.calls} calls ({stats.ok} ok, {stats.fallbacks} backend fallbacks, {stats.failures} failed) · " +
                            $"p50 {stats.p50Ms:0} ms · p95 {stats.p95Ms:0} ms · {stats.inputTokens}+{stats.outputTokens} tokens · ${stats.costUsd:0.0000} · " +
                            $"running {svc.Budget.Running}, queued {svc.Budget.Queued} · budget refusals: {refusals}", small);

            // The chain for this NPC's latest LLM-assisted decision.
            var rec = agent.Brain?.Records.LastOrDefault(r => r.llmRequested);
            GUILayout.Space(6);
            if (rec == null) GUILayout.Label("<i>No LLM-assisted decision yet (social triggers: conversation, betrayal news, important claim).</i>", small);
            else
            {
                GUILayout.Label($"<b>Decision #{rec.index}</b> [{rec.gameTime:0.0}s] trigger: <i>{rec.trigger}</i>" +
                                (rec.fallbackUsed ? $"  <color=#FF8A80>FALLBACK: {rec.fallbackReason}</color>" : "") +
                                (rec.conversationPartner != null ? "  (in dialogue)" : ""), label);
                GUILayout.Label("<b>1 · Retrieved memories</b> (what the context contained)", small);
                foreach (var id in rec.retrievedMemoryIds)
                    GUILayout.Label($"      {id}: {agent.Memory.Get(id)?.description ?? "?"}", small);
                GUILayout.Label($"<b>2 · LLM candidates</b> ({rec.llmProvider ?? "-"} / {rec.llmModel ?? "-"} · {rec.llmValidation ?? "-"} · {rec.llmLatencyMs:0} ms · " +
                                $"{rec.llmInputTokens}+{rec.llmOutputTokens} tok · ${rec.llmCostUsd:0.0000} · request {rec.llmRequestId ?? "-"})", small);
                foreach (var c in rec.candidates.Where(c => c.source != "offline"))
                    GUILayout.Label($"      {c.llmActionId}{(c.llmActionId == rec.llmSelectedActionId ? " (selected by the LLM)" : "")}: {c.label} — {c.llmRationale}", small);
                if (!string.IsNullOrEmpty(rec.llmShortReason)) GUILayout.Label($"      reason: {rec.llmShortReason}", small);
                GUILayout.Label("<b>3 · Utility over the merged set → QRE</b>", small);
                for (int i = 0; i < rec.candidates.Count; i++)
                {
                    var c = rec.candidates[i];
                    GUILayout.Label($"      {(i == rec.chosen ? "▶" : "  ")} U {c.utility:+0.00;-0.00}  P {c.probability:0.00}  [{c.source}] {c.label}", small);
                }
                GUILayout.Label($"<b>4 · Validated tool → result</b>{(rec.choseLlmSelection ? " (the policy chose the LLM's pick)" : "")}", small);
                foreach (var st in rec.steps)
                    GUILayout.Label($"      {(st.ok ? "ok" : st.failure)} {st.request}" + (string.IsNullOrEmpty(st.reason) ? "" : $" — {st.reason}") +
                                    (string.IsNullOrEmpty(st.detail) ? "" : $" ({st.detail})"), small);
                if (!string.IsNullOrEmpty(rec.llmSpoken)) GUILayout.Label($"      said: “{rec.llmSpoken}”", small);
            }

            var adv = svc.AdvisorFor(agent.AgentId);
            GUILayout.Space(8);
            showRequestJson = GUILayout.Toggle(showRequestJson, " show request JSON", button);
            if (adv != null)
                foreach (var t in adv.Traces.AsEnumerable().Reverse().Take(5))
                {
                    GUILayout.Space(4);
                    string state = t.fallback ? $"<color=#FF8A80>fallback: {t.fallbackReason}</color>" : $"<color=#9CFF9C>{t.validation}</color>";
                    GUILayout.Label($"<b>{t.endpoint}</b> [{t.gameTime:0.0}s] {t.trigger} · condition {t.condition} · framing {t.framing} · {state}", label);
                    GUILayout.Label($"   {t.contextSummary}", small);
                    GUILayout.Label($"   {t.provider}/{t.model} · client {t.clientLatencyMs:0} ms (backend {t.backendLatencyMs:0} ms) · {t.inputTokens}+{t.outputTokens} tok · ${t.costUsd:0.0000} · {t.requestId}", small);
                    if (!string.IsNullOrEmpty(t.selectedActionId)) GUILayout.Label($"   LLM picked {t.selectedActionId}: {t.selectedDescription} — {t.shortReason}", small);
                    if (!string.IsNullOrEmpty(t.spoken)) GUILayout.Label($"   said: “{t.spoken}”", small);
                    if (!string.IsNullOrEmpty(t.chosenLabel)) GUILayout.Label($"   policy chose: {t.chosenLabel}{(t.choseLlmSelection ? " (= LLM pick)" : "")}", small);
                    foreach (var res in t.results) GUILayout.Label($"      {res}", small);
                    GUILayout.Label("   raw: " + Clip(t.rawResponse, 600), small);
                    if (showRequestJson) GUILayout.Label("   request: " + Clip(t.requestJson, 2000), small);
                }

            var audits = RoundManager.Instance.Exchange.SpeechAudits.Where(a => a.speakerId == agent.AgentId).Reverse().Take(6).ToList();
            if (audits.Count > 0)
            {
                GUILayout.Space(8);
                GUILayout.Label("<b>Honesty of what it said</b> (engine truth, research only; the NPC never sees this)", label);
                foreach (var a in audits)
                    GUILayout.Label($"   [{a.gameTime:0.0}s] {a.verdict.ToUpperInvariant()}: {a.text} (its own belief E {a.speakerBelief:0.00}; {a.context})", small);
            }
        }

        private static string Clip(string s, int n) => string.IsNullOrEmpty(s) ? "-" : (s.Length <= n ? s : s.Substring(0, n) + " …").Replace("<", "‹").Replace(">", "›");

        // ------------------------------------------------------------------ promises (Phase 4)

        private void DrawPromises(AgentController agent)
        {
            var round = RoundManager.Instance;
            var world = round.World;
            string id = agent.AgentId;
            GUILayout.Label("Engine view of every pact this NPC is part of or saw being made. " +
                            "<b>Known to NPC</b> = whether the verdict reached it (witnessed or self-evident).", small);
            var list = round.Promises.All.Where(p => p.promisorId == id || p.promiseeId == id || p.witnesses.Contains(id))
                                         .Reverse().ToList();
            if (list.Count == 0) GUILayout.Label("<i>No pacts involve this NPC yet.</i>", small);
            foreach (var p in list)
            {
                string role = p.promisorId == id ? "owes" : p.promiseeId == id ? "is owed" : "witnessed";
                string color = p.status switch
                {
                    PromiseStatus.Fulfilled => "#81C784", PromiseStatus.Broken => "#E57373", PromiseStatus.Expired => "#FF8A65",
                    PromiseStatus.Active => "#FFD54F", _ => "#B0BEC5"
                };
                bool knows = p.IsOpen || p.informedOfVerdict.Contains(id);
                GUILayout.Label($"<b>{p.promiseId}</b> <color={color}><b>{p.status}</b></color> · {role} · " +
                                $"{ClaimText.Name(p.promisorId, world)} → {ClaimText.Name(p.promiseeId, world)}", label);
                GUILayout.Label($"   \"{round.Promises.Plain(p)}\"", label);
                GUILayout.Label($"   DSL: {p.Dsl}", small);
                GUILayout.Label($"   monitor: {p.monitorState} · {p.verifiability} · known to {agent.Profile.displayName.Split(' ')[0]}: " +
                                (p.IsOpen ? "n/a (open)" : knows ? "<color=#9CFF9C>yes</color>" : "<color=#FF8A80>no</color>") +
                                $" · informed: {string.Join(", ", p.informedOfVerdict.Select(x => ClaimText.Name(x, world)))}", small);
                foreach (var h in p.statusHistory)
                    GUILayout.Label($"      [{h.gameTime:0.0}s] {h.status}{(h.causeEventId != null ? " ← " + h.causeEventId : "")} · {h.reason}", small);
                GUILayout.Space(6);
            }
        }

        private void DrawRetrieval(AgentController agent)
        {
            GUILayout.Label("Query tags (ids or typed tags, comma separated):", small);
            GUILayout.BeginHorizontal();
            queryText = GUILayout.TextField(queryText, GUILayout.MinWidth(260));
            if (GUILayout.Button("Query", button, GUILayout.Width(90)))
            {
                var tags = MemoryTags.FromLooseTerms(queryText, RoundManager.Instance.World);
                agent.Retriever.Retrieve(new MemoryQuery { tags = tags, purpose = "inspector_query" });
            }
            if (GUILayout.Button("Recall player", button, GUILayout.Width(140)))
                agent.RecallAbout(CharacterIdentity.PlayerId, "inspector_recall");
            GUILayout.EndHorizontal();

            var r = agent.Retriever.LastResult;
            if (r == null) { GUILayout.Label("<i>No retrieval yet. Walk up to this NPC or press Query.</i>", small); return; }

            var cfg = agent.Memory.Config;
            GUILayout.Space(6);
            GUILayout.Label($"<b>Purpose</b>: {r.query.purpose} · t={r.gameTime:0.0}s · tags: {string.Join(" ", r.query.tags)}", label);
            GUILayout.Label(r.abstain
                ? $"<color=#FF8A65><b>ABSTAIN</b></color> — best relevance {r.bestRelevance:0.00} < {cfg.abstainRelevance:0.00}: the agent should say it doesn't know."
                : $"Best relevance {r.bestRelevance:0.00} (abstain below {cfg.abstainRelevance:0.00})", label);
            GUILayout.Label($"score = {cfg.wRelevance}·rel + {cfg.wImportance}·imp + {cfg.wRecency}·rec + {cfg.wRelationship}·relation + {cfg.wPromise}·promise" +
                            $"   (superseded × {cfg.supersededPenalty})", small);
            DrawLegend();

            float maxTotal = Mathf.Max(0.01f, r.items.Count > 0 ? r.items.Max(i => i.total) : 1f);
            int rank = 1;
            foreach (var item in r.items)
            {
                var m = item.memory ?? agent.Memory.Get(item.memoryId);
                GUILayout.Space(4);
                GUILayout.Label($"<b>#{rank++}  {item.total:0.00}</b>  {m?.description}{(item.superseded ? "  <color=#999999>(superseded)</color>" : "")}", label);
                DrawScoreBar(item, cfg, maxTotal);
                GUILayout.Label($"   rel {item.relevance:0.00} · imp {item.importance:0.00} · rec {item.recency:0.00} · " +
                                $"relation {item.relationship:0.00} · promise {item.promise:0}", small);
            }
        }

        private void DrawLegend()
        {
            string[] names = { "relevance", "importance", "recency", "relationship", "promise" };
            var line = string.Join("  ", names.Select((n, i) => $"<color=#{ColorUtility.ToHtmlStringRGB(BarColors[i])}><b>{n}</b></color>"));
            GUILayout.Label(line, small);
        }

        private void DrawScoreBar(RetrievedMemory item, MemoryConfig cfg, float maxTotal)
        {
            Rect rect = GUILayoutUtility.GetRect(100, 14, GUILayout.ExpandWidth(true));
            float penalty = item.superseded ? cfg.supersededPenalty : 1f;
            float[] parts =
            {
                cfg.wRelevance * item.relevance, cfg.wImportance * item.importance, cfg.wRecency * item.recency,
                cfg.wRelationship * item.relationship, cfg.wPromise * item.promise
            };
            float x = rect.x;
            var old = GUI.color;
            for (int i = 0; i < parts.Length; i++)
            {
                float width = rect.width * parts[i] * penalty / maxTotal;
                GUI.color = BarColors[i];
                GUI.DrawTexture(new Rect(x, rect.y, width, rect.height), Texture2D.whiteTexture);
                x += width;
            }
            GUI.color = old;
        }
    }
}
