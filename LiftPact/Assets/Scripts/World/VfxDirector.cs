using UnityEngine;
using LiftPact.Agents.Promises;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// Small particle moments driven by world events: sparks when the fuse goes in, smoke when the generator starts, dust in
    /// the light, a burst when the player seals a pact, light spilling from the open elevator. Budgeted (at most a few
    /// dozen particles each). Visual only; off in experiments.
    /// </summary>
    public class VfxDirector : MonoBehaviour
    {
        [SerializeField] private Material spark, smoke, dust, star, spill;

        private ParticleSystem sparks, smokeFx, pactBurst;
        private GameObject spillQuad;
        private Transform cam;

        public void Configure(Material sparkMat, Material smokeMat, Material dustMat, Material starMat, Material spillMat)
        {
            spark = sparkMat;
            smoke = smokeMat;
            dust = dustMat;
            star = starMat;
            spill = spillMat;
        }

        private void Start()
        {
            var round = RoundManager.Instance;
            if (Experiment.IsActive || round == null || spark == null) { enabled = false; return; }
            cam = Camera.main != null ? Camera.main.transform : null;

            sparks = Burst("Vfx_Sparks", spark, 0.05f, 0.12f, 2.5f, 0.6f, 1.2f);
            smokeFx = Smoke();
            pactBurst = Burst("Vfx_Pact", star, 0.03f, 0.06f, 1.2f, 0.25f, 0f);
            foreach (var (pos, size) in new[]
            {
                (new Vector3(-3.5f, 1.6f, -1f), new Vector3(4f, 2.4f, 4f)), (new Vector3(3.5f, 1.6f, -1f), new Vector3(4f, 2.4f, 4f)),
                (new Vector3(11.5f, 1.5f, -3f), new Vector3(4f, 2.4f, 4f)), (new Vector3(-11f, 1.5f, 3f), new Vector3(4f, 2.4f, 4f)),
            })
                Dust(pos, size);

            spillQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(spillQuad.GetComponent<Collider>());
            spillQuad.name = "Vfx_ElevatorSpill";
            spillQuad.transform.SetParent(transform, false);
            spillQuad.transform.SetPositionAndRotation(new Vector3(0f, 0.02f, 4.9f), Quaternion.Euler(90f, 0f, 0f));
            spillQuad.transform.localScale = new Vector3(3.2f, 2.6f, 1f);
            spillQuad.GetComponent<Renderer>().sharedMaterial = spill;
            spillQuad.SetActive(false);

            round.Events.OnEvent += OnWorldEvent;
        }

        private void OnDestroy()
        {
            if (RoundManager.Instance != null) RoundManager.Instance.Events.OnEvent -= OnWorldEvent;
        }

        private void OnWorldEvent(WorldEvent e)
        {
            var reg = RoundManager.Instance.Registry;
            switch (e.type)
            {
                case WorldEventType.RepairCompleted when e.targetId == "install_fuse":
                    Play(sparks, reg.OperableEntry("install_fuse")?.position(), 40);
                    break;
                case WorldEventType.RepairCompleted when e.targetId == "restore_power":
                    var gen = reg.OperableEntry("restore_power")?.position();
                    if (gen != null)
                    {
                        smokeFx.transform.position = gen.Value + Vector3.up * 1.3f;
                        smokeFx.Play();
                    }
                    break;
                case WorldEventType.PromiseCreated when (e.actorId == CharacterIdentity.PlayerId || e.targetId == CharacterIdentity.PlayerId) && cam != null:
                    Play(pactBurst, cam.position + cam.forward * 1.1f, 24);
                    break;
                case WorldEventType.ElevatorOperational:
                    if (spillQuad != null) spillQuad.SetActive(true);
                    break;
            }
        }

        private static void Play(ParticleSystem ps, Vector3? at, int count)
        {
            if (ps == null || at == null) return;
            ps.transform.position = at.Value;
            ps.Emit(count);
        }

        private ParticleSystem Base(string name, Material m, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var emission = ps.emission;
            emission.enabled = false;
            return ps;
        }

        private ParticleSystem Burst(string name, Material m, float minSize, float maxSize, float speed, float life, float gravity)
        {
            var ps = Base(name, m, 64);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.6f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.gravityModifier = gravity;
            main.startColor = new Color(1f, 0.8f, 0.45f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.06f;
            return ps;
        }

        private ParticleSystem Smoke()
        {
            var ps = Base("Vfx_GeneratorSmoke", smoke, 40);
            var main = ps.main;
            main.duration = 8f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
            main.startColor = new Color(0.2f, 0.2f, 0.2f, 0.35f);
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 5f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.25f;
            return ps;
        }

        private void Dust(Vector3 pos, Vector3 size)
        {
            var ps = Base("Vfx_Dust", dust, 18);
            ps.transform.position = pos;
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 9f;
            main.startSpeed = 0.03f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
            main.startColor = new Color(1f, 0.92f, 0.78f, 0.35f);
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 2f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = size;
            ps.Play();
        }
    }
}
