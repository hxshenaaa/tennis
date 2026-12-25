using System.Collections.Generic;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Visuals
{
    /// <summary>
    /// High-visibility neon tennis ball visual, dynamic trail colored by shot type,
    /// ground shadow ring, Incoming Bounce Depth Predictor Ring, clay IN/OUT marks,
    /// and hit starburst particle feedback.
    /// </summary>
    public class BallVisualController : MonoBehaviour
    {
        private GameObject _ballObj;
        private TrailRenderer _trail;
        private Transform _shadowObj;
        private GameObject _predictorObj;
        private Material _predictorMat;
        private GameObject _apexHaloObj;
        private Material _apexHaloMat;
        private float _hitStopTimer;
        private float _squashTimer;
        private Vector3 _heldVisualPos;
        private Vector3 _lastLaunchDir = Vector3.forward;
        private Material _stdMat;
        private Shader _unlitShader;
        private Material _softParticleMat;
        private readonly List<MarkEntry> _marks = new List<MarkEntry>();
        private readonly List<AceFxEntry> _aceFx = new List<AceFxEntry>();

        private struct MarkEntry
        {
            public GameObject go;
            public float life;
        }

        private struct AceFxEntry
        {
            public Transform outerRing;
            public Material outerMat;
            public Transform innerRing;
            public Material innerMat;
            public Transform pillar;
            public Material pillarMat;
            public float elapsed;
            public float duration;
        }

        private void Awake()
        {
            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            _unlitShader = Shader.Find("Sprites/Default") ?? std;
            _softParticleMat = new Material(_unlitShader)
            {
                mainTexture = ProceduralMeshFactory.CreateSoftParticleTexture(64),
                color = Color.white
            };

            _ballObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _ballObj.name = "TennisBallVisual";
            _ballObj.transform.SetParent(transform, false);
            _ballObj.transform.localScale = Vector3.one * (CourtConstants.BallRadius * 2f);
            Destroy(_ballObj.GetComponent<Collider>());

            _stdMat = new Material(std);
            _stdMat.color = new Color(0.95f, 1.0f, 0.22f);
            if (_stdMat.HasProperty("_EmissionColor"))
            {
                _stdMat.EnableKeyword("_EMISSION");
                _stdMat.SetColor("_EmissionColor", new Color(0.45f, 0.50f, 0.05f));
            }
            _ballObj.GetComponent<Renderer>().sharedMaterial = _stdMat;

            _trail = _ballObj.AddComponent<TrailRenderer>();
            _trail.time = 0.28f;
            _trail.startWidth = 0.22f;
            _trail.endWidth = 0.02f;
            _trail.material = new Material(_unlitShader);
            _trail.startColor = new Color(1f, 0.95f, 0.25f, 0.78f);
            _trail.endColor = new Color(1f, 0.95f, 0.25f, 0f);
            _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Ground shadow ring directly beneath the ball for 3D depth clarity.
            GameObject shadow = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shadow.name = "BallGroundShadow";
            shadow.transform.SetParent(transform, false);
            Destroy(shadow.GetComponent<Collider>());
            Material shMat = new Material(_unlitShader) { color = new Color(0f, 0f, 0f, 0.36f) };
            shadow.GetComponent<Renderer>().sharedMaterial = shMat;
            shadow.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _shadowObj = shadow.transform;

            // Incoming Bounce Depth Predictor Ring on the clay surface.
            _predictorObj = new GameObject("BounceDepthPredictor");
            _predictorObj.transform.SetParent(transform, false);
            var lr = _predictorObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 28;
            lr.positionCount = segs;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.42f, 0f, Mathf.Sin(a) * 0.42f));
            }
            lr.startWidth = 0.065f;
            lr.endWidth = 0.065f;
            _predictorMat = new Material(_unlitShader) { color = new Color(1f, 1f, 1f, 0.42f) };
            lr.material = _predictorMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _predictorObj.SetActive(false);

            // Serve apex sweet-spot golden halo around tossed ball.
            _apexHaloObj = new GameObject("ServeApexHalo");
            _apexHaloObj.transform.SetParent(transform, false);
            var hlr = _apexHaloObj.AddComponent<LineRenderer>();
            hlr.useWorldSpace = false;
            hlr.loop = true;
            const int hSegs = 32;
            hlr.positionCount = hSegs;
            for (int i = 0; i < hSegs; i++)
            {
                float a = (i / (float)hSegs) * Mathf.PI * 2f;
                hlr.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.28f, Mathf.Sin(a) * 0.28f, 0f));
            }
            hlr.startWidth = 0.055f;
            hlr.endWidth = 0.055f;
            _apexHaloMat = new Material(_unlitShader) { color = new Color(1f, 0.92f, 0.25f, 0.9f) };
            hlr.material = _apexHaloMat;
            hlr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _apexHaloObj.SetActive(false);
        }

        public void TriggerImpactJuice(Vector3 contactPos, Vector3 launchVel, HitQuality quality, ShotType type)
        {
            // Visual-only hit-stop & squash/stretch — NEVER modifies Time.timeScale so LAN clocks stay synced!
            _hitStopTimer = CourtConstants.VisualHitStopDuration;
            _heldVisualPos = contactPos;
            _squashTimer = 0.14f;
            _lastLaunchDir = launchVel.sqrMagnitude > 1e-4f ? launchVel.normalized : Vector3.forward;
        }

        public void SetServeApexGlow(bool visible, Vector3 ballPos, float apexMatch01)
        {
            if (_apexHaloObj == null) return;
            _apexHaloObj.SetActive(visible);
            if (!visible) return;

            _apexHaloObj.transform.position = ballPos;
            if (Camera.main != null) _apexHaloObj.transform.rotation = Camera.main.transform.rotation;

            bool sweet = apexMatch01 > 0.65f;
            float pulse = sweet ? (1.0f + 0.24f * Mathf.Sin(Time.unscaledTime * 24f)) : Mathf.Lerp(0.85f, 1.05f, Mathf.Clamp01(apexMatch01));
            _apexHaloObj.transform.localScale = Vector3.one * pulse;
            _apexHaloMat.color = sweet
                ? new Color(1.0f, 0.90f, 0.16f, 0.95f)
                : new Color(1.0f, 0.98f, 0.85f, Mathf.Lerp(0.28f, 0.62f, Mathf.Clamp01(apexMatch01)));
        }

        public void UpdateVisual(float dt, Vector3 worldPos, Vector3 velocity, bool isActive, ShotType shotType, float topspin)
        {
            float baseD = CourtConstants.BallRadius * 2f;

            if (_hitStopTimer > 0f)
            {
                _hitStopTimer -= dt;
                _ballObj.transform.position = _heldVisualPos;
            }
            else
            {
                _ballObj.transform.position = worldPos;
            }

            if (_squashTimer > 0f)
            {
                _squashTimer -= dt;
                float u = 1f - Mathf.Clamp01(_squashTimer / 0.14f);
                float spring = 1f - Mathf.Pow(1f - u, 2.5f);
                float sx = Mathf.Lerp(1.38f, 1.0f, spring);
                float sy = Mathf.Lerp(0.68f, 1.0f, spring);
                _ballObj.transform.localScale = new Vector3(sx * baseD, sy * baseD, sx * baseD);
                _ballObj.transform.rotation = Quaternion.FromToRotation(Vector3.up, _lastLaunchDir);
            }
            else if (isActive && velocity.magnitude > 20f)
            {
                _ballObj.transform.localScale = new Vector3(0.92f * baseD, 0.92f * baseD, 1.22f * baseD);
                _ballObj.transform.rotation = Quaternion.LookRotation(velocity.normalized);
            }
            else
            {
                _ballObj.transform.localScale = Vector3.one * baseD;
                _ballObj.transform.Rotate(Vector3.right, topspin * 720f * dt, Space.Self);
            }

            if (!isActive)
            {
                _trail.emitting = false;
            }
            else
            {
                _trail.emitting = true;
                Color trailCol = shotType == ShotType.Smash
                    ? new Color(1f, 0.38f, 0.12f, 0.9f)
                    : (shotType == ShotType.Slice
                        ? new Color(0.28f, 0.92f, 1f, 0.8f)
                        : (shotType == ShotType.Lob
                            ? new Color(0.85f, 0.55f, 1f, 0.8f)
                            : new Color(1f, 0.95f, 0.22f, 0.78f)));
                _trail.startColor = trailCol;
                _trail.endColor = new Color(trailCol.r, trailCol.g, trailCol.b, 0f);
            }

            float heightScale = Mathf.Lerp(1.0f, 0.48f, Mathf.Clamp01((worldPos.y - 0.13f) / 6f));
            _shadowObj.position = new Vector3(worldPos.x, 0.025f, worldPos.z);
            _shadowObj.localScale = new Vector3(0.42f * heightScale, 0.005f, 0.42f * heightScale);

            for (int i = _marks.Count - 1; i >= 0; i--)
            {
                var entry = _marks[i];
                entry.life -= dt;
                if (entry.life <= 0f)
                {
                    if (entry.go != null) Destroy(entry.go);
                    _marks.RemoveAt(i);
                }
                else
                {
                    _marks[i] = entry;
                }
            }

            // Animate expanding ACE shockwave rings & fading skyward golden light pillar.
            for (int i = _aceFx.Count - 1; i >= 0; i--)
            {
                var fx = _aceFx[i];
                fx.elapsed += dt;
                float t = Mathf.Clamp01(fx.elapsed / fx.duration);
                if (t >= 1f)
                {
                    if (fx.outerRing != null) Destroy(fx.outerRing.gameObject);
                    if (fx.innerRing != null) Destroy(fx.innerRing.gameObject);
                    if (fx.pillar != null) Destroy(fx.pillar.gameObject);
                    _aceFx.RemoveAt(i);
                    continue;
                }

                float easeOut = 1f - Mathf.Pow(1f - t, 3f);
                if (fx.outerRing != null)
                {
                    float s = Mathf.Lerp(0.35f, 3.85f, easeOut);
                    fx.outerRing.localScale = new Vector3(s, 1f, s);
                    fx.outerMat.color = new Color(1.0f, 0.85f, 0.16f, (1f - t) * 0.95f);
                }
                if (fx.innerRing != null)
                {
                    float tIn = Mathf.Clamp01(fx.elapsed / (fx.duration * 0.65f));
                    float sIn = Mathf.Lerp(0.25f, 2.55f, 1f - Mathf.Pow(1f - tIn, 2f));
                    fx.innerRing.localScale = new Vector3(sIn, 1f, sIn);
                    fx.innerMat.color = new Color(1.0f, 0.98f, 0.72f, (1f - tIn) * 0.95f);
                }
                if (fx.pillar != null)
                {
                    float rad = Mathf.Lerp(0.56f, 0.10f, easeOut);
                    fx.pillar.localScale = new Vector3(rad, 4.8f, rad);
                    fx.pillarMat.color = new Color(1.0f, 0.88f, 0.25f, (1f - t) * 0.42f);
                }
                _aceFx[i] = fx;
            }
        }

        public void SpawnAceCelebration(Vector3 landingPos)
        {
            Vector3 groundPt = new Vector3(landingPos.x, 0.04f, landingPos.z);

            // Outer expanding golden shockwave ring
            GameObject outerObj = BuildFlatRing("AceRingOuter", groundPt, 0.14f, new Color(1.0f, 0.85f, 0.16f, 0.95f), out Material outerMat);
            // Inner bright white-gold shockwave ring
            GameObject innerObj = BuildFlatRing("AceRingInner", groundPt + new Vector3(0f, 0.008f, 0f), 0.10f, new Color(1.0f, 0.98f, 0.72f, 0.95f), out Material innerMat);

            // Skyward golden light pillar
            GameObject pillarObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillarObj.name = "AceLightPillar";
            pillarObj.transform.SetParent(transform, false);
            pillarObj.transform.position = new Vector3(landingPos.x, 4.8f, landingPos.z);
            pillarObj.transform.localScale = new Vector3(0.56f, 4.8f, 0.56f);
            Destroy(pillarObj.GetComponent<Collider>());
            Material pillarMat = new Material(_unlitShader) { color = new Color(1.0f, 0.88f, 0.25f, 0.42f) };
            var pRend = pillarObj.GetComponent<Renderer>();
            pRend.sharedMaterial = pillarMat;
            pRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            _aceFx.Add(new AceFxEntry
            {
                outerRing = outerObj.transform,
                outerMat = outerMat,
                innerRing = innerObj.transform,
                innerMat = innerMat,
                pillar = pillarObj.transform,
                pillarMat = pillarMat,
                elapsed = 0f,
                duration = 1.25f
            });

            // Golden starburst & confetti spark fountain!
            GameObject fountain = new GameObject("AceSparkFountain");
            fountain.transform.SetParent(transform, false);
            fountain.transform.position = groundPt + new Vector3(0f, 0.10f, 0f);
            fountain.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var ps = fountain.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5.0f, 10.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.30f);
            main.gravityModifier = 0.55f;
            main.loop = false;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.96f, 0.48f),
                new Color(1.0f, 0.68f, 0.12f));

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 38) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.25f;

            var pr = ps.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = _softParticleMat;
            Destroy(fountain, 2.0f);
        }

        private GameObject BuildFlatRing(string name, Vector3 pos, float width, Color color, out Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 36;
            lr.positionCount = segs;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
            }
            lr.startWidth = width;
            lr.endWidth = width;
            mat = new Material(_unlitShader) { color = color };
            lr.material = mat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        public void SetPredictorVisible(bool visible, Vector3 landPos, bool predictedIn)
        {
            if (_predictorObj == null) return;
            _predictorObj.SetActive(visible);
            if (visible)
            {
                _predictorObj.transform.position = new Vector3(landPos.x, 0.022f, landPos.z);
                _predictorMat.color = predictedIn
                    ? new Color(1f, 0.95f, 0.45f, 0.55f)
                    : new Color(1f, 0.35f, 0.30f, 0.52f);
            }
        }

        public void SpawnBounceMark(Vector3 pos, bool isIn)
        {
            GameObject mark = new GameObject(isIn ? "BounceMark_IN" : "BounceMark_OUT");
            mark.transform.SetParent(transform, false);
            mark.transform.position = new Vector3(pos.x, 0.03f, pos.z);

            var lr = mark.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 24;
            lr.positionCount = segs;
            float r = isIn ? 0.24f : 0.34f;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
            lr.startWidth = isIn ? 0.07f : 0.11f;
            lr.endWidth = lr.startWidth;
            Color c = isIn ? new Color(0.20f, 1.0f, 0.35f, 0.92f) : new Color(1.0f, 0.22f, 0.18f, 0.96f);
            lr.material = new Material(_unlitShader) { color = c };
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            if (!isIn)
            {
                GameObject beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                beam.transform.SetParent(mark.transform, false);
                beam.transform.localPosition = new Vector3(0f, 0.75f, 0f);
                beam.transform.localScale = new Vector3(0.08f, 0.75f, 0.08f);
                Destroy(beam.GetComponent<Collider>());
                beam.GetComponent<Renderer>().sharedMaterial = new Material(_unlitShader) { color = new Color(1f, 0.25f, 0.20f, 0.42f) };
            }

            _marks.Add(new MarkEntry { go = mark, life = isIn ? 1.3f : 2.3f });

            // Realistic oval dark-terracotta clay ball scuff mark left in the loose brick surface!
            GameObject scuff = GameObject.CreatePrimitive(PrimitiveType.Quad);
            scuff.name = "ClayScuffMark";
            scuff.transform.SetParent(transform, false);
            scuff.transform.position = new Vector3(pos.x, 0.012f, pos.z);
            scuff.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            scuff.transform.localScale = new Vector3(0.24f, 0.38f, 1f);
            Destroy(scuff.GetComponent<Collider>());
            var scuffRend = scuff.GetComponent<Renderer>();
            scuffRend.sharedMaterial = new Material(_unlitShader)
            {
                mainTexture = ProceduralMeshFactory.CreateSoftParticleTexture(64),
                color = new Color(0.42f, 0.16f, 0.08f, 0.50f)
            };
            scuffRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _marks.Add(new MarkEntry { go = scuff, life = 5.5f });

            // Soft terracotta clay dust puff kicked up on bounce!
            SpawnClayDustPuff(new Vector3(pos.x, 0.08f, pos.z), 8, 2.2f, 0.34f);
        }

        private void SpawnClayDustPuff(Vector3 pos, short count, float speed, float size)
        {
            GameObject dust = new GameObject("ClayDustPuff");
            dust.transform.SetParent(transform, false);
            dust.transform.position = pos;

            var ps = dust.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.40f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.48f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.45f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.70f, size * 1.35f);
            main.gravityModifier = 0.12f;
            main.loop = false;
            main.startColor = new Color(0.90f, 0.56f, 0.36f, 0.48f);

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, count) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 52f;
            shape.radius = 0.12f;
            dust.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.40f, 0.5f), new GradientAlphaKey(0f, 1f) });
            colLife.color = grad;

            var pr = ps.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = _softParticleMat;
            Destroy(dust, 0.7f);
        }

        public void SpawnHitBurst(Vector3 pos, HitQuality quality, ShotType type)
        {
            Color col = type == ShotType.Slice
                ? new Color(0.32f, 0.95f, 1.0f)
                : (type == ShotType.Smash
                    ? new Color(1.0f, 0.42f, 0.14f)
                    : (type == ShotType.Lob
                        ? new Color(0.86f, 0.56f, 1.0f)
                        : new Color(1.0f, 0.92f, 0.22f)));

            // Bold Ace-Rally-style radial starburst spikes + expanding shock ring!
            GameObject star = new GameObject("ImpactStarburst");
            star.transform.SetParent(transform, false);
            star.transform.position = pos;
            if (Camera.main != null) star.transform.rotation = Camera.main.transform.rotation;

            Material starMat = new Material(_unlitShader) { color = Color.Lerp(col, Color.white, 0.35f) };
            int spikes = quality == HitQuality.Perfect || type == ShotType.Smash ? 8 : 6;
            float baseLen = quality == HitQuality.Perfect || type == ShotType.Smash ? 1.15f : 0.78f;
            for (int i = 0; i < spikes; i++)
            {
                float ang = (i / (float)spikes) * 360f;
                GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sp.transform.SetParent(star.transform, false);
                sp.transform.localRotation = Quaternion.Euler(0f, 0f, ang);
                sp.transform.localPosition = sp.transform.localRotation * new Vector3(baseLen * 0.42f, 0f, 0f);
                sp.transform.localScale = new Vector3(baseLen * 0.72f, 0.085f, 0.04f);
                Destroy(sp.GetComponent<Collider>());
                var r = sp.GetComponent<Renderer>();
                r.sharedMaterial = starMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            // Bright central flash disc
            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            core.transform.SetParent(star.transform, false);
            core.transform.localScale = Vector3.one * (baseLen * 0.38f);
            Destroy(core.GetComponent<Collider>());
            core.GetComponent<Renderer>().sharedMaterial = new Material(_unlitShader) { color = new Color(1f, 1f, 0.92f, 0.95f) };
            _marks.Add(new MarkEntry { go = star, life = 0.14f });

            // Crisp spark particle burst
            GameObject burst = new GameObject("HitBurst");
            burst.transform.SetParent(transform, false);
            burst.transform.position = pos;

            var ps = burst.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.25f;
            main.startLifetime = 0.22f;
            main.startSpeed = quality == HitQuality.Perfect || type == ShotType.Smash ? 7.2f : 4.5f;
            main.startSize = quality == HitQuality.Perfect || type == ShotType.Smash ? 0.20f : 0.13f;
            main.loop = false;
            main.startColor = col;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, quality == HitQuality.Perfect ? (short)16 : (short)10) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.16f;

            var pr = ps.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = _softParticleMat;
            Destroy(burst, 0.5f);
        }

        public void ClearMarks()
        {
            foreach (var m in _marks)
            {
                if (m.go != null) Destroy(m.go);
            }
            _marks.Clear();
        }
    }
}
