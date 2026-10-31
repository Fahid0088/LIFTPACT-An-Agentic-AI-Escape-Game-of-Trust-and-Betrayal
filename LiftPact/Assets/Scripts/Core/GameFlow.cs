using UnityEngine;
using UnityEngine.SceneManagement;

namespace LiftPact.Core
{
    public enum FlowState { Menu, Intro, Playing }

    /// <summary>
    /// What the next load of the hotel scene is for: the menu (the frozen hotel behind it, nothing logged), the intro, or
    /// the round. The hotel scene is the only scene, so "start a round" means reload it with these settings.
    /// Experiments and tests never see the front end: Experiment.Current or SkipFrontEnd go straight to the round.
    /// </summary>
    public static class GameFlow
    {
        public static FlowState State { get; private set; } = FlowState.Menu;

        /// <summary>Tests: load the scene straight into a running round.</summary>
        public static bool SkipFrontEnd { get; set; }

        /// <summary>Calm mode: no saboteur in this session's rounds. Story (false) follows the RoundConfig.</summary>
        public static bool CalmMode { get; set; }

        /// <summary>The condition normal play runs under. Anything but C only through Research mode's selector.</summary>
        public static Condition PlayCondition { get; set; } = Condition.C;

        public static bool IntroSeen { get; private set; }

        public static bool InFrontEnd => !Experiment.IsActive && !SkipFrontEnd && State != FlowState.Playing;
        public static bool InMenu => InFrontEnd && State == FlowState.Menu;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            State = FlowState.Menu;
            CalmMode = false;
            PlayCondition = Condition.C;
            IntroSeen = false;
        }

        /// <summary>From the menu: seed = null picks a new one. The intro plays once per session.</summary>
        public static void Play(int? seed)
        {
            State = IntroSeen ? FlowState.Playing : FlowState.Intro;
            Reload(seed);
        }

        /// <summary>Back into a round without the intro: the same seed, or a new one.</summary>
        public static void Restart(int? seed)
        {
            State = FlowState.Playing;
            Reload(seed);
        }

        public static void ToMenu()
        {
            State = FlowState.Menu;
            Reload(null);
        }

        /// <summary>The intro ended or was skipped: the clock can start.</summary>
        public static void IntroDone()
        {
            IntroSeen = true;
            State = FlowState.Playing;
        }

        /// <summary>Tests: back to a fresh session's menu.</summary>
        public static void ResetForTests()
        {
            ResetStatics();
            RoundManager.SeedOverride = null;
        }

        private static void Reload(int? seed)
        {
            RoundManager.SeedOverride = seed;
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
