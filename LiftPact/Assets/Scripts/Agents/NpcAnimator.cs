using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using LiftPact.Core;
using LiftPact.Finale;
using LiftPact.UI;
using LiftPact.World;

namespace LiftPact.Agents
{
    public enum NpcPose { Locomotion = 0, Talk = 1, Work = 2, Nervous = 3, Sit = 4, Cheer = 5, Defeated = 6 }

    /// <summary>
    /// Maps what the brain and the world are doing to the character's animation: walk from NavMesh speed, work during repair
    /// time, talk in conversation, cheer or slump at the end, a pointed finger on an accusation, idle tells, and a clamped
    /// head turn toward whoever matters. Display only: it reads state and never writes any. Off in experiments, where the
    /// character model is switched off altogether.
    /// </summary>
    public class NpcAnimator : MonoBehaviour
    {
        public const string SpeedParam = "Speed", PoseParam = "Pose", PointParam = "Point", TellParam = "Tell";

        private const float MaxYaw = 65f, MaxPitch = 30f, LookSpeed = 4f, NoticeDistance = 4f, FloorClearance = 0.07f;
        private static readonly int Speed = Animator.StringToHash(SpeedParam), Pose = Animator.StringToHash(PoseParam),
                                    Point = Animator.StringToHash(PointParam), Tell = Animator.StringToHash(TellParam);

        [SerializeField] private Animator animator;

        private NavMeshAgent nav;
        private AgentController agent;
        private NpcBrainDriver driver;
        private NpcVisualConfig config;
        private Transform head, neck, player, iris, visual;
        private Renderer model;
        private Transform[] lowBones = new Transform[0];
        private float lift;
        private Vector3[] exits = new Vector3[0];
        private float smoothedSpeed, yaw, pitch, nextTell, tellUntil, accuseUntil, glanceUntil;
        private Vector3 accuseTarget, glanceTarget;
        private bool subscribed;

        public Transform HeadBone => head;
        public NpcPose CurrentPose { get; private set; }

        public void Configure(Animator characterAnimator) => animator = characterAnimator;

        private void Awake()
        {
            if (animator == null) { enabled = false; return; }
            if (Experiment.IsActive)
            {
                animator.gameObject.SetActive(false);
                enabled = false;
                return;
            }
            nav = GetComponent<NavMeshAgent>();
            agent = GetComponent<AgentController>();
            driver = GetComponent<NpcBrainDriver>();
            config = animator.GetComponent<NpcVisualConfig>();
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            visual = animator.transform;
            model = animator.GetComponentInChildren<Renderer>();
            lowBones = new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg }
                .Select(animator.GetBoneTransform).Where(b => b != null).ToArray();
            nextTell = Time.time + Random.Range(6f, 14f);
        }

        private void Start()
        {
            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
            {
                if (id.CharacterId == CharacterIdentity.PlayerId) player = id.transform;
                else if (id.DisplayName.Contains("Iris")) iris = id.transform;
            }
            var doors = FindObjectsByType<LockedDoor>(FindObjectsSortMode.None);
            exits = new Vector3[doors.Length];
            for (int i = 0; i < doors.Length; i++) exits[i] = doors[i].transform.position;
            if (RoundManager.Instance != null)
            {
                RoundManager.Instance.Events.OnEvent += OnWorldEvent;
                subscribed = true;
            }
        }

        private void OnDestroy()
        {
            if (subscribed && RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= OnWorldEvent;
        }

        private void OnWorldEvent(WorldEvent e)
        {
            if (e.type != WorldEventType.NPCAccused || e.actorId != agent.AgentId) return;
            animator.SetTrigger(Point);
            accuseUntil = Time.time + 2.5f;
            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
                if (id.CharacterId == e.targetId) accuseTarget = id.transform.position + Vector3.up * 1.5f;
        }

        private NpcPose Decide()
        {
            var stage = FinaleDirector.Instance != null ? FinaleDirector.Instance.Stage : FinaleStage.Running;
            if (stage == FinaleStage.Boarding || stage == FinaleStage.Results)
            {
                var result = FinaleDirector.Instance.Result;
                return result != null && result.seated.Contains(agent.AgentId) ? NpcPose.Cheer : NpcPose.Defeated;
            }
            var brain = driver != null ? driver.Brain : null;
            bool inDialogue = DialogueController.Instance != null && DialogueController.Instance.Partner == agent;
            if (inDialogue || (brain != null && !string.IsNullOrEmpty(brain.ConversationPartner))) return NpcPose.Talk;
            if (brain != null && brain.IsWorking) return NpcPose.Work;
            if (smoothedSpeed < 0.1f && Nervous()) return NpcPose.Nervous;
            return NpcPose.Locomotion;
        }

        /// <summary>Kade can't stand still (04 §3), and nobody is calm in the last minute.</summary>
        private bool Nervous()
        {
            var round = RoundManager.Instance;
            bool lastMinute = round != null && round.RoundSeconds - round.GameTime <= 60f;
            return lastMinute || (config != null && config.TellLook == NpcTellLook.Exit);
        }

        private void Update()
        {
            float target = nav != null && nav.enabled ? nav.velocity.magnitude : 0f;
            smoothedSpeed = Mathf.MoveTowards(smoothedSpeed, target, Time.deltaTime * 6f);
            animator.SetFloat(Speed, smoothedSpeed);

            CurrentPose = Decide();
            animator.SetInteger(Pose, (int)CurrentPose);

            if (Time.time >= nextTell)
            {
                nextTell = Time.time + Random.Range(8f, 16f);
                if (CurrentPose == NpcPose.Locomotion && smoothedSpeed < 0.1f)
                {
                    animator.SetTrigger(Tell);
                    tellUntil = Time.time + 2.5f;
                }
                if (config != null && config.TellLook == NpcTellLook.Exit && exits.Length > 0)
                {
                    glanceTarget = exits[Random.Range(0, exits.Length)] + Vector3.up * 1.5f;
                    glanceUntil = Time.time + 1.2f;
                    nextTell = Time.time + Random.Range(2.5f, 6f); // restless: Kade glances far more often
                }
            }
        }

        /// <summary>Who to look at right now; false means straight ahead.</summary>
        private bool LookTarget(out Vector3 at)
        {
            at = default;
            if (Time.time < accuseUntil) { at = accuseTarget; return true; }
            if (player != null && DialogueController.Instance != null && DialogueController.Instance.Partner == agent)
            {
                at = player.position + Vector3.up * 1.6f;
                return true;
            }
            if (Time.time < glanceUntil) { at = glanceTarget; return true; }
            if (Time.time < tellUntil && config != null)
            {
                switch (config.TellLook)
                {
                    case NpcTellLook.Down: at = transform.position + transform.forward * 0.6f + Vector3.up * 0.8f; return true;
                    case NpcTellLook.Iris when iris != null && iris != transform: at = iris.position + Vector3.up * 1.5f; return true;
                }
            }
            if (player != null && CurrentPose != NpcPose.Work && (player.position - transform.position).sqrMagnitude < NoticeDistance * NoticeDistance)
            {
                at = player.position + Vector3.up * 1.6f;
                return true;
            }
            return false;
        }

        /// <summary>Kneeling and crouching clips were made for another skeleton's proportions: keep legs out of the floor.</summary>
        private void KeepAboveFloor()
        {
            float wanted = 0f;
            if (CurrentPose == NpcPose.Work || CurrentPose == NpcPose.Defeated || CurrentPose == NpcPose.Sit)
            {
                float lowest = float.MaxValue;
                foreach (var b in lowBones) lowest = Mathf.Min(lowest, b.position.y - transform.position.y);
                wanted = Mathf.Max(0f, FloorClearance - (lowest - lift));
            }
            lift = Mathf.MoveTowards(lift, wanted, Time.deltaTime * 0.8f);
            visual.localPosition = Vector3.up * lift;
        }

        private void LateUpdate()
        {
            if (head == null) return;
            // Off screen the Animator stops rewriting the bones (CullUpdateTransforms), and a turn on top of last frame's turn adds up.
            if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate && (model == null || !model.isVisible)) return;
            KeepAboveFloor();
            float wantYaw = 0f, wantPitch = 0f;
            if (LookTarget(out var at))
            {
                var local = transform.InverseTransformDirection((at - head.position).normalized);
                float y = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(y) < 110f) // behind the shoulder: don't try
                {
                    wantYaw = Mathf.Clamp(y, -MaxYaw, MaxYaw);
                    wantPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg, -MaxPitch, MaxPitch);
                }
            }
            float t = 1f - Mathf.Exp(-LookSpeed * Time.deltaTime);
            yaw = Mathf.Lerp(yaw, wantYaw, t);
            pitch = Mathf.Lerp(pitch, wantPitch, t);

            var turn = transform.rotation * Quaternion.Euler(pitch, yaw, 0f) * Quaternion.Inverse(transform.rotation);
            if (neck != null) neck.rotation = Quaternion.Slerp(Quaternion.identity, turn, 0.35f) * neck.rotation;
            head.rotation = Quaternion.Slerp(Quaternion.identity, turn, 0.65f) * head.rotation;
        }
    }
}
