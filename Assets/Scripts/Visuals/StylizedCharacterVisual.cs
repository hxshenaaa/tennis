using System.Collections.Generic;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Visuals
{
    /// <summary>
    /// 14-bone articulated stylized chibi tennis rig inspired by Ace Rally:
    /// sculpted athletic torso, pleated tennis skirt / shorts, rounded chibi head with
    /// catchlight eyes & bouncy ponytail, curved visor/cap brim, sculpted sneakers,
    /// TRUE hollow elliptical 3D racket with open V-throat & see-through string grid,
    /// dynamic swing arc ribbon TrailRenderer, and multi-phase athletic tennis animations.
    /// </summary>
    public class StylizedCharacterVisual : MonoBehaviour
    {
        // Articulated bone pivots
        private Transform _pelvis;
        private Transform _torso;
        private Transform _chest;
        private Transform _headPivot;
        private Transform _ponytailPivot;

        private Transform _lShoulder;
        private Transform _lElbow;
        private Transform _rShoulder;
        private Transform _rElbow;
        private Transform _rWrist;

        private Transform _lHip;
        private Transform _lKnee;
        private Transform _rHip;
        private Transform _rKnee;

        private TrailRenderer _swingTrail;
        private Renderer _reachRingRenderer;
        private Material _reachRingMat;

        // Animation state
        private float _animTime;
        private float _swingTimer;
        private float _swingDuration = 0.28f;
        private bool _swingForehand = true;
        private bool _swingServe;
        private ShotType _swingShotType = ShotType.Drive;
        private float _swingPower = 0.7f;
        private bool _hasPonytail;
        private Vector3 _ponytailVel;
        private float _footDustTimer;
        private float _slideDustTimer;
        private float _slideSkidTimer;
        private float _swingHitStopTimer;
        private Vector3 _prevVelocity;
        private Shader _dustShader;
        private Shader _unlitShader;
        private Material _softDustMat;
        private Texture2D _softSkidTex;
        private readonly List<SkidEntry> _skidMarks = new List<SkidEntry>();

        private struct SkidEntry
        {
            public GameObject go;
            public Material mat;
            public float elapsed;
            public float duration;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < _skidMarks.Count; i++)
            {
                if (_skidMarks[i].go != null) Destroy(_skidMarks[i].go);
            }
            _skidMarks.Clear();
        }

        public void TriggerVisualHitStop(float duration = CourtConstants.VisualHitStopDuration)
        {
            _swingHitStopTimer = Mathf.Max(_swingHitStopTimer, duration);
        }

        public void Build(Color shirtColor, Color skirtOrShortsColor, Color capColor, bool isLocalPlayer)
        {
            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            Shader unlit = Shader.Find("Sprites/Default") ?? std;
            _unlitShader = unlit;
            _dustShader = unlit;
            _softDustMat = new Material(unlit)
            {
                mainTexture = ProceduralMeshFactory.CreateSoftParticleTexture(64),
                color = Color.white
            };
            _softSkidTex = ProceduralMeshFactory.CreateSoftSkidTexture(32, 64);

            Color accentColor = isLocalPlayer ? new Color(0.98f, 0.85f, 0.20f) : new Color(1.0f, 0.92f, 0.55f);
            Color skinColor = isLocalPlayer ? new Color(1.0f, 0.85f, 0.72f) : new Color(0.96f, 0.79f, 0.64f);
            Color hairColor = isLocalPlayer ? new Color(0.45f, 0.27f, 0.16f) : new Color(0.18f, 0.16f, 0.22f);

            Material skinMat = MakeMat(std, skinColor, 0.16f);
            Material jerseyMat = MakeMat(std, Color.white, 0.20f);
            jerseyMat.mainTexture = ProceduralMeshFactory.CreateJerseyTexture(shirtColor, Color.white, accentColor);
            Material bottomMat = MakeMat(std, skirtOrShortsColor, 0.18f);
            Material capMat = MakeMat(std, capColor, 0.22f);
            Material brimMat = MakeMat(std, isLocalPlayer ? shirtColor : capColor, 0.25f);
            Material hairMat = MakeMat(std, hairColor, 0.28f);
            Material whiteMat = MakeMat(std, new Color(0.97f, 0.97f, 0.98f), 0.18f);
            Material shoeMat = MakeMat(std, shirtColor * 0.85f + Color.white * 0.15f, 0.35f);
            Material darkMat = MakeMat(std, new Color(0.12f, 0.13f, 0.18f), 0.55f);
            Material bandMat = MakeMat(std, accentColor, 0.20f);
            Material blushMat = MakeMat(unlit, new Color(1.0f, 0.52f, 0.52f, 0.45f), 0f);

            // Soft drop shadow
            GameObject shadow = CreatePrimitive(PrimitiveType.Cylinder, "DropShadow", transform, new Vector3(0f, 0.015f, 0f), new Vector3(1.18f, 0.005f, 1.18f), MakeMat(unlit, new Color(0f, 0f, 0f, 0.28f), 0f));
            shadow.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Player Reach Ring at feet (created on BOTH P0 and P1; toggled dynamically by local player ownership!)
            GameObject ringObj = new GameObject("ReachRing");
            ringObj.transform.SetParent(transform, false);
            ringObj.transform.localPosition = new Vector3(0f, 0.025f, 0f);
            var lr = ringObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 40;
            lr.positionCount = segs;
            float r = 1.08f;
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r));
            }
            lr.startWidth = 0.075f;
            lr.endWidth = 0.075f;
            _reachRingMat = MakeMat(unlit, new Color(1f, 1f, 1f, 0.24f), 0f);
            lr.material = _reachRingMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            _reachRingRenderer = lr;
            SetReachRingVisible(isLocalPlayer);

            // Shared smooth procedural meshes
            Mesh limbUpperMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.088f, -0.26f),
                new Vector2(0.095f, -0.14f),
                new Vector2(0.112f, 0.00f)
            }, 14);
            Mesh limbLowerMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.072f, -0.28f),
                new Vector2(0.082f, -0.14f),
                new Vector2(0.090f, 0.00f)
            }, 14);
            Mesh armMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.062f, -0.24f),
                new Vector2(0.072f, -0.10f),
                new Vector2(0.082f, 0.00f)
            }, 12);
            Mesh shoeMesh = ProceduralMeshFactory.CreateRoundedShoeMesh();

            // Pelvis (root vertical anchor ~0.68m above ground)
            _pelvis = CreatePivot("Pelvis", transform, new Vector3(0f, 0.68f, 0f));

            // Legs (2-bone articulated hips -> knees -> sculpted sneakers)
            BuildLeg("L", _pelvis, new Vector3(-0.14f, -0.02f, 0f), out _lHip, out _lKnee, limbUpperMesh, limbLowerMesh, shoeMesh, skinMat, whiteMat, shoeMat);
            BuildLeg("R", _pelvis, new Vector3(0.14f, -0.02f, 0f), out _rHip, out _rKnee, limbUpperMesh, limbLowerMesh, shoeMesh, skinMat, whiteMat, shoeMat);

            // Skirt (P0) or Athletic Shorts (P1)
            if (isLocalPlayer)
            {
                Mesh skirtMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
                {
                    new Vector2(0.36f, -0.18f),
                    new Vector2(0.30f, -0.06f),
                    new Vector2(0.24f, 0.08f)
                }, 24, true, true, 0.022f, 12);
                CreateMeshObj("PleatedSkirt", _pelvis, skirtMesh, bottomMat, new Vector3(0f, 0.04f, 0f));
                Mesh trimMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
                {
                    new Vector2(0.365f, -0.185f),
                    new Vector2(0.352f, -0.155f)
                }, 24, false, false, 0.022f, 12);
                CreateMeshObj("SkirtTrim", _pelvis, trimMesh, whiteMat, new Vector3(0f, 0.04f, 0f));
            }
            else
            {
                Mesh shortsMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
                {
                    new Vector2(0.27f, -0.14f),
                    new Vector2(0.26f, -0.02f),
                    new Vector2(0.24f, 0.10f)
                }, 20);
                CreateMeshObj("AthleticShorts", _pelvis, shortsMesh, bottomMat, new Vector3(0f, 0.04f, 0f));
            }

            // Torso & Chest (separate counter-rotation pivot for authentic tennis coil!)
            _torso = CreatePivot("Torso", _pelvis, new Vector3(0f, 0.10f, 0f));
            _chest = CreatePivot("Chest", _torso, new Vector3(0f, 0.18f, 0f));

            Mesh torsoMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.22f, -0.10f),
                new Vector2(0.20f, 0.06f),
                new Vector2(0.26f, 0.24f),
                new Vector2(0.24f, 0.34f),
                new Vector2(0.11f, 0.38f)
            }, 22);
            CreateMeshObj("JerseyTorso", _chest, torsoMesh, jerseyMat, new Vector3(0f, -0.06f, 0f));

            // Neck
            CreatePrimitive(PrimitiveType.Cylinder, "Neck", _chest, new Vector3(0f, 0.36f, 0f), new Vector3(0.16f, 0.07f, 0.16f), skinMat);

            // HeadPivot with charming stylized chibi proportions
            _headPivot = CreatePivot("HeadPivot", _chest, new Vector3(0f, 0.42f, 0f));
            Mesh headMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.11f, 0.00f),
                new Vector2(0.22f, 0.06f),
                new Vector2(0.27f, 0.20f),
                new Vector2(0.27f, 0.34f),
                new Vector2(0.22f, 0.44f),
                new Vector2(0.08f, 0.48f)
            }, 24);
            CreateMeshObj("Head", _headPivot, headMesh, skinMat, Vector3.zero);

            // Expressive eyes + white catchlights + blush cheeks
            for (int side = -1; side <= 1; side += 2)
            {
                CreatePrimitive(PrimitiveType.Sphere, side < 0 ? "EyeL" : "EyeR", _headPivot, new Vector3(side * 0.095f, 0.22f, 0.245f), new Vector3(0.056f, 0.072f, 0.036f), darkMat);
                CreatePrimitive(PrimitiveType.Sphere, "Catchlight", _headPivot, new Vector3(side * 0.095f + 0.015f, 0.24f, 0.262f), new Vector3(0.019f, 0.022f, 0.012f), whiteMat);
                CreatePrimitive(PrimitiveType.Sphere, "Blush", _headPivot, new Vector3(side * 0.155f, 0.17f, 0.22f), new Vector3(0.062f, 0.035f, 0.02f), blushMat);
            }

            // Hair, Cap & Curved Brim
            Mesh hairBackMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.24f, 0.12f),
                new Vector2(0.285f, 0.24f),
                new Vector2(0.275f, 0.36f),
                new Vector2(0.18f, 0.46f)
            }, 20);
            CreateMeshObj("Hair", _headPivot, hairBackMesh, hairMat, new Vector3(0f, 0.01f, -0.02f));

            Mesh capMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
            {
                new Vector2(0.285f, 0.00f),
                new Vector2(0.28f, 0.08f),
                new Vector2(0.23f, 0.17f),
                new Vector2(0.10f, 0.21f)
            }, 22, false, true);
            CreateMeshObj("CapCrown", _headPivot, capMesh, capMat, new Vector3(0f, 0.30f, -0.01f));

            Mesh brimMesh = ProceduralMeshFactory.CreateCurvedBrimMesh(0.36f, 0.24f, 0.045f);
            CreateMeshObj("CapBrim", _headPivot, brimMesh, brimMat, new Vector3(0f, 0.31f, 0.16f));

            // Bouncy Ponytail for P0 (looks iconic from behind-player broadcast camera!)
            _hasPonytail = isLocalPlayer;
            if (_hasPonytail)
            {
                _ponytailPivot = CreatePivot("PonytailPivot", _headPivot, new Vector3(0f, 0.28f, -0.26f));
                Mesh tailMesh = ProceduralMeshFactory.CreateLatheMesh(new[]
                {
                    new Vector2(0.035f, -0.34f),
                    new Vector2(0.092f, -0.20f),
                    new Vector2(0.085f, -0.06f),
                    new Vector2(0.048f, 0.00f)
                }, 14);
                CreateMeshObj("Ponytail", _ponytailPivot, tailMesh, hairMat, Vector3.zero, Quaternion.Euler(-28f, 0f, 0f));
                CreatePrimitive(PrimitiveType.Cylinder, "Scrunchie", _ponytailPivot, new Vector3(0f, 0.00f, 0.00f), new Vector3(0.11f, 0.035f, 0.11f), bandMat);
            }

            // Left balance arm (shoulder -> elbow -> forearm -> hand)
            _lShoulder = CreatePivot("L_Shoulder", _chest, new Vector3(-0.27f, 0.26f, 0f));
            CreatePrimitive(PrimitiveType.Sphere, "L_Sleeve", _lShoulder, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), jerseyMat);
            CreateMeshObj("L_UpperArm", _lShoulder, armMesh, skinMat, Vector3.zero);
            _lElbow = CreatePivot("L_Elbow", _lShoulder, new Vector3(0f, -0.24f, 0f));
            CreateMeshObj("L_Forearm", _lElbow, armMesh, skinMat, Vector3.zero);
            CreatePrimitive(PrimitiveType.Sphere, "L_Hand", _lElbow, new Vector3(0f, -0.25f, 0f), Vector3.one * 0.12f, skinMat);
            CreatePrimitive(PrimitiveType.Cylinder, "L_Wristband", _lElbow, new Vector3(0f, -0.18f, 0f), new Vector3(0.14f, 0.04f, 0.14f), bandMat);

            // Right racket arm (shoulder -> elbow -> forearm -> wrist -> hollow 3D racket!)
            _rShoulder = CreatePivot("R_Shoulder", _chest, new Vector3(0.27f, 0.26f, 0f));
            CreatePrimitive(PrimitiveType.Sphere, "R_Sleeve", _rShoulder, Vector3.zero, new Vector3(0.16f, 0.16f, 0.16f), jerseyMat);
            CreateMeshObj("R_UpperArm", _rShoulder, armMesh, skinMat, Vector3.zero);
            _rElbow = CreatePivot("R_Elbow", _rShoulder, new Vector3(0f, -0.24f, 0f));
            CreateMeshObj("R_Forearm", _rElbow, armMesh, skinMat, Vector3.zero);
            CreatePrimitive(PrimitiveType.Cylinder, "R_Wristband", _rElbow, new Vector3(0f, -0.18f, 0f), new Vector3(0.14f, 0.045f, 0.14f), bandMat);
            _rWrist = CreatePivot("R_Wrist", _rElbow, new Vector3(0f, -0.25f, 0f));
            CreatePrimitive(PrimitiveType.Sphere, "R_Hand", _rWrist, Vector3.zero, Vector3.one * 0.12f, skinMat);

            BuildProRacket(_rWrist, std, unlit, isLocalPlayer ? accentColor : new Color(1f, 0.42f, 0.28f));
        }

        private void BuildLeg(
            string prefix, Transform pelvis, Vector3 hipOffset,
            out Transform hip, out Transform knee,
            Mesh upperMesh, Mesh lowerMesh, Mesh shoeMesh,
            Material skin, Material sock, Material shoe)
        {
            hip = CreatePivot($"{prefix}_Hip", pelvis, hipOffset);
            CreateMeshObj($"{prefix}_Thigh", hip, upperMesh, skin, Vector3.zero);
            knee = CreatePivot($"{prefix}_Knee", hip, new Vector3(0f, -0.26f, 0f));
            CreateMeshObj($"{prefix}_Shin", knee, lowerMesh, skin, Vector3.zero);
            // Athletic mid-calf sock
            CreatePrimitive(PrimitiveType.Cylinder, $"{prefix}_Sock", knee, new Vector3(0f, -0.24f, 0f), new Vector3(0.15f, 0.09f, 0.15f), sock);
            CreateMeshObj($"{prefix}_Shoe", knee, shoeMesh, shoe, new Vector3(0f, -0.37f, 0.02f));
        }

        private void BuildProRacket(Transform wrist, Shader std, Shader unlit, Color accentColor)
        {
            // Slightly enlarged stylized scale (1.18x) so the hollow hoop & strings read crisply from broadcast view.
            Transform racket = CreatePivot("RacketMount", wrist, new Vector3(0f, -0.02f, 0.02f));
            racket.localRotation = Quaternion.Euler(72f, 0f, -8f);
            racket.localScale = Vector3.one * 1.18f;

            Material gripMat = MakeMat(std, Color.white, 0.15f);
            gripMat.mainTexture = ProceduralMeshFactory.CreateGripTexture(128, new Color(0.16f, 0.18f, 0.22f), new Color(0.08f, 0.09f, 0.11f));
            Material frameMat = MakeMat(std, new Color(0.14f, 0.16f, 0.20f), 0.72f);
            Material accentMat = MakeMat(std, accentColor, 0.55f);

            // Butt cap & wrapped grip
            CreatePrimitive(PrimitiveType.Cylinder, "ButtCap", racket, new Vector3(0f, 0.02f, 0f), new Vector3(0.072f, 0.018f, 0.062f), accentMat);
            CreatePrimitive(PrimitiveType.Cylinder, "Handle", racket, new Vector3(0f, 0.15f, 0f), new Vector3(0.056f, 0.13f, 0.048f), gripMat);

            // Open V-throat (two sleek angled struts leaving triangular cutout genuinely OPEN!)
            for (int side = -1; side <= 1; side += 2)
            {
                var strut = CreatePrimitive(PrimitiveType.Cylinder, side < 0 ? "ThroatL" : "ThroatR", racket, new Vector3(side * 0.075f, 0.36f, 0f), new Vector3(0.036f, 0.12f, 0.034f), frameMat);
                strut.transform.localRotation = Quaternion.Euler(0f, 0f, -side * 34f);
            }
            // Throat bridge bar
            CreatePrimitive(PrimitiveType.Cube, "ThroatBridge", racket, new Vector3(0f, 0.45f, 0f), new Vector3(0.20f, 0.028f, 0.034f), accentMat);

            // TRUE hollow elliptical tubular hoop!
            Mesh hoopMesh = ProceduralMeshFactory.CreateOvalTorusMesh(0.23f, 0.29f, 0.022f, 36, 10);
            CreateMeshObj("RacketHoop", racket, hoopMesh, frameMat, new Vector3(0f, 0.73f, 0f));

            // Bright bumper guard accents at 12, 3, and 9 o'clock
            CreatePrimitive(PrimitiveType.Cube, "HeadBumper", racket, new Vector3(0f, 1.02f, 0f), new Vector3(0.18f, 0.03f, 0.048f), accentMat);
            CreatePrimitive(PrimitiveType.Cube, "SideAccentL", racket, new Vector3(-0.228f, 0.73f, 0f), new Vector3(0.03f, 0.14f, 0.048f), accentMat);
            CreatePrimitive(PrimitiveType.Cube, "SideAccentR", racket, new Vector3(0.228f, 0.73f, 0f), new Vector3(0.03f, 0.14f, 0.048f), accentMat);

            // TRUE see-through cross-hatched string bed!
            Texture2D stringTex = ProceduralMeshFactory.CreateStringGridTexture(256, new Color(0.96f, 0.96f, 0.92f, 0.90f), new Color(accentColor.r, accentColor.g, accentColor.b, 0.85f));
            Material stringMat = new Material(unlit) { mainTexture = stringTex, color = Color.white };
            Mesh stringMesh = ProceduralMeshFactory.CreateOvalDiscMesh(0.218f, 0.278f, 32);
            GameObject strObj = CreateMeshObj("StringBed", racket, stringMesh, stringMat, new Vector3(0f, 0.73f, 0f));
            strObj.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Dynamic Swing Arc Ribbon attached to racket head tip (emits ONLY during active swings!)
            GameObject tip = new GameObject("RacketTip");
            tip.transform.SetParent(racket, false);
            tip.transform.localPosition = new Vector3(0f, 1.02f, 0f);
            _swingTrail = tip.AddComponent<TrailRenderer>();
            _swingTrail.time = 0.18f;
            _swingTrail.startWidth = 0.42f;
            _swingTrail.endWidth = 0.04f;
            _swingTrail.minVertexDistance = 0.06f;
            _swingTrail.material = new Material(unlit);
            _swingTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _swingTrail.emitting = false;
        }

        public void SetReachRingVisible(bool visible)
        {
            if (_reachRingRenderer != null)
            {
                _reachRingRenderer.gameObject.SetActive(visible);
            }
        }

        public void TriggerSwing(bool isForehand, bool isServe, ShotType shotType, float powerNorm)
        {
            _swingForehand = isForehand;
            _swingServe = isServe;
            _swingShotType = shotType;
            _swingPower = Mathf.Clamp(powerNorm, 0.35f, 1.25f);
            _swingDuration = isServe ? 0.36f : (shotType == ShotType.Smash ? 0.30f : 0.26f);
            _swingTimer = _swingDuration;

            if (_swingTrail != null)
            {
                Color c;
                if (shotType == ShotType.Smash) c = new Color(1.0f, 0.42f, 0.14f, 0.90f);
                else if (shotType == ShotType.Slice) c = new Color(0.26f, 0.94f, 1.0f, 0.85f);
                else if (shotType == ShotType.Lob) c = new Color(0.84f, 0.56f, 1.0f, 0.85f);
                else c = new Color(1.0f, 0.90f, 0.28f, 0.88f);
                _swingTrail.startColor = c;
                _swingTrail.endColor = new Color(c.r, c.g, c.b, 0f);
                _swingTrail.Clear();
            }
        }

        // Backwards-compatible minimal overload
        public void SetWorldPose(
            Vector3 worldPos,
            float forwardZSign,
            Vector3 velocity,
            bool isCharging,
            bool ballHittable,
            bool isCelebrating)
        {
            SetWorldPose(worldPos, forwardZSign, velocity, worldPos + new Vector3(0f, 1.2f, forwardZSign * 8f), false, isCharging, false, true, ShotType.Drive, isCharging ? 0.6f : 0f, ballHittable, isCelebrating);
        }

        public void SetWorldPose(
            Vector3 worldPos,
            float forwardZSign,
            Vector3 velocity,
            Vector3 ballPos,
            bool ballActive,
            bool isCharging,
            bool isServingToss,
            bool preferForehand,
            ShotType chargeShotType,
            float chargePowerNorm,
            bool ballHittable,
            bool isCelebrating,
            bool isSliding = false)
        {
            transform.position = worldPos;
            float baseYaw = forwardZSign >= 0f ? 0f : 180f;
            transform.rotation = Quaternion.Euler(0f, baseYaw, 0f);

            if (_pelvis == null) return;

            float dt = Time.deltaTime;
            UpdateSkidMarks(dt);
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            _animTime += dt * (speed > 0.35f ? 12.2f : 3.6f);

            float lateralV = velocity.x * forwardZSign;
            float forwardV = velocity.z * forwardZSign;
            float moveLeanFwd = Mathf.Clamp(forwardV * 1.9f, -10f, 15f);
            float moveLeanSide = Mathf.Clamp(-lateralV * 1.8f, -14f, 14f);

            if (isCelebrating)
            {
                float hop = Mathf.Abs(Mathf.Sin(_animTime * 1.9f)) * 0.44f;
                _pelvis.localPosition = new Vector3(0f, 0.68f + hop, 0f);
                _pelvis.localRotation = Quaternion.Euler(-4f, Mathf.Sin(_animTime) * 16f, 0f);
                _chest.localRotation = Quaternion.Euler(-10f, 0f, 0f);
                _rShoulder.localRotation = Quaternion.Euler(-158f, 0f, 18f);
                _rElbow.localRotation = Quaternion.Euler(-16f, 0f, 0f);
                _rWrist.localRotation = Quaternion.identity;
                _lShoulder.localRotation = Quaternion.Euler(-148f, 0f, -18f);
                _lElbow.localRotation = Quaternion.Euler(-18f, 0f, 0f);
                SetLegPose(_lHip, _lKnee, -18f, 28f);
                SetLegPose(_rHip, _rKnee, -18f, 28f);
                UpdateSwingTrail(false);
                UpdatePonytail(dt, velocity, forwardZSign);
            if (!isSliding)
            {
                UpdateFootClayDust(dt, worldPos, velocity, speed);
            }
            _prevVelocity = velocity;
                return;
            }

            // Base locomotion pose (clay slide lunge vs 2-bone athletic stride vs split-step ready stance)
            if (isSliding)
            {
                float slideSign = lateralV >= -0.05f ? 1f : -1f;
                _pelvis.localPosition = new Vector3(0f, 0.44f, 0f);
                _pelvis.localRotation = Quaternion.Euler(14f, slideSign * 16f, -slideSign * 22f);
                _torso.localRotation = Quaternion.identity;
                _chest.localRotation = Quaternion.Euler(10f, -slideSign * 14f, slideSign * 10f);

                // Outer braking leg extended straight; inner leg knee bent 65 degrees!
                if (slideSign >= 0f)
                {
                    _rHip.localRotation = Quaternion.Euler(-38f, 0f, 24f);
                    _rKnee.localRotation = Quaternion.Euler(10f, 0f, 0f);
                    _lHip.localRotation = Quaternion.Euler(-44f, 0f, -18f);
                    _lKnee.localRotation = Quaternion.Euler(65f, 0f, 0f);
                }
                else
                {
                    _lHip.localRotation = Quaternion.Euler(-38f, 0f, -24f);
                    _lKnee.localRotation = Quaternion.Euler(10f, 0f, 0f);
                    _rHip.localRotation = Quaternion.Euler(-44f, 0f, 18f);
                    _rKnee.localRotation = Quaternion.Euler(65f, 0f, 0f);
                }

                // Counter-balance left arm + stretched racket arm for dramatic clay save!
                _lShoulder.localRotation = Quaternion.Euler(-24f, -slideSign * 28f, -52f);
                _lElbow.localRotation = Quaternion.Euler(-18f, 0f, 0f);
                _rShoulder.localRotation = Quaternion.Euler(-46f, slideSign * 42f, 44f);
                _rElbow.localRotation = Quaternion.Euler(-18f, 0f, 0f);
                _rWrist.localRotation = Quaternion.Euler(-16f, 0f, 0f);

                UpdateSlideClayEffects(dt, worldPos, velocity);
            }
            else if (speed > 0.35f)
            {
                float stride = Mathf.Sin(_animTime);
                float bob = Mathf.Abs(Mathf.Cos(_animTime)) * 0.11f;
                _pelvis.localPosition = new Vector3(0f, 0.66f + bob, 0f);
                _pelvis.localRotation = Quaternion.Euler(moveLeanFwd, 0f, moveLeanSide);
                _torso.localRotation = Quaternion.identity;
                _chest.localRotation = Quaternion.Euler(6f, -stride * 10f, 0f);

                float lHipAngle = -stride * 38f;
                float rHipAngle = stride * 38f;
                SetLegPose(_lHip, _lKnee, lHipAngle, Mathf.Max(8f, (stride > 0f ? stride * 52f : 12f)));
                SetLegPose(_rHip, _rKnee, rHipAngle, Mathf.Max(8f, (stride < 0f ? -stride * 52f : 12f)));

                // Natural running arm posture while carrying racket ready
                _lShoulder.localRotation = Quaternion.Euler(stride * 28f - 18f, 0f, -18f);
                _lElbow.localRotation = Quaternion.Euler(-48f, 0f, 0f);
                _rShoulder.localRotation = Quaternion.Euler(-stride * 14f - 26f, -14f, 18f);
                _rElbow.localRotation = Quaternion.Euler(-42f, 0f, 0f);
                _rWrist.localRotation = Quaternion.Euler(-10f, 0f, 0f);
            }
            else
            {
                // Athletic ready stance: wide knees, forward crouch, split-step bounce!
                float bounce = Mathf.Sin(_animTime) * 0.025f;
                _pelvis.localPosition = new Vector3(0f, 0.61f + bounce, 0f);
                _pelvis.localRotation = Quaternion.Euler(10f, 0f, 0f);
                _torso.localRotation = Quaternion.identity;
                _chest.localRotation = Quaternion.Euler(8f, 0f, 0f);

                SetLegPose(_lHip, _lKnee, -22f, 36f);
                SetLegPose(_rHip, _rKnee, -22f, 36f);

                // Both hands holding racket alertly in front of chest
                _rShoulder.localRotation = Quaternion.Euler(-38f, -24f, 16f);
                _rElbow.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                _rWrist.localRotation = Quaternion.Euler(-12f, 0f, 0f);
                _lShoulder.localRotation = Quaternion.Euler(-46f, 32f, -14f);
                _lElbow.localRotation = Quaternion.Euler(-54f, 0f, 0f);
            }

            // Override upper body & jump during active swing or coiled backswing charge!
            if (_swingTimer > 0f)
            {
                if (_swingHitStopTimer > 0f)
                {
                    _swingHitStopTimer -= dt;
                }
                else
                {
                    _swingTimer -= dt;
                }
                float p = 1f - Mathf.Clamp01(_swingTimer / _swingDuration);
                float whip = 1f - Mathf.Pow(1f - p, 3f); // Fast cubic whip acceleration through impact!
                UpdateSwingTrail(_swingTimer > 0.02f);

                if (_swingServe || _swingShotType == ShotType.Smash)
                {
                    // Jump & explosive overhead pronation snap!
                    float jump = Mathf.Sin(p * Mathf.PI) * 0.42f;
                    _pelvis.localPosition += new Vector3(0f, jump, 0f);
                    _chest.localRotation = Quaternion.Euler(Mathf.Lerp(-24f, 22f, whip), Mathf.Lerp(26f, -32f, whip), 0f);
                    _rShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-172f, -18f, whip), Mathf.Lerp(25f, -38f, whip), 12f);
                    _rElbow.localRotation = Quaternion.Euler(Mathf.Lerp(-35f, -10f, whip), 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(Mathf.Lerp(-20f, 38f, whip), 0f, 0f);
                    _lShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-145f, 18f, whip), 0f, -18f);
                    _lElbow.localRotation = Quaternion.Euler(-28f, 0f, 0f);
                }
                else if (_swingShotType == ShotType.Slice)
                {
                    // High-to-low carving slash!
                    float side = _swingForehand ? 1f : -1f;
                    _chest.localRotation = Quaternion.Euler(10f, Mathf.Lerp(side * 42f, -side * 28f, whip), 0f);
                    _rShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-108f, -14f, whip), Mathf.Lerp(side * 68f, -side * 38f, whip), side * 32f);
                    _rElbow.localRotation = Quaternion.Euler(Mathf.Lerp(-45f, -8f, whip), 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(-24f, 0f, side * 18f);
                    _lShoulder.localRotation = Quaternion.Euler(-15f, -side * 25f, -24f);
                }
                else if (_swingForehand)
                {
                    // Windshield-wiper forehand drive!
                    _chest.localRotation = Quaternion.Euler(6f, Mathf.Lerp(54f, -52f, whip), 0f);
                    _rShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-18f, -92f, whip), Mathf.Lerp(78f, -88f, whip), Mathf.Lerp(32f, 22f, whip));
                    _rElbow.localRotation = Quaternion.Euler(Mathf.Lerp(-32f, -58f, whip), 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(Mathf.Lerp(-12f, 26f, whip), 0f, -15f * whip);
                    _lShoulder.localRotation = Quaternion.Euler(-38f, -45f, -28f);
                    _lElbow.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                }
                else
                {
                    // Sweeping backhand drive finishing high across right!
                    _chest.localRotation = Quaternion.Euler(6f, Mathf.Lerp(-58f, 48f, whip), 0f);
                    _rShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-18f, -96f, whip), Mathf.Lerp(-82f, 76f, whip), -28f);
                    _rElbow.localRotation = Quaternion.Euler(Mathf.Lerp(-36f, -22f, whip), 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(-12f, 0f, 18f * whip);
                    _lShoulder.localRotation = Quaternion.Euler(Mathf.Lerp(-42f, 22f, whip), 30f, -24f);
                }
            }
            else if (isCharging)
            {
                UpdateSwingTrail(false);
                float tremor = chargePowerNorm > 0.85f ? Mathf.Sin(Time.time * 48f) * 3.5f : 0f;

                if (isServingToss)
                {
                    // Classic Tennis Serve Trophy Pose!
                    _pelvis.localPosition = new Vector3(0f, 0.57f, 0f);
                    SetLegPose(_lHip, _lKnee, -28f, 48f);
                    SetLegPose(_rHip, _rKnee, -22f, 42f);
                    _chest.localRotation = Quaternion.Euler(-20f, 34f, -8f);
                    _lShoulder.localRotation = Quaternion.Euler(-168f, 8f, -10f);
                    _lElbow.localRotation = Quaternion.Euler(-6f, 0f, 0f);
                    _rShoulder.localRotation = Quaternion.Euler(-125f + tremor, 52f, 34f);
                    _rElbow.localRotation = Quaternion.Euler(-98f, 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(-24f, 0f, 0f);
                }
                else if (preferForehand)
                {
                    // Deep coiled forehand backswing pointing non-racket hand at ball!
                    _pelvis.localPosition = new Vector3(0f, 0.58f, 0f);
                    SetLegPose(_lHip, _lKnee, -26f, 42f);
                    SetLegPose(_rHip, _rKnee, -24f, 44f);
                    _chest.localRotation = Quaternion.Euler(10f, 52f + tremor, 0f);
                    _rShoulder.localRotation = Quaternion.Euler(-24f + tremor, 76f, 26f);
                    _rElbow.localRotation = Quaternion.Euler(-48f, 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(-22f, 0f, 0f);
                    _lShoulder.localRotation = Quaternion.Euler(-74f, 28f, -20f);
                    _lElbow.localRotation = Quaternion.Euler(-16f, 0f, 0f);
                }
                else
                {
                    // Coiled backhand shoulder turn!
                    _pelvis.localPosition = new Vector3(0f, 0.58f, 0f);
                    SetLegPose(_lHip, _lKnee, -26f, 42f);
                    SetLegPose(_rHip, _rKnee, -24f, 44f);
                    _chest.localRotation = Quaternion.Euler(10f, -58f + tremor, 0f);
                    _rShoulder.localRotation = Quaternion.Euler(-30f + tremor, -76f, -22f);
                    _rElbow.localRotation = Quaternion.Euler(-44f, 0f, 0f);
                    _rWrist.localRotation = Quaternion.Euler(-16f, 0f, 0f);
                    _lShoulder.localRotation = Quaternion.Euler(-52f, 48f, -12f);
                    _lElbow.localRotation = Quaternion.Euler(-48f, 0f, 0f);
                }
            }
            else
            {
                UpdateSwingTrail(false);
            }

            // Subtle head tracking toward live ball
            if (_headPivot != null)
            {
                if (ballActive)
                {
                    Vector3 toBall = ballPos - (worldPos + new Vector3(0f, 1.45f, 0f));
                    float relYaw = Mathf.Atan2(toBall.x * forwardZSign, toBall.z * forwardZSign) * Mathf.Rad2Deg;
                    relYaw = Mathf.Clamp(relYaw, -40f, 40f);
                    float relPitch = Mathf.Clamp(-Mathf.Atan2(toBall.y, new Vector2(toBall.x, toBall.z).magnitude + 0.5f) * Mathf.Rad2Deg, -24f, 16f);
                    _headPivot.localRotation = Quaternion.Lerp(_headPivot.localRotation, Quaternion.Euler(relPitch, relYaw * 0.45f, 0f), 1f - Mathf.Exp(-10f * dt));
                }
                else
                {
                    _headPivot.localRotation = Quaternion.Lerp(_headPivot.localRotation, Quaternion.identity, 1f - Mathf.Exp(-8f * dt));
                }
            }

            UpdatePonytail(dt, velocity, forwardZSign);
            if (!isSliding)
            {
                UpdateFootClayDust(dt, worldPos, velocity, speed);
            }
            _prevVelocity = velocity;

            // Reach ring highlight
            if (_reachRingMat != null)
            {
                Color target = ballHittable
                    ? new Color(0.28f, 1.0f, 0.45f, 0.88f)
                    : (isCharging ? new Color(1.0f, 0.82f, 0.22f, 0.58f) : new Color(1f, 1f, 1f, 0.22f));
                _reachRingMat.color = Color.Lerp(_reachRingMat.color, target, 1f - Mathf.Exp(-14f * dt));
                float scale = ballHittable ? 1.12f : 1.0f;
                _reachRingRenderer.transform.localScale = Vector3.Lerp(_reachRingRenderer.transform.localScale, Vector3.one * scale, 1f - Mathf.Exp(-12f * dt));
            }
        }

        private void UpdateSwingTrail(bool emit)
        {
            if (_swingTrail != null) _swingTrail.emitting = emit;
        }

        private void UpdatePonytail(float dt, Vector3 velocity, float forwardZSign)
        {
            if (!_hasPonytail || _ponytailPivot == null) return;
            float spd = velocity.magnitude;
            float swingLag = Mathf.Clamp(spd * 4.2f, 0f, 36f) + Mathf.Sin(_animTime * 1.4f) * (spd > 0.35f ? 14f : 4f);
            float sideLag = Mathf.Clamp(velocity.x * forwardZSign * 4.5f, -26f, 26f);
            Quaternion target = Quaternion.Euler(swingLag, 0f, sideLag);
            _ponytailPivot.localRotation = Quaternion.Lerp(_ponytailPivot.localRotation, target, 1f - Mathf.Exp(-12f * dt));
        }

        private void UpdateFootClayDust(float dt, Vector3 worldPos, Vector3 velocity, float speed)
        {
            if (_footDustTimer > 0f) _footDustTimer -= dt;
            if (speed < 4.2f || _footDustTimer > 0f) return;

            bool sharpCut = _prevVelocity.sqrMagnitude > 4f && Vector3.Dot(_prevVelocity.normalized, velocity.normalized) < 0.82f;
            _footDustTimer = sharpCut ? 0.08f : 0.16f;

            var dust = new GameObject("FootClayDust");
            dust.transform.position = new Vector3(worldPos.x, 0.06f, worldPos.z);
            dust.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = dust.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.30f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.36f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, sharpCut ? 2.2f : 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, sharpCut ? 0.28f : 0.22f);
            main.loop = false;
            main.startColor = new Color(0.84f, 0.46f, 0.28f, 0.48f);

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, sharpCut ? (short)6 : (short)3) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.22f;

            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.45f, 0.45f), new GradientAlphaKey(0f, 1f) });
            colLife.color = grad;

            var pr = ps.GetComponent<ParticleSystemRenderer>();
            if (_softDustMat != null) pr.sharedMaterial = _softDustMat;
            Destroy(dust, 0.55f);
        }

        private void UpdateSlideClayEffects(float dt, Vector3 worldPos, Vector3 velocity)
        {
            _slideDustTimer -= dt;
            if (_slideDustTimer <= 0f)
            {
                _slideDustTimer = 0.05f;
                var dust = new GameObject("SlideClayPlume");
                dust.transform.position = new Vector3(worldPos.x, 0.12f, worldPos.z);
                dust.transform.rotation = Quaternion.Euler(-78f, 0f, 0f);
                var ps = dust.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.duration = 0.35f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.54f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 3.6f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
                main.loop = false;
                main.startColor = new Color(0.90f, 0.58f, 0.38f, 0.52f);

                var emission = ps.emission;
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Random.Range(6, 9)) });

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Circle;
                shape.radius = 0.30f;

                var sizeLife = ps.sizeOverLifetime;
                sizeLife.enabled = true;
                sizeLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.65f, 1f, 1.55f));

                var colLife = ps.colorOverLifetime;
                colLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.45f, 0.50f), new GradientAlphaKey(0f, 1f) });
                colLife.color = grad;

                var pr = ps.GetComponent<ParticleSystemRenderer>();
                if (_softDustMat != null) pr.sharedMaterial = _softDustMat;
                Destroy(dust, 0.72f);
            }

            _slideSkidTimer -= dt;
            if (_slideSkidTimer <= 0f)
            {
                _slideSkidTimer = 0.038f;
                Vector3 dirXZ = new Vector3(velocity.x, 0f, velocity.z);
                float yaw = dirXZ.sqrMagnitude > 0.01f ? Mathf.Atan2(dirXZ.x, dirXZ.z) * Mathf.Rad2Deg : 0f;
                GameObject skid = GameObject.CreatePrimitive(PrimitiveType.Quad);
                skid.name = "ClaySlideSkid";
                skid.transform.position = new Vector3(worldPos.x, 0.011f, worldPos.z);
                skid.transform.rotation = Quaternion.Euler(90f, yaw, 0f);
                skid.transform.localScale = new Vector3(0.32f, 0.72f, 1f);
                Destroy(skid.GetComponent<Collider>());
                var mat = new Material(_unlitShader ?? Shader.Find("Sprites/Default"))
                {
                    mainTexture = _softSkidTex,
                    color = new Color(0.40f, 0.14f, 0.06f, 0.54f)
                };
                var r = skid.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                _skidMarks.Add(new SkidEntry { go = skid, mat = mat, elapsed = 0f, duration = 4.5f });
            }
        }

        private void UpdateSkidMarks(float dt)
        {
            for (int i = _skidMarks.Count - 1; i >= 0; i--)
            {
                var entry = _skidMarks[i];
                entry.elapsed += dt;
                if (entry.elapsed >= entry.duration || entry.go == null)
                {
                    if (entry.go != null) Destroy(entry.go);
                    _skidMarks.RemoveAt(i);
                    continue;
                }
                float fade = 1f - Mathf.Clamp01(entry.elapsed / entry.duration);
                if (entry.mat != null)
                {
                    entry.mat.color = new Color(0.38f, 0.14f, 0.06f, 0.48f * fade);
                }
                _skidMarks[i] = entry;
            }
        }

        private static void SetLegPose(Transform hip, Transform knee, float hipPitch, float kneeFlex)
        {
            hip.localRotation = Quaternion.Euler(hipPitch, 0f, 0f);
            knee.localRotation = Quaternion.Euler(kneeFlex, 0f, 0f);
        }

        private static Transform CreatePivot(string name, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        private static GameObject CreateMeshObj(string name, Transform parent, Mesh mesh, Material mat, Vector3 pos, Quaternion? rot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            return go;
        }

        private static Material MakeMat(Shader shader, Color col, float smoothness)
        {
            var m = new Material(shader) { color = col };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            return m;
        }
    }
}
