using UnityEngine;
using UnityEngine.Rendering;
using LiftPact.Core;
using LiftPact.Finale;

namespace LiftPact.World
{
    /// <summary>
    /// Post-processing per mood on top of the base grade: a colour LUT for blackout, powered and finale, plus chromatic
    /// aberration only under tension (under a minute left, or the vote). Off in experiments.
    /// </summary>
    public class MoodDirector : MonoBehaviour
    {
        [SerializeField] private VolumeProfile blackout, powered, finale, tension;
        [SerializeField] private string powerTaskId = "restore_power";
        [SerializeField] private float blendSeconds = 2.5f;

        private Volume vBlackout, vPowered, vFinale, vTension;
        private float tensionWeight;

        public void Configure(VolumeProfile blackoutProfile, VolumeProfile poweredProfile, VolumeProfile finaleProfile, VolumeProfile tensionProfile)
        {
            blackout = blackoutProfile;
            powered = poweredProfile;
            finale = finaleProfile;
            tension = tensionProfile;
        }

        private void Start()
        {
            if (Experiment.IsActive || blackout == null) { enabled = false; return; }
            vBlackout = Make("Mood_Blackout", blackout, 1f);
            vPowered = Make("Mood_Powered", powered, 0f);
            vFinale = Make("Mood_Finale", finale, 0f);
            vTension = Make("Mood_Tension", tension, 0f);
        }

        private Volume Make(string name, VolumeProfile profile, float weight)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var v = go.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 10f;
            v.sharedProfile = profile;
            v.weight = weight;
            return v;
        }

        private void Update()
        {
            var round = RoundManager.Instance;
            if (round == null) return;
            var stage = FinaleDirector.Instance != null ? FinaleDirector.Instance.Stage : FinaleStage.Running;
            bool inFinale = stage != FinaleStage.Running;
            bool on = round.World.HasFlag(powerTaskId);
            bool lastMinute = !inFinale && round.RoundSeconds - round.GameTime <= 60f;
            bool tense = lastMinute || stage == FinaleStage.Vote || stage == FinaleStage.Accusation;

            float step = Time.deltaTime / Mathf.Max(0.01f, blendSeconds);
            vFinale.weight = Mathf.MoveTowards(vFinale.weight, inFinale ? 1f : 0f, step);
            vPowered.weight = Mathf.MoveTowards(vPowered.weight, on && !inFinale ? 1f : 0f, step);
            vBlackout.weight = Mathf.MoveTowards(vBlackout.weight, !on && !inFinale ? 1f : 0f, step);
            tensionWeight = Mathf.MoveTowards(tensionWeight, tense ? 1f : 0f, step);
            vTension.weight = tensionWeight;
        }
    }
}
