using UnityEngine;

namespace LiftPact.World
{
    /// <summary>The clips the game uses (filled by the builder from Assets/ThirdParty/Audio; every licence is in LICENSES.md).</summary>
    [CreateAssetMenu(menuName = "LiftPact/Audio Library", fileName = "AudioLibrary")]
    public class AudioLibrary : ScriptableObject
    {
        [Header("Room ambience (loops)")]
        public AudioClip ambienceLobby, ambienceGenerator, ambienceStorage, ambienceSecurity, ambienceLounge;
        [Header("Music layers (loops). Real tracks in Assets/ThirdParty/Audio/Music/ replace these drones.")]
        public AudioClip musicBase, musicTension, musicFinale;
        public float musicPitch = 0.6f;
        [Header("Footsteps by floor")]
        public AudioClip[] stepsCarpet = new AudioClip[0], stepsConcrete = new AudioClip[0], stepsWood = new AudioClip[0];
        [Header("World")]
        public AudioClip doorUnlock, repairDone, pickup, itemGiven;
        [Header("Stingers")]
        public AudioClip pactSealed, betrayalRevealed, lieExposed, voteCard, elevatorDing;
    }
}
