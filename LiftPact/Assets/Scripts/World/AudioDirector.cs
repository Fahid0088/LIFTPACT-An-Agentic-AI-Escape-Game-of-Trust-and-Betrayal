using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Audio;
using LiftPact.Agents;
using LiftPact.Core;
using LiftPact.Finale;
using LiftPact.UI;

namespace LiftPact.World
{
    /// <summary>
    /// The soundscape: room ambience crossfaded by the player's room, three music layers that open up with tension, footsteps
    /// by floor for the player and nearby NPCs, world sounds and stingers on events the player actually witnessed. Mixer
    /// snapshots follow the power state and the finale. Off in experiments.
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        private const float StepMeters = 1.7f;
        private const float AmbienceFade = 1.5f;

        [SerializeField] private AudioLibrary library;
        [SerializeField] private AudioMixer mixer;

        private AudioMixerGroup musicGroup, sfxGroup, ambienceGroup, uiGroup;
        private readonly Dictionary<string, AudioSource> ambience = new Dictionary<string, AudioSource>();
        private AudioSource musicBase, musicTension, musicFinale, stinger, player2D;
        private readonly List<(Transform t, AudioSource source, string id, Vector3 last, float walked)> walkers = new List<(Transform, AudioSource, string, Vector3, float)>();
        private Transform playerTransform;
        private string snapshot;
        private bool started;

        public void Configure(AudioLibrary audioLibrary, AudioMixer audioMixer)
        {
            library = audioLibrary;
            mixer = audioMixer;
        }

        private void Start()
        {
            if (Experiment.IsActive || library == null || RoundManager.Instance == null) { enabled = false; return; }
            if (mixer != null)
            {
                musicGroup = Group("Music");
                sfxGroup = Group("SFX");
                ambienceGroup = Group("Ambience");
                uiGroup = Group("UI");
            }

            foreach (var (room, clip) in new[] { ("Lobby", library.ambienceLobby), ("Generator", library.ambienceGenerator), ("Storage", library.ambienceStorage),
                                                 ("Security", library.ambienceSecurity), ("Lounge", library.ambienceLounge) })
                if (clip != null) ambience[room] = Loop("Ambience_" + room, clip, ambienceGroup, 0f, 1f);

            musicBase = Loop("Music_Base", library.musicBase, musicGroup, 0.1f, library.musicPitch);
            musicTension = Loop("Music_Tension", library.musicTension, musicGroup, 0f, library.musicPitch);
            musicFinale = Loop("Music_Finale", library.musicFinale, musicGroup, 0f, library.musicPitch);
            stinger = OneShot("Stinger", sfxGroup);
            player2D = OneShot("WorldSfx", sfxGroup);

            foreach (var id in FindObjectsByType<CharacterIdentity>(FindObjectsSortMode.None))
            {
                bool isPlayer = id.CharacterId == CharacterIdentity.PlayerId;
                if (isPlayer) playerTransform = id.transform;
                var src = id.gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.outputAudioMixerGroup = sfxGroup;
                src.spatialBlend = isPlayer ? 0f : 1f;
                src.minDistance = 1.5f;
                src.maxDistance = 14f;
                src.volume = isPlayer ? 0.3f : 0.5f;
                walkers.Add((id.transform, src, id.CharacterId, id.transform.position, 0f));
            }

            var dialogue = DialogueController.Instance;
            if (dialogue != null && dialogue.View != null && dialogue.View.audioSource != null) dialogue.View.audioSource.outputAudioMixerGroup = uiGroup;
            RoundManager.Instance.Events.OnEvent += OnWorldEvent;
            started = true;
        }

        private void OnDestroy()
        {
            if (started && RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= OnWorldEvent;
        }

        private AudioMixerGroup Group(string name) => mixer.FindMatchingGroups(name).FirstOrDefault(g => g.name == name);

        private AudioSource Loop(string name, AudioClip clip, AudioMixerGroup group, float volume, float pitch)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = true;
            s.spatialBlend = 0f;
            s.volume = volume;
            s.pitch = pitch;
            s.outputAudioMixerGroup = group;
            if (clip != null) s.Play();
            return s;
        }

        private AudioSource OneShot(string name, AudioMixerGroup group)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.outputAudioMixerGroup = group;
            return s;
        }

        private void Update()
        {
            var round = RoundManager.Instance;
            if (round == null) return;
            string room = round.World.GetCharacterRoom(CharacterIdentity.PlayerId);
            float sfx = GameSettings.SfxVolume, music = GameSettings.MusicVolume;
            foreach (var kv in ambience)
                kv.Value.volume = Mathf.MoveTowards(kv.Value.volume, kv.Key == room ? 0.45f * sfx : 0f, Time.unscaledDeltaTime / AmbienceFade);
            if (musicBase != null) musicBase.volume = 0.1f * music;
            stinger.volume = player2D.volume = sfx;
            foreach (var w in walkers) if (w.source != null) w.source.volume = (w.id == CharacterIdentity.PlayerId ? 0.3f : 0.5f) * sfx;

            var stage = FinaleDirector.Instance != null ? FinaleDirector.Instance.Stage : FinaleStage.Running;
            bool inFinale = stage != FinaleStage.Running;
            float left = round.RoundSeconds - round.GameTime;
            Fade(musicTension, (inFinale || left <= 180f ? 0.14f : 0f) * music);
            Fade(musicFinale, (inFinale ? 0.18f : 0f) * music);

            string want = inFinale ? "Finale" : round.World.HasFlag("restore_power") ? "Powered" : "Blackout";
            if (want != snapshot)
            {
                snapshot = want;
                mixer?.FindSnapshot(want)?.TransitionTo(2.5f);
            }

            for (int i = 0; i < walkers.Count; i++)
            {
                var w = walkers[i];
                if (w.t == null) continue;
                Vector3 p = w.t.position;
                float moved = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(w.last.x, w.last.z));
                float walked = w.walked + (moved < 1f ? moved : 0f); // a teleport isn't walking
                if (walked >= StepMeters)
                {
                    walked = 0f;
                    Step(w.source, round.World.GetCharacterRoom(w.id));
                }
                walkers[i] = (w.t, w.source, w.id, p, walked);
            }
        }

        private static void Fade(AudioSource s, float target)
        {
            if (s != null) s.volume = Mathf.MoveTowards(s.volume, target, Time.unscaledDeltaTime * 0.1f);
        }

        private void Step(AudioSource source, string room)
        {
            var clips = room == "Lobby" || room == "Lounge" ? library.stepsCarpet : room == "Security" || room == "Elevator" ? library.stepsWood : library.stepsConcrete;
            if (clips.Length == 0) return;
            source.pitch = Random.Range(0.92f, 1.08f);
            source.PlayOneShot(clips[Random.Range(0, clips.Length)]);
        }

        private void OnWorldEvent(WorldEvent e)
        {
            const string me = CharacterIdentity.PlayerId;
            bool seen = e.isPublic || e.witnesses.Contains(me);
            if (!seen) return;
            switch (e.type)
            {
                case WorldEventType.DoorUnlocked: player2D.PlayOneShot(library.doorUnlock, 0.7f); break;
                case WorldEventType.RepairCompleted: player2D.PlayOneShot(library.repairDone, 0.7f); break;
                case WorldEventType.ItemPickedUp when e.actorId == me: player2D.PlayOneShot(library.pickup, 0.6f); break;
                case WorldEventType.ItemGiven: player2D.PlayOneShot(library.itemGiven, 0.5f); break;
                case WorldEventType.PromiseCreated when e.actorId == me || e.targetId == me: stinger.PlayOneShot(library.pactSealed, 0.7f); break;
                case WorldEventType.PromiseBroken: stinger.PlayOneShot(library.betrayalRevealed, 0.8f); break;
                case WorldEventType.LieDetected: stinger.PlayOneShot(library.lieExposed, 0.7f); break;
                case WorldEventType.VoteCast when e.targetId == me: stinger.PlayOneShot(library.voteCard, 0.6f); break;
                case WorldEventType.ElevatorOperational: stinger.PlayOneShot(library.elevatorDing, 0.9f); break;
            }
        }
    }
}
