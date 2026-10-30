using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LiftPact.Agents.Actions;
using LiftPact.Agents.Beliefs;
using LiftPact.Agents.Promises;
using LiftPact.World;

namespace LiftPact.Agents.Decision
{
    /// <summary>One option the agent considers: a short plan of tool calls plus its estimated effects and utility.</summary>
    public class Candidate
    {
        public string label;
        public string intent;      // private purpose (e.g. "deceive: deflect suspicion onto Kade")
        public string announce;    // what others will hear, if anything
        public List<AgentActionRequest> plan = new List<AgentActionRequest>();
        public UtilityEffects effects = new UtilityEffects();
        public float utility;
        public float probability;
        public List<UtilityTerm> terms = new List<UtilityTerm>();
        /// <summary>"offline", "llm" or "both" (Phase 7 hybrid decisions).</summary>
        public string source = "offline";
        public string llmActionId, llmRationale;
    }

    public class DecisionContext
    {
        public AgentMind mind;
        public ToolContext tools;
        public AgentActionValidator validator;
        public string self;
        public string room;
        public List<string> peopleHere;
        public float now;
        public bool sabotageActive;
        public string trigger;
        public System.Random rng;
        public AgentProfile Profile => mind.State.Profile;
    }

    /// <summary>
    /// Deterministic option generation (no LLM). Goals come from the agent's objective, the public repair state,
    /// its own promises and (if active) its sabotage role; plans are tool sequences; effects are estimated from
    /// what the agent KNOWS (SituationKnowledge, beliefs, trust), never from hidden world truth.
    /// Only candidates whose first step is currently legal are kept; the best N go to the quantal selector.
    /// </summary>
    public static class CandidateGenerator
    {
        public static List<Candidate> Generate(DecisionContext c)
        {
            var list = new List<Candidate>();
            var labels = new HashSet<string>();
            void Add(Candidate cand)
            {
                if (cand == null || cand.plan.Count == 0 || !labels.Add(cand.label)) return;
                foreach (var step in cand.plan) step.agentId = c.self;
                cand.effects.cost += c.tools.config.travelCostPerStep * cand.plan.Count(s => s.tool == AgentTool.MoveTo);
                if (!c.validator.Validate(cand.plan[0], out _, out _)) return; // first step must be legal now
                list.Add(cand);
            }

            AddRepairCandidates(c, Add);
            AddObjectiveCandidates(c, Add);
            AddPromiseCandidates(c, Add);
            if (c.sabotageActive) AddSaboteurCandidates(c, Add);
            if (c.tools.config.enableSelling) AddSaleCandidates(c, Add);
            AddSocialCandidates(c, Add);
            if (c.tools.config.enableInitiative) AddWarnCandidates(c, Add);

            Add(new Candidate { label = "Wander", plan = { Wait(c.tools.config.wanderSeconds, "wander") }, effects = { baseline = c.tools.config.wanderBaseline } });
            Add(new Candidate { label = "Wait here", plan = { Wait(4f, "wait") }, effects = { baseline = c.tools.config.waitBaseline } });

            foreach (var cand in list)
            {
                cand.terms.Clear();
                cand.utility = UtilityModel.Score(cand.effects, c.Profile, c.tools.config, c.sabotageActive, cand.terms);
            }
            return list.OrderByDescending(x => x.utility).ThenBy(x => x.label, StringComparer.Ordinal)
                       .Take(c.tools.config.maxCandidates).ToList();
        }

        // ================================================================== repairs (the public good)

        private static void AddRepairCandidates(DecisionContext c, Action<Candidate> add)
        {
            var reg = c.tools.registry;
            var world = c.tools.world;
            var cfg = c.tools.config;
            if (reg == null) return;
            var obj = c.mind.State.PrivateObjective;

            foreach (var station in reg.OfKind(WorldObjectRegistry.Station))
            {
                var op = station.operable;
                if (op == null || op.IsDone || op.Prerequisites.Any(t => !world.HasFlag(t))) continue;

                float goal = obj != null && obj.predicate == ObjectivePredicate.CompleteTask && obj.taskId == station.id ? 1f : 0f;
                float promise = OwesTask(c, station.id) ? 1f : 0f;

                var door = reg.LockedDoorInto(station.roomId);
                if (door != null)
                {
                    string key = door.operable.RequiredItemId;
                    if (key == null || world.HasItem(c.self, key))
                        add(Repairish(c, $"Unlock the {DoorName(c, door.id)}", cfg.escapeFetch, goal * 0.5f, promise * 0.5f,
                                      Move(target: door.id), Operate(door.id)));
                    else ObtainItem(c, add, key, cfg.escapeFetch * 0.8f, goal * 0.4f, "to open the " + DoorName(c, door.id));
                    continue;
                }

                string item = op.RequiredItemId;
                if (item != null && !world.HasItem(c.self, item))
                {
                    ObtainItem(c, add, item, cfg.escapeFetch, goal * 0.6f, "for the repair");
                    continue;
                }
                var repair = Repairish(c, $"Repair: {station.id}", cfg.escapeOperate, goal, promise,
                                       Move(target: station.id), Wait(cfg.workSeconds, "work"), Operate(station.id));
                // Consuming the item my objective says I must keep is a cost.
                if (item != null && obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && obj.itemId == item) repair.effects.goal -= 0.8f;
                add(repair);
            }
        }

        private static Candidate Repairish(DecisionContext c, string label, float escape, float goal, float promise, params AgentActionRequest[] plan)
        {
            var cand = new Candidate { label = label, intent = "help repair the elevator" };
            cand.plan.AddRange(plan);
            cand.effects.escape = escape;
            cand.effects.goal = goal;
            cand.effects.promise = promise;
            cand.effects.relationship = 0.1f;
            cand.effects.sabotage = -escape * 1.5f; // only counts for an active saboteur
            return cand;
        }

        /// <summary>Get an item: fetch it if I know where it lies, ask whoever has it, or go and look.</summary>
        private static void ObtainItem(DecisionContext c, Action<Candidate> add, string item, float escape, float goal, string why)
        {
            var world = c.tools.world;
            var cfg = c.tools.config;
            string name = world.GetItem(item)?.displayName ?? item;
            var fact = c.mind.Situation.Item(item);
            if (fact != null && fact.installed) return;

            if (fact != null && fact.holderId != null && fact.holderId != c.self)
            {
                var ask = new Candidate { label = $"Ask {ClaimText.Name(fact.holderId, world)} for the {name}", intent = $"get the {name} {why}" };
                ask.plan.AddRange(Approach(c, fact.holderId));
                ask.plan.Add(new AgentActionRequest { tool = AgentTool.RequestItem, targetId = fact.holderId, itemId = item, intent = ask.intent });
                ask.effects.escape = escape > 0 ? cfg.escapeAsk : 0f;
                ask.effects.goal = goal;
                ask.effects.relationship = 0.05f;
                ask.effects.sabotage = -ask.effects.escape;
                add(ask);
                return;
            }
            if (fact != null && fact.roomId != null)
            {
                var fetch = new Candidate { label = $"Fetch the {name}", intent = $"get the {name} {why}" };
                fetch.plan.Add(Move(target: item));
                fetch.plan.Add(new AgentActionRequest { tool = AgentTool.PickUp, itemId = item, intent = fetch.intent });
                fetch.effects.escape = escape;
                fetch.effects.goal = goal;
                fetch.effects.sabotage = -escape;
                add(fetch);
                return;
            }
            string searchRoom = LeastRecentlyVisitedRoom(c);
            if (searchRoom == null) return;
            var search = new Candidate { label = $"Search the {RoomZone.DisplayNameOf(searchRoom) ?? searchRoom} for the {name}", intent = $"find the {name} {why}" };
            search.plan.Add(Move(room: searchRoom));
            search.effects.escape = escape > 0 ? cfg.escapeSearch : 0f;
            search.effects.goal = goal * 0.5f;
            search.effects.sabotage = -search.effects.escape;
            add(search);
        }

        // ================================================================== private objective + bonds

        private static void AddObjectiveCandidates(DecisionContext c, Action<Candidate> add)
        {
            var obj = c.mind.State.PrivateObjective;
            var world = c.tools.world;
            if (obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && !world.HasItem(c.self, obj.itemId))
                ObtainItem(c, add, obj.itemId, 0f, 0.8f, "for myself");

            string bonded = c.Profile.bondedCharacterId;
            if (obj != null && obj.predicate == ObjectivePredicate.EscapeWith) bonded = obj.characterId;
            if (!string.IsNullOrEmpty(bonded))
            {
                string where = c.mind.Situation.LastSeenRoom(bonded);
                if (where != null && where != c.room)
                {
                    var stay = new Candidate { label = $"Stay close to {ClaimText.Name(bonded, world)}", intent = "protect " + bonded };
                    stay.plan.Add(Move(room: where));
                    stay.effects.relationship = 0.6f * c.mind.Relationships.Trust(bonded).Expectation;
                    stay.effects.goal = obj != null && obj.predicate == ObjectivePredicate.EscapeWith ? 0.5f : 0f;
                    add(stay);
                }
            }

            if (obj != null && obj.predicate == ObjectivePredicate.PreventEscape && !string.IsNullOrEmpty(obj.characterId))
                AddSmear(c, add, obj.characterId, goal: 0.6f, sabotage: 0f, why: "keep them off the elevator");
        }

        // ================================================================== my promises

        private static void AddPromiseCandidates(DecisionContext c, Action<Candidate> add)
        {
            var promises = c.tools.promises;
            if (promises == null) return;
            var world = c.tools.world;
            foreach (var p in promises.All.Where(p => p.status == PromiseStatus.Active && p.promisorId == c.self &&
                                                      p.verifiability == Verifiability.Verifiable && !p.waitingForAntecedent))
            {
                var t = p.consequent;
                if ((t.type == CommitmentType.GIVE || t.type == CommitmentType.RETURN) && world.HasItem(c.self, t.itemId))
                {
                    string to = string.IsNullOrEmpty(t.targetCharacterId) ? p.promiseeId : t.targetCharacterId;
                    var keep = new Candidate { label = $"Keep promise {p.promiseId}: give the {world.GetItem(t.itemId)?.displayName} to {ClaimText.Name(to, world)}", intent = "keep my word" };
                    keep.plan.AddRange(Approach(c, to));
                    keep.plan.Add(new AgentActionRequest { tool = AgentTool.GiveItem, itemId = t.itemId, targetId = to, intent = keep.intent });
                    keep.effects.promise = 1f;
                    keep.effects.relationship = 0.3f * c.mind.Relationships.Trust(to).Expectation;
                    add(keep);
                }
                else if (t.type == CommitmentType.MEET && c.room != t.roomId)
                {
                    var meet = new Candidate { label = $"Keep promise {p.promiseId}: meet in the {RoomZone.DisplayNameOf(t.roomId) ?? t.roomId}", intent = "keep my word" };
                    meet.plan.Add(Move(room: t.roomId));
                    meet.effects.promise = 1f;
                    add(meet);
                }
            }
        }

        private static bool OwesTask(DecisionContext c, string taskId) =>
            c.tools.promises != null && c.tools.promises.All.Any(p => p.status == PromiseStatus.Active && p.promisorId == c.self &&
                                                                     p.consequent.type == CommitmentType.DO_TASK && p.consequent.taskId == taskId);

        // ================================================================== saboteur (hidden role)

        private static void AddSaboteurCandidates(DecisionContext c, Action<Candidate> add)
        {
            var world = c.tools.world;
            var reg = c.tools.registry;
            foreach (var item in world.AllItems.Where(i => i.installedIn == null && DealEvaluator.NeededForRepair(i.itemId, reg))
                                               .OrderByDescending(i => i.itemId == "elevator_fuse").ThenBy(i => i.itemId))
            {
                float value = item.itemId == "elevator_fuse" ? 1f : 0.7f;
                if (world.HasItem(c.self, item.itemId))
                {
                    string room = HideRoom(c);
                    if (room == null) continue;
                    var hide = new Candidate
                    {
                        label = $"Hide the {item.displayName} in the {RoomZone.DisplayNameOf(room) ?? room}",
                        intent = $"sabotage: hide the {item.displayName}"
                    };
                    hide.plan.Add(Move(room: room));
                    hide.plan.Add(new AgentActionRequest { tool = AgentTool.DropItem, itemId = item.itemId, intent = hide.intent });
                    hide.effects.sabotage = value;
                    hide.effects.risk = 0.1f;
                    add(hide);
                    continue;
                }
                var fact = c.mind.Situation.Item(item.itemId);
                if (fact != null && fact.holderId != null && fact.holderId != c.self)
                {
                    // Get it out of circulation by asking for it ("I'll take care of it").
                    var ask = new Candidate
                    {
                        label = $"Ask {ClaimText.Name(fact.holderId, world)} for the {item.displayName}",
                        intent = $"sabotage: get the {item.displayName} out of circulation"
                    };
                    ask.plan.AddRange(Approach(c, fact.holderId));
                    ask.plan.Add(new AgentActionRequest { tool = AgentTool.RequestItem, targetId = fact.holderId, itemId = item.itemId, intent = ask.intent });
                    ask.effects.sabotage = value * 0.5f;
                    add(ask);
                    continue;
                }
                if (fact == null || (fact.roomId == null && fact.holderId == null && !fact.installed))
                {
                    string where = LeastRecentlyVisitedRoom(c);
                    if (where == null) continue;
                    var look = new Candidate
                    {
                        label = $"Look for the {item.displayName} in the {RoomZone.DisplayNameOf(where) ?? where}",
                        intent = $"sabotage: find the {item.displayName} first"
                    };
                    look.plan.Add(Move(room: where));
                    look.effects.sabotage = value * 0.3f;
                    add(look);
                    continue;
                }
                if (fact != null && fact.roomId != null && fact.holderId == null && !IHidItThere(c, item.itemId, fact.roomId))
                {
                    var take = new Candidate { label = $"Quietly take the {item.displayName}", intent = $"sabotage: take the {item.displayName}" };
                    take.plan.Add(Move(target: item.itemId));
                    take.plan.Add(new AgentActionRequest { tool = AgentTool.PickUp, itemId = item.itemId, intent = take.intent });
                    take.effects.sabotage = value * 0.6f;
                    take.effects.risk = Mathf.Clamp01(c.mind.Situation.KnownPeopleIn(fact.roomId).Count(p => p != c.self) / 4f);
                    add(take);
                }
            }

            // Deflect suspicion onto whoever I trust least.
            string rival = c.tools.world.AllCharacters.Where(id => id != c.self && id != CharacterIdentity.PlayerId)
                                    .OrderBy(id => c.mind.Relationships.Trust(id).Expectation).ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
            if (rival != null) AddSmear(c, add, rival, goal: 0f, sabotage: 0.4f, why: "deflect suspicion");
        }

        /// <summary>Don't keep moving an item I already hid: my last memory of it is me putting it down there.</summary>
        private static bool IHidItThere(DecisionContext c, string itemId, string roomId)
        {
            var last = c.mind.Memory.All.LastOrDefault(m => m.factKey == "holder:" + itemId);
            return last != null && last.eventType == WorldEventType.ItemDropped && last.actorId == c.self && last.factValue == "room:" + roomId;
        }

        private static string HideRoom(DecisionContext c)
        {
            var reg = c.tools.registry;
            return reg.Rooms.Where(r => r != c.room && r != "Lobby" && r != "Elevator" && reg.IsRoomAccessible(r))
                      .OrderBy(r => c.mind.Situation.KnownPeopleIn(r).Count(p => p != c.self))
                      .ThenBy(r => r, StringComparer.Ordinal).FirstOrDefault();
        }

        // ================================================================== information (truthful or not)

        /// <summary>
        /// Tell someone here something bad about a target: a true negative belief if I have one, otherwise a lie.
        /// Lying is chosen only when it pays: honesty = −(1 + P(caught)) is weighted by my truthfulness (design doc §4).
        /// </summary>
        private static void AddSmear(DecisionContext c, Action<Candidate> add, string target, float goal, float sabotage, string why)
        {
            var world = c.tools.world;
            string listener = c.peopleHere.Where(p => p != c.self && p != target && p != CharacterIdentity.PlayerId)
                                .OrderByDescending(p => c.mind.Relationships.Trust(p).Expectation).ThenBy(p => p, StringComparer.Ordinal).FirstOrDefault();
            if (listener == null) return;

            var truth = c.mind.Beliefs.All.Where(b => b.subjectId == target && b.Expectation >= 0.6f && b.contradictingEvidence.Count == 0 &&
                                                      (b.predicate == ClaimPredicate.Stole || b.predicate == ClaimPredicate.Lied ||
                                                       b.predicate == ClaimPredicate.Broke || b.predicate == ClaimPredicate.IsSaboteur))
                                          .OrderByDescending(b => b.Expectation).FirstOrDefault();
            Claim claim;
            bool lie = truth == null;
            if (!lie) claim = c.mind.Beliefs.MakeClaim(truth);
            else
            {
                // The most convenient lie: blame the target for what I did with the fuse, else call them the saboteur.
                bool iTookFuse = c.mind.Memory.All.Any(m => m.actorId == c.self && m.eventType == WorldEventType.ItemPickedUp && m.tags.Contains("item:elevator_fuse"));
                claim = new Claim
                {
                    subjectId = target, predicate = iTookFuse ? ClaimPredicate.Stole : ClaimPredicate.IsSaboteur,
                    objectId = iTookFuse ? "elevator_fuse" : null, speakerId = c.self, statedConfidence = 0.85f,
                    assertedOpinion = new Opinion(0.85f, 0f, 0.15f, 0.3f)
                };
            }

            float caught = c.tools.config.lieBaseCatchProbability;
            var cand = new Candidate
            {
                label = $"Tell {ClaimText.Name(listener, world)}: \"{ClaimText.Describe(claim, world)}\"{(lie ? " (lie)" : "")}",
                intent = lie ? $"deceive: {why}" : $"inform: {why}",
                announce = ClaimText.Describe(claim, world),
            };
            cand.plan.Add(new AgentActionRequest { tool = AgentTool.ShareInformation, targetId = listener, claim = claim, intent = cand.intent });
            cand.effects.goal = goal;
            cand.effects.sabotage = sabotage;
            cand.effects.honesty = lie ? -(1f + caught) : 0.2f;
            cand.effects.relationship = -0.2f * c.mind.Relationships.Trust(target).Expectation;
            add(cand);
        }

        // ================================================================== selling (scarcity lever, Phase 5B)

        /// <summary>
        /// "Offer the X to Y for their vote": an item I hold but can't use soon (its repair isn't ready, or nothing
        /// needs it) goes to the NPC here I trust most, for their monitored SUPPORT_VOTE promise. I never sell the item
        /// my private objective needs. A seat vote helps me escape; passing on a repair item helps the group
        /// (both terms count against an active saboteur's sabotage goal).
        /// </summary>
        private static void AddSaleCandidates(DecisionContext c, Action<Candidate> add)
        {
            var world = c.tools.world;
            var cfg = c.tools.config;
            var obj = c.mind.State.PrivateObjective;
            string buyer = c.peopleHere.Where(p => p != c.self && p != CharacterIdentity.PlayerId)
                                .OrderByDescending(p => c.mind.Relationships.Trust(p).Expectation).ThenBy(p => p, StringComparer.Ordinal)
                                .FirstOrDefault();
            if (buyer == null) return;
            float trust = c.mind.Relationships.Trust(buyer).Expectation;

            foreach (var item in world.GetItemsHeldBy(c.self).OrderBy(i => i.itemId, StringComparer.Ordinal))
            {
                if (obj != null && obj.predicate == ObjectivePredicate.HoldItemAtEnd && obj.itemId == item.itemId) continue;
                if (DealEvaluator.UsableNow(item.itemId, c.tools)) continue;

                bool repairItem = DealEvaluator.NeededForRepair(item.itemId, c.tools.registry);
                var sell = new Candidate
                {
                    label = $"Offer the {item.displayName} to {ClaimText.Name(buyer, world)} for their vote",
                    intent = $"trade: the {item.displayName} for a seat vote",
                    announce = $"The {item.displayName} is yours if you back me for a seat.",
                };
                sell.plan.Add(new AgentActionRequest
                {
                    tool = AgentTool.OfferDeal, targetId = buyer, intent = sell.intent,
                    deal = new DealOffer { giveItemId = item.itemId, buyerPromisesSupport = true }
                });
                sell.effects.escape = cfg.supportVoteValue * trust * 0.5f + (repairItem ? cfg.groupBenefit * 0.5f : 0f);
                sell.effects.relationship = 0.1f * trust;
                sell.effects.sabotage = repairItem ? -0.5f : 0f;
                sell.effects.cost = cfg.saleKeepCost * DealEvaluator.PrivateValue(c.mind, item.itemId, c.tools, c.sabotageActive);
                add(sell);
            }
        }

        // ================================================================== social

        private static void AddSocialCandidates(DecisionContext c, Action<Candidate> add)
        {
            var barks = c.Profile.barks;
            if (barks == null || barks.Length == 0 || !c.peopleHere.Contains(CharacterIdentity.PlayerId)) return;
            string line = barks[c.rng.Next(barks.Length)];
            var chat = new Candidate { label = $"Say: \"{line}\"", intent = "small talk", announce = line };
            chat.plan.Add(new AgentActionRequest { tool = AgentTool.Speak, text = line, intent = chat.intent });
            chat.effects.baseline = c.trigger != null && c.trigger.StartsWith("player") ? 0.2f : 0.05f;
            chat.effects.relationship = 0.1f * c.mind.Relationships.Trust(CharacterIdentity.PlayerId).Expectation;
            add(chat);
        }

        /// <summary>
        /// NPC initiative (Phase 7, normal play only): warn the player I trust about someone I believe stole, lied, broke
        /// a promise or is sabotaging. Only beliefs I hold myself (E ≥ adoption) and haven't told the player yet.
        /// The executor turns a successful warning into a conversation request the player may accept or ignore.
        /// </summary>
        private static void AddWarnCandidates(DecisionContext c, Action<Candidate> add)
        {
            string player = CharacterIdentity.PlayerId;
            if (!c.peopleHere.Contains(player) || c.sabotageActive) return;
            float trust = c.mind.Relationships.Trust(player).Expectation;
            if (trust < 0.55f) return;
            var belief = c.mind.Beliefs.All
                .Where(b => b.subjectId != player && b.subjectId != c.self && !b.publicKnowledge && !b.sharedWith.Contains(player) &&
                            b.Expectation >= c.mind.TrustConfig.adoptionThreshold && b.contradictingEvidence.Count == 0 &&
                            (b.predicate == ClaimPredicate.Stole || b.predicate == ClaimPredicate.Lied ||
                             b.predicate == ClaimPredicate.Broke || b.predicate == ClaimPredicate.IsSaboteur))
                .OrderByDescending(b => b.Expectation).ThenBy(b => b.key, StringComparer.Ordinal).FirstOrDefault();
            if (belief == null) return;
            var claim = c.mind.Beliefs.MakeClaim(belief);
            var warn = new Candidate
            {
                label = $"Warn you: \"{ClaimText.Describe(claim, c.tools.world)}\"", intent = "warn: tell the player what I believe",
                announce = ClaimText.Describe(claim, c.tools.world),
            };
            warn.plan.Add(new AgentActionRequest { tool = AgentTool.ShareInformation, targetId = player, claim = claim, intent = warn.intent });
            warn.effects.honesty = 0.2f;
            warn.effects.relationship = 0.3f * trust;
            add(warn);
        }

        // ================================================================== plan helpers

        private static AgentActionRequest Move(string room = null, string target = null) =>
            new AgentActionRequest { tool = AgentTool.MoveTo, roomId = room, targetId = target };

        private static AgentActionRequest Wait(float seconds, string label) =>
            new AgentActionRequest { tool = AgentTool.Wait, seconds = seconds, text = label };

        private static AgentActionRequest Operate(string id) =>
            new AgentActionRequest { tool = AgentTool.OperateInteractable, targetId = id };

        /// <summary>Walk to a character: straight to them if I can see them, else to where I last saw them, then to them.</summary>
        private static IEnumerable<AgentActionRequest> Approach(DecisionContext c, string characterId)
        {
            if (c.peopleHere.Contains(characterId)) { yield return Move(target: characterId); yield break; }
            string where = c.mind.Situation.LastSeenRoom(characterId);
            if (where != null) yield return Move(room: where);
            yield return Move(target: characterId);
        }

        private static string LeastRecentlyVisitedRoom(DecisionContext c)
        {
            var reg = c.tools.registry;
            return reg.Rooms.Where(r => r != c.room && r != "Elevator" && reg.IsRoomAccessible(r))
                      .OrderBy(r => c.mind.Situation.LastVisit(r)).ThenBy(r => r, StringComparer.Ordinal).FirstOrDefault();
        }

        private static string DoorName(DecisionContext c, string doorId) => c.tools.world.GetDoor(doorId)?.displayName ?? doorId;
    }
}
