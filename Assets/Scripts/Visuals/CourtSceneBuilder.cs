using System.Collections.Generic;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Visuals
{
    /// <summary>
    /// Sunset coastal resort clay stadium inspired by Ace Rally:
    /// warm sunset sky gradient & clouds, shimmering ocean with sun reflection path,
    /// double-layer mountain ridges, white promenade rail & flowering hedges, grounded
    /// rotating Ferris wheel with A-frame legs, curved leaning palm trees, covered
    /// two-tier bleachers with 24 real seated chibi spectators (animated head tracking & cheering!),
    /// catenary-dipped net, umpire high-chair, slatted benches/towels, rounded coolers,
    /// warm key + cool twilight fill lighting, and Scheme-A 3D ground aim line.
    /// </summary>
    public class CourtSceneBuilder : MonoBehaviour
    {
        private struct SpectatorRig
        {
            public Transform root;
            public Transform head;
            public Transform leftArm;
            public Transform rightArm;
            public float baseY;
            public float phaseOffset;
            public float facingYaw;
        }

        private GameObject _serviceBoxHighlight;
        private Material _serviceBoxMat;
        private Transform _ferrisWheelPivot;

        private LineRenderer _aimRay;
        private Material _aimRayMat;
        private GameObject _aimCursor;
        private Material _aimCursorMat;

        private readonly List<SpectatorRig> _spectators = new List<SpectatorRig>();
        private float _crowdCheerTimer;
        private float _crowdTime;

        private Shader _stdShader;
        private Shader _unlitShader;

        public void BuildCourt()
        {
            _stdShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            _unlitShader = Shader.Find("Sprites/Default") ?? _stdShader;

            SetupLighting();
            BuildFloorAndLines();
            BuildNet();
            BuildWallsAndProps();
            BuildCoveredBleachersAndCrowd();
            BuildSunsetCoastalBackdrop();
            BuildServiceBoxHighlight();
            BuildAimVisuals();
        }

        private void Update()
        {
            if (_ferrisWheelPivot != null)
            {
                _ferrisWheelPivot.Rotate(0f, 0f, 5.8f * Time.deltaTime, Space.Self);
            }
        }

        public void TriggerCrowdCheer(float duration = 2.0f)
        {
            _crowdCheerTimer = Mathf.Max(_crowdCheerTimer, duration);
        }

        public void UpdateCrowd(float dt, Vector3 ballPos, bool ballActive)
        {
            _crowdTime += dt;
            bool cheering = _crowdCheerTimer > 0f;
            if (cheering) _crowdCheerTimer -= dt;

            for (int i = 0; i < _spectators.Count; i++)
            {
                var sp = _spectators[i];
                if (sp.root == null) continue;

                float phase = _crowdTime * (cheering ? 12f : 2.8f) + sp.phaseOffset;
                float hop = cheering ? Mathf.Abs(Mathf.Sin(phase)) * 0.22f : Mathf.Sin(phase) * 0.02f;
                Vector3 rp = sp.root.localPosition;
                rp.y = sp.baseY + hop;
                sp.root.localPosition = rp;

                // Subtle head turn following the live ball across the net
                if (sp.head != null)
                {
                    if (ballActive)
                    {
                        Vector3 toBall = ballPos - sp.root.position;
                        float worldYaw = Mathf.Atan2(toBall.x, toBall.z) * Mathf.Rad2Deg;
                        float rel = Mathf.Clamp(Mathf.DeltaAngle(sp.facingYaw, worldYaw), -36f, 36f);
                        sp.head.localRotation = Quaternion.Lerp(sp.head.localRotation, Quaternion.Euler(0f, rel, 0f), 1f - Mathf.Exp(-7f * dt));
                    }
                    else
                    {
                        sp.head.localRotation = Quaternion.Lerp(sp.head.localRotation, Quaternion.identity, 1f - Mathf.Exp(-5f * dt));
                    }
                }

                // Wave arms excitedly when cheering!
                if (sp.leftArm != null && sp.rightArm != null)
                {
                    if (cheering)
                    {
                        float wave = Mathf.Sin(phase * 1.4f) * 20f;
                        sp.leftArm.localRotation = Quaternion.Euler(-152f + wave, 0f, -18f);
                        sp.rightArm.localRotation = Quaternion.Euler(-152f - wave, 0f, 18f);
                    }
                    else
                    {
                        sp.leftArm.localRotation = Quaternion.Lerp(sp.leftArm.localRotation, Quaternion.Euler(-22f, 0f, -10f), 1f - Mathf.Exp(-8f * dt));
                        sp.rightArm.localRotation = Quaternion.Lerp(sp.rightArm.localRotation, Quaternion.Euler(-22f, 0f, 10f), 1f - Mathf.Exp(-8f * dt));
                    }
                }
            }
        }

        public void SetTargetServiceBox(bool visible, int receiverSideSign, bool isDeuceSide, int serverIndex)
        {
            if (_serviceBoxHighlight == null) return;
            _serviceBoxHighlight.SetActive(visible);
            if (!visible) return;

            float fwdSign = serverIndex == 0 ? 1f : -1f;
            float targetBoxSideX = (isDeuceSide ? -1f : 1f) * fwdSign;
            float centerX = targetBoxSideX * (CourtConstants.SinglesHalfWidth * 0.5f);
            float centerZ = receiverSideSign * (CourtConstants.ServiceLineZ * 0.5f);

            _serviceBoxHighlight.transform.position = new Vector3(centerX, 0.009f, centerZ);
            _serviceBoxHighlight.transform.localScale = new Vector3(
                CourtConstants.SinglesHalfWidth - 0.08f,
                1f,
                CourtConstants.ServiceLineZ - 0.08f);
        }

        public void SetAimVisualVisible(bool visible, Vector3 playerOrigin, Vector3 groundTarget, float chargePower, ShotType shotType)
        {
            if (_aimRay == null || _aimCursor == null) return;
            _aimRay.gameObject.SetActive(visible);
            _aimCursor.SetActive(visible);
            if (!visible) return;

            Color c;
            if (chargePower <= 0.01f)
                c = new Color(1f, 1f, 1f, 0.34f);
            else if (chargePower < 0.25f)
                c = new Color(0.45f, 0.80f, 1f, 0.72f);
            else if (chargePower < 0.65f)
                c = new Color(0.28f, 1f, 0.45f, 0.86f);
            else if (chargePower < CourtConstants.ChargeOverchargeThreshold)
                c = new Color(1f, 0.82f, 0.16f, 0.92f);
            else
                c = new Color(1f, 0.20f, 0.18f, 0.65f + 0.35f * Mathf.Sin(Time.time * 22f));

            if (shotType == ShotType.Slice && chargePower > 0.01f && chargePower < CourtConstants.ChargeOverchargeThreshold)
                c = new Color(0.25f, 0.92f, 1f, 0.88f);
            else if (shotType == ShotType.Lob && chargePower > 0.01f && chargePower < CourtConstants.ChargeOverchargeThreshold)
                c = new Color(0.84f, 0.56f, 1f, 0.88f);

            _aimRay.SetPosition(0, new Vector3(playerOrigin.x, 0.045f, playerOrigin.z));
            _aimRay.SetPosition(1, new Vector3(groundTarget.x, 0.045f, groundTarget.z));
            float width = chargePower > 0.01f ? Mathf.Lerp(0.06f, 0.14f, Mathf.Clamp01(chargePower / 1.1f)) : 0.045f;
            _aimRay.startWidth = width;
            _aimRay.endWidth = width * 0.7f;
            _aimRayMat.color = c;

            _aimCursor.transform.position = new Vector3(groundTarget.x, 0.04f, groundTarget.z);
            float ringScale = chargePower > 0.01f ? Mathf.Lerp(0.75f, 1.35f, Mathf.Clamp01(chargePower / 1.2f)) : 0.82f;
            _aimCursor.transform.localScale = Vector3.one * ringScale;
            _aimCursorMat.color = c;
        }

        private void SetupLighting()
        {
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            QualitySettings.shadowDistance = 75f;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.95f, 0.76f, 0.68f);
            RenderSettings.ambientEquatorColor = new Color(0.68f, 0.58f, 0.64f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.28f, 0.26f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.96f, 0.68f, 0.52f);
            RenderSettings.fogStartDistance = 68f;
            RenderSettings.fogEndDistance = 210f;

            // Golden sunset key light with crisp soft shadows
            GameObject keyObj = new GameObject("SunsetKeyLight");
            keyObj.transform.SetParent(transform, false);
            keyObj.transform.rotation = Quaternion.Euler(28f, -38f, 0f);
            var key = keyObj.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1.0f, 0.87f, 0.70f);
            key.intensity = 1.28f;
            key.shadows = LightShadows.Soft;
            key.shadowBias = 0.02f;
            key.shadowNormalBias = 0.18f;

            // Cool twilight-blue opposite fill light (no shadows) so shadow sides feel lush and dimensional
            GameObject fillObj = new GameObject("TwilightFillLight");
            fillObj.transform.SetParent(transform, false);
            fillObj.transform.rotation = Quaternion.Euler(35f, 145f, 0f);
            var fill = fillObj.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.62f, 0.72f, 0.92f);
            fill.intensity = 0.36f;
            fill.shadows = LightShadows.None;
        }

        private void BuildFloorAndLines()
        {
            // Warm sandstone promenade deck extending cleanly beneath stadium, bleachers, and both aprons!
            Material deckMat = MakeMat(_stdShader, new Color(0.86f, 0.74f, 0.60f), 0.10f);
            GameObject deck = CreateBox("CoastalDeck", new Vector3(0f, -0.35f, 0f), new Vector3(120f, 0.2f, 64f), deckMat);
            deck.GetComponent<Renderer>().receiveShadows = true;

            // Deep coastal teal outer surround strictly below clay court (top y = -0.03f, zero Z-fighting!)
            Material surroundMat = MakeMat(_stdShader, new Color(0.07f, 0.36f, 0.37f), 0.14f);
            GameObject surround = CreateBox("OuterSurround", new Vector3(0f, -0.13f, 0f), new Vector3(26f, 0.20f, 38f), surroundMat);
            surround.GetComponent<Renderer>().receiveShadows = true;

            float clayW = CourtConstants.DoublesHalfWidth * 2f + 1.8f;
            float clayL = CourtConstants.CourtHalfLength * 2f + 2.8f;

            // Subtle dark terracotta perimeter curb framing the crushed-brick court bed
            Material curbMat = MakeMat(_stdShader, new Color(0.46f, 0.21f, 0.13f), 0.08f);
            GameObject curb = CreateBox("ClayCurb", new Vector3(0f, -0.022f, 0f), new Vector3(clayW + 0.30f, 0.038f, clayL + 0.30f), curbMat);
            curb.GetComponent<Renderer>().receiveShadows = true;

            // Full-court 1:1 UV-mapped realistic crushed-brick clay PBR surface (albedo + linear normal map!)
            ProceduralMeshFactory.CreateRealisticClayPBR(out Texture2D clayAlbedo, out Texture2D clayNormal, 1024, 512);
            Material clayMat = new Material(_stdShader) { color = Color.white };
            clayMat.mainTexture = clayAlbedo;
            clayMat.SetTexture("_BumpMap", clayNormal);
            clayMat.EnableKeyword("_NORMALMAP");
            clayMat.SetFloat("_BumpScale", 0.45f);
            clayMat.SetFloat("_Glossiness", 0.06f);
            clayMat.SetFloat("_Metallic", 0f);

            GameObject clayFloor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            clayFloor.name = "ClayCourt";
            clayFloor.transform.SetParent(transform, false);
            clayFloor.transform.position = new Vector3(0f, 0.00f, 0f);
            clayFloor.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            clayFloor.transform.localScale = new Vector3(clayW, clayL, 1f);
            Destroy(clayFloor.GetComponent<Collider>());
            var clayRend = clayFloor.GetComponent<Renderer>();
            clayRend.sharedMaterial = clayMat;
            clayRend.receiveShadows = true;
            clayRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Subtle translucent ground contact shadow strip directly beneath the tennis net
            Material netShadowMat = new Material(_unlitShader) { color = new Color(0.18f, 0.07f, 0.03f, 0.22f) };
            GameObject netShadow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            netShadow.name = "NetContactShadow";
            netShadow.transform.SetParent(transform, false);
            netShadow.transform.position = new Vector3(0f, 0.002f, 0f);
            netShadow.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            netShadow.transform.localScale = new Vector3(CourtConstants.NetHalfWidth * 2f, 0.36f, 1f);
            Destroy(netShadow.GetComponent<Collider>());
            netShadow.GetComponent<Renderer>().sharedMaterial = netShadowMat;
            netShadow.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Lit shadow-receiving dusty chalk/PVC ITF court lines (flush at y = 0.004f!)
            Material lineMat = new Material(_stdShader) { color = new Color(0.95f, 0.92f, 0.87f) };
            lineMat.mainTexture = ProceduralMeshFactory.CreateDustyLineTexture(128);
            lineMat.SetFloat("_Glossiness", 0.08f);
            lineMat.SetFloat("_Metallic", 0f);
            float lw = 0.085f;
            float ly = 0.004f;
            float hl = CourtConstants.CourtHalfLength;
            float dw = CourtConstants.DoublesHalfWidth;
            float sw = CourtConstants.SinglesHalfWidth;
            float sl = CourtConstants.ServiceLineZ;

            CreateLine("BaselineSouth", new Vector3(0f, ly, -hl), new Vector3(dw * 2f + lw, 0.006f, lw), lineMat);
            CreateLine("BaselineNorth", new Vector3(0f, ly, hl), new Vector3(dw * 2f + lw, 0.006f, lw), lineMat);
            CreateLine("DoublesLeft", new Vector3(-dw, ly, 0f), new Vector3(lw, 0.006f, hl * 2f), lineMat);
            CreateLine("DoublesRight", new Vector3(dw, ly, 0f), new Vector3(lw, 0.006f, hl * 2f), lineMat);
            CreateLine("SinglesLeft", new Vector3(-sw, ly, 0f), new Vector3(lw, 0.006f, hl * 2f), lineMat);
            CreateLine("SinglesRight", new Vector3(sw, ly, 0f), new Vector3(lw, 0.006f, hl * 2f), lineMat);
            CreateLine("ServiceSouth", new Vector3(0f, ly, -sl), new Vector3(sw * 2f, 0.006f, lw), lineMat);
            CreateLine("ServiceNorth", new Vector3(0f, ly, sl), new Vector3(sw * 2f, 0.006f, lw), lineMat);
            CreateLine("CenterService", new Vector3(0f, ly, 0f), new Vector3(lw, 0.006f, sl * 2f), lineMat);
            CreateLine("CenterMarkSouth", new Vector3(0f, ly, -hl + 0.14f), new Vector3(lw, 0.006f, 0.28f), lineMat);
            CreateLine("CenterMarkNorth", new Vector3(0f, ly, hl - 0.14f), new Vector3(lw, 0.006f, 0.28f), lineMat);
        }

        private void BuildNet()
        {
            Material postMat = MakeMat(_stdShader, new Color(0.11f, 0.13f, 0.17f), 0.62f);
            Material tapeMat = MakeMat(_stdShader, new Color(0.98f, 0.98f, 0.98f), 0.20f);
            Material brassMat = MakeMat(_stdShader, new Color(0.92f, 0.78f, 0.30f), 0.65f);
            float nhw = CourtConstants.NetHalfWidth;

            // Sleek cylindrical net posts with base collars & crank handle
            for (int side = -1; side <= 1; side += 2)
            {
                GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                post.name = side < 0 ? "NetPostL" : "NetPostR";
                post.transform.SetParent(transform, false);
                post.transform.position = new Vector3(side * nhw, CourtConstants.NetPostHeight * 0.5f, 0f);
                post.transform.localScale = new Vector3(0.12f, CourtConstants.NetPostHeight * 0.5f + 0.04f, 0.12f);
                post.GetComponent<Renderer>().sharedMaterial = postMat;
                Destroy(post.GetComponent<Collider>());

                CreateBox("PostBase", new Vector3(side * nhw, 0.04f, 0f), new Vector3(0.24f, 0.08f, 0.24f), postMat);
                CreateSphere("PostCap", new Vector3(side * nhw, CourtConstants.NetPostHeight + 0.04f, 0f), new Vector3(0.15f, 0.10f, 0.15f), brassMat);
            }

            // Fine translucent checkered net mesh (double-sided quads)
            Texture2D netTex = BuildNetTexture();
            Material netMat = new Material(_unlitShader)
            {
                mainTexture = netTex,
                mainTextureScale = new Vector2(18f, 3f),
                color = new Color(0.96f, 0.96f, 0.96f, 0.85f)
            };

            GameObject netFront = GameObject.CreatePrimitive(PrimitiveType.Quad);
            netFront.name = "NetMesh";
            netFront.transform.SetParent(transform, false);
            netFront.transform.position = new Vector3(0f, CourtConstants.NetCenterHeight * 0.5f + 0.02f, 0f);
            netFront.transform.localScale = new Vector3(nhw * 2f, CourtConstants.NetCenterHeight + 0.04f, 1f);
            Destroy(netFront.GetComponent<Collider>());
            netFront.GetComponent<Renderer>().sharedMaterial = netMat;

            GameObject netBack = GameObject.CreatePrimitive(PrimitiveType.Quad);
            netBack.name = "NetMeshBack";
            netBack.transform.SetParent(transform, false);
            netBack.transform.position = netFront.transform.position;
            netBack.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            netBack.transform.localScale = netFront.transform.localScale;
            Destroy(netBack.GetComponent<Collider>());
            netBack.GetComponent<Renderer>().sharedMaterial = netMat;

            // Catenary-dipped top white tape from 1.07m at posts to 0.914m at center!
            const int tapeSegs = 20;
            Vector3[] tapeSpine = new Vector3[tapeSegs + 1];
            float[] tapeRadii = new float[tapeSegs + 1];
            for (int i = 0; i <= tapeSegs; i++)
            {
                float u = i / (float)tapeSegs;
                float x = Mathf.Lerp(-nhw, nhw, u);
                float norm = Mathf.Abs(x) / nhw;
                float y = Mathf.Lerp(CourtConstants.NetCenterHeight + 0.02f, CourtConstants.NetPostHeight, norm * norm);
                tapeSpine[i] = new Vector3(x, y, 0f);
                tapeRadii[i] = 0.038f;
            }
            Mesh tapeMesh = ProceduralMeshFactory.CreateCurvedCylinderMesh(tapeSpine, tapeRadii, 8);
            var tapeGo = new GameObject("NetTopTapeCatenary");
            tapeGo.transform.SetParent(transform, false);
            tapeGo.AddComponent<MeshFilter>().sharedMesh = tapeMesh;
            tapeGo.AddComponent<MeshRenderer>().sharedMaterial = tapeMat;

            CreateBox("NetCenterStrap", new Vector3(0f, CourtConstants.NetCenterHeight * 0.5f, 0f), new Vector3(0.065f, CourtConstants.NetCenterHeight + 0.02f, 0.065f), tapeMat);
        }

        private void BuildWallsAndProps()
        {
            Material wallMat = MakeMat(_stdShader, new Color(0.06f, 0.28f, 0.30f), 0.20f);
            Material trimMat = MakeMat(_stdShader, new Color(0.95f, 0.80f, 0.34f), 0.35f);
            Material whiteMat = MakeMat(_stdShader, new Color(0.96f, 0.96f, 0.97f), 0.18f);
            Material benchWood = MakeMat(_stdShader, new Color(0.76f, 0.49f, 0.27f), 0.22f);
            Material metalDark = MakeMat(_stdShader, new Color(0.18f, 0.22f, 0.26f), 0.55f);
            Material coolerRed = MakeMat(_stdShader, new Color(0.86f, 0.22f, 0.17f), 0.38f);

            // Perimeter walls (full matching height & golden trim on BOTH North and South ends!)
            CreateBox("WallNorth", new Vector3(0f, 0.72f, 17.0f), new Vector3(20.6f, 1.44f, 0.45f), wallMat);
            CreateBox("WallNorthTrim", new Vector3(0f, 1.48f, 17.0f), new Vector3(20.8f, 0.10f, 0.52f), trimMat);
            CreateBox("WallWest", new Vector3(-10.1f, 0.72f, 0f), new Vector3(0.45f, 1.44f, 34.4f), wallMat);
            CreateBox("WallEast", new Vector3(10.1f, 0.72f, 0f), new Vector3(0.45f, 1.44f, 34.4f), wallMat);
            CreateBox("WallSouth", new Vector3(0f, 0.72f, -17.0f), new Vector3(20.6f, 1.44f, 0.45f), wallMat);
            CreateBox("WallSouthTrim", new Vector3(0f, 1.48f, -17.0f), new Vector3(20.8f, 0.10f, 0.52f), trimMat);

            // Crisp sport graphic banners on both North and South walls
            Texture2D bannerTex = ProceduralMeshFactory.CreateWallBannerTexture(512, 64);
            Material bannerMat = MakeMat(_stdShader, Color.white, 0.18f);
            bannerMat.mainTexture = bannerTex;
            CreateBox("BannerNorthL", new Vector3(-5.0f, 0.78f, 16.72f), new Vector3(7.6f, 0.88f, 0.06f), bannerMat);
            CreateBox("BannerNorthR", new Vector3(5.0f, 0.78f, 16.72f), new Vector3(7.6f, 0.88f, 0.06f), bannerMat);
            var bsL = CreateBox("BannerSouthL", new Vector3(-5.0f, 0.78f, -16.72f), new Vector3(7.6f, 0.88f, 0.06f), bannerMat);
            bsL.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var bsR = CreateBox("BannerSouthR", new Vector3(5.0f, 0.78f, -16.72f), new Vector3(7.6f, 0.88f, 0.06f), bannerMat);
            bsR.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            // Slatted wood benches + legs + folded towels + rounded sports coolers
            for (int side = -1; side <= 1; side += 2)
            {
                float bx = side * 8.2f;
                // Bench legs
                CreateBox("BenchLegF", new Vector3(bx, 0.20f, 1.1f), new Vector3(0.68f, 0.40f, 0.10f), metalDark);
                CreateBox("BenchLegB", new Vector3(bx, 0.20f, 3.3f), new Vector3(0.68f, 0.40f, 0.10f), metalDark);
                // Slatted wood seat & backrest
                for (int sl = 0; sl < 3; sl++)
                {
                    CreateBox("BenchSlat", new Vector3(bx + (sl - 1) * 0.22f, 0.42f, 2.2f), new Vector3(0.18f, 0.08f, 2.75f), benchWood);
                }
                CreateBox("BenchBack", new Vector3(bx + side * 0.34f, 0.78f, 2.2f), new Vector3(0.08f, 0.46f, 2.75f), benchWood);
                // Folded white towel on bench
                CreateBox("PlayerTowel", new Vector3(bx, 0.50f, 1.5f), new Vector3(0.42f, 0.09f, 0.52f), whiteMat);

                // Rounded cooler with lid & spout
                CreateBox("CoolerBody", new Vector3(bx, 0.32f, -1.6f), new Vector3(0.72f, 0.64f, 0.92f), coolerRed);
                CreateBox("CoolerLid", new Vector3(bx, 0.67f, -1.6f), new Vector3(0.78f, 0.10f, 0.98f), whiteMat);
                CreateBox("CoolerSpout", new Vector3(bx - side * 0.38f, 0.22f, -1.6f), new Vector3(0.09f, 0.09f, 0.09f), whiteMat);
            }

            // Courtside Umpire High-Chair beside the west net post + mini umpire!
            BuildUmpireChair(new Vector3(-7.6f, 0f, 0f), whiteMat, metalDark, trimMat);
        }

        private void BuildUmpireChair(Vector3 pos, Material whiteMat, Material metalMat, Material goldMat)
        {
            Transform chair = new GameObject("UmpireChair").transform;
            chair.SetParent(transform, false);
            chair.position = pos;

            // 4 tall legs
            float[] lx = { -0.32f, 0.32f };
            float[] lz = { -0.32f, 0.32f };
            foreach (float x in lx)
                foreach (float z in lz)
                    CreateBox("Leg", pos + new Vector3(x, 0.95f, z), new Vector3(0.08f, 1.9f, 0.08f), metalMat);

            CreateBox("Platform", pos + new Vector3(0f, 1.85f, 0f), new Vector3(0.82f, 0.09f, 0.82f), whiteMat);
            CreateBox("Seat", pos + new Vector3(-0.08f, 2.22f, 0f), new Vector3(0.56f, 0.10f, 0.56f), goldMat);
            CreateBox("Back", pos + new Vector3(-0.34f, 2.58f, 0f), new Vector3(0.08f, 0.68f, 0.56f), whiteMat);
            // Shade umbrella top
            CreateBox("UmpireShadePole", pos + new Vector3(-0.32f, 2.95f, 0f), new Vector3(0.06f, 1.2f, 0.06f), metalMat);
            CreateBox("UmpireShadeCanopy", pos + new Vector3(0f, 3.55f, 0f), new Vector3(1.55f, 0.08f, 1.35f), whiteMat);

            // Mini seated umpire facing East (+X, yaw 90)
            BuildSeatedSpectator(transform, pos + new Vector3(0.04f, 2.30f, 0f), 90f,
                new Color(0.14f, 0.24f, 0.42f), new Color(0.95f, 0.80f, 0.68f),
                new Color(0.18f, 0.16f, 0.20f), new Color(0.12f, 0.14f, 0.20f), false, 0.5f);
        }

        private void BuildCoveredBleachersAndCrowd()
        {
            Material stepMat = MakeMat(_stdShader, new Color(0.06f, 0.27f, 0.29f), 0.18f);
            Material woodDeckMat = MakeMat(_stdShader, new Color(0.72f, 0.54f, 0.36f), 0.16f);
            Material railMat = MakeMat(_stdShader, new Color(0.96f, 0.80f, 0.28f), 0.35f);
            Material canopyMat = MakeMat(_stdShader, Color.white, 0.08f);
            canopyMat.mainTexture = ProceduralMeshFactory.CreateStripedCanopyTexture(256, 64);
            canopyMat.mainTextureScale = new Vector2(1f, 6f);
            Material postMat = MakeMat(_stdShader, new Color(0.20f, 0.26f, 0.30f), 0.45f);

            Color[] shirts = {
                new Color(0.22f, 0.58f, 0.92f), new Color(0.94f, 0.36f, 0.28f),
                new Color(0.98f, 0.80f, 0.24f), new Color(0.26f, 0.78f, 0.54f),
                new Color(0.96f, 0.50f, 0.68f), new Color(0.58f, 0.44f, 0.90f),
                new Color(0.96f, 0.96f, 0.98f), new Color(0.96f, 0.58f, 0.20f)
            };
            Color[] skins = {
                new Color(1.0f, 0.85f, 0.72f), new Color(0.94f, 0.76f, 0.60f), new Color(0.84f, 0.64f, 0.48f)
            };
            Color[] hairs = {
                new Color(0.20f, 0.14f, 0.12f), new Color(0.46f, 0.28f, 0.16f),
                new Color(0.86f, 0.68f, 0.34f), new Color(0.14f, 0.14f, 0.18f)
            };
            Color[] pants = {
                new Color(0.18f, 0.26f, 0.40f), new Color(0.82f, 0.76f, 0.64f), new Color(0.22f, 0.22f, 0.26f)
            };

            int seed = 0;
            for (int side = -1; side <= 1; side += 2)
            {
                float yaw = side < 0 ? 90f : -90f; // West faces +X (East), East faces -X (West)

                // Tier 1 & Tier 2 stepped stands
                CreateBox($"BleacherT1_{side}", new Vector3(side * 11.45f, 0.62f, 0f), new Vector3(1.65f, 1.24f, 25.0f), stepMat);
                CreateBox($"BleacherT1Wood_{side}", new Vector3(side * 11.45f, 1.26f, 0f), new Vector3(1.70f, 0.08f, 25.0f), woodDeckMat);
                CreateBox($"BleacherRail_{side}", new Vector3(side * 10.65f, 1.56f, 0f), new Vector3(0.08f, 0.08f, 25.0f), railMat);

                CreateBox($"BleacherT2_{side}", new Vector3(side * 13.05f, 1.22f, 0f), new Vector3(1.65f, 2.44f, 25.0f), stepMat);
                CreateBox($"BleacherT2Wood_{side}", new Vector3(side * 13.05f, 2.46f, 0f), new Vector3(1.70f, 0.08f, 25.0f), woodDeckMat);
                CreateBox($"BleacherBack_{side}", new Vector3(side * 13.92f, 2.15f, 0f), new Vector3(0.18f, 4.30f, 25.2f), stepMat);

                // Stylish resort white-cream shade canopy overhead
                for (int pz = -10; pz <= 10; pz += 10)
                {
                    CreateBox($"CanopyPost_{side}_{pz}", new Vector3(side * 13.75f, 4.45f, pz), new Vector3(0.18f, 3.6f, 0.18f), postMat);
                }
                GameObject roof = CreateBox($"CanopyRoof_{side}", new Vector3(side * 12.1f, 5.95f, 0f), new Vector3(4.4f, 0.16f, 26.2f), canopyMat);
                roof.transform.rotation = Quaternion.Euler(0f, 0f, side * 11f);

                // Real stylized seated chibi spectators across Tier 1 & Tier 2!
                for (int i = -4; i <= 4; i++)
                {
                    if ((i + seed) % 7 == 0) continue; // natural occasional empty seat
                    float zPos = i * 2.45f + ((seed % 3) - 1) * 0.18f;
                    BuildSeatedSpectator(
                        transform,
                        new Vector3(side * 11.35f, 1.32f, zPos),
                        yaw,
                        shirts[(seed * 3) % shirts.Length],
                        skins[seed % skins.Length],
                        hairs[(seed * 5) % hairs.Length],
                        pants[(seed * 2) % pants.Length],
                        seed % 3 == 0,
                        seed * 0.9f);
                    seed++;
                }
                for (int i = -4; i <= 4; i++)
                {
                    if ((i + seed) % 5 == 0) continue;
                    float zPos = i * 2.55f + 0.45f;
                    BuildSeatedSpectator(
                        transform,
                        new Vector3(side * 12.95f, 2.52f, zPos),
                        yaw,
                        shirts[(seed * 3 + 2) % shirts.Length],
                        skins[(seed + 1) % skins.Length],
                        hairs[(seed * 7) % hairs.Length],
                        pants[(seed + 1) % pants.Length],
                        seed % 2 == 0,
                        seed * 1.1f);
                    seed++;
                }
            }
        }

        private void BuildSeatedSpectator(
            Transform parent, Vector3 seatPos, float facingYaw,
            Color shirtCol, Color skinCol, Color hairCol, Color pantsCol,
            bool hasSunHat, float phaseOffset)
        {
            Transform root = new GameObject("SeatedSpectator").transform;
            root.SetParent(parent, false);
            root.position = seatPos;
            root.rotation = Quaternion.Euler(0f, facingYaw, 0f);

            Material shirtMat = MakeMat(_stdShader, shirtCol, 0.18f);
            Material skinMat = MakeMat(_stdShader, skinCol, 0.14f);
            Material hairMat = MakeMat(_stdShader, hairCol, 0.22f);
            Material pantsMat = MakeMat(_stdShader, pantsCol, 0.14f);
            Material hatMat = MakeMat(_stdShader, Color.Lerp(shirtCol, new Color(0.98f, 0.94f, 0.80f), 0.72f), 0.16f);

            // Torso (rounded capsule)
            CreatePrimitive(PrimitiveType.Capsule, "Torso", root, new Vector3(0f, 0.44f, 0f), new Vector3(0.46f, 0.30f, 0.34f), shirtMat);
            // Seated thighs extending forward + shins dropping down over bleacher edge
            for (int leg = -1; leg <= 1; leg += 2)
            {
                GameObject thigh = CreatePrimitive(PrimitiveType.Capsule, "Thigh", root, new Vector3(leg * 0.12f, 0.14f, 0.22f), new Vector3(0.18f, 0.20f, 0.18f), pantsMat);
                thigh.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                CreatePrimitive(PrimitiveType.Capsule, "Shin", root, new Vector3(leg * 0.12f, -0.08f, 0.36f), new Vector3(0.16f, 0.18f, 0.16f), skinMat);
            }

            // Head pivot (turns smoothly toward live tennis ball!)
            Transform head = new GameObject("Head").transform;
            head.SetParent(root, false);
            head.localPosition = new Vector3(0f, 0.78f, 0f);
            CreatePrimitive(PrimitiveType.Sphere, "Skull", head, new Vector3(0f, 0.18f, 0f), new Vector3(0.44f, 0.42f, 0.42f), skinMat);
            CreatePrimitive(PrimitiveType.Sphere, "HairCap", head, new Vector3(0f, 0.27f, -0.03f), new Vector3(0.46f, 0.28f, 0.44f), hairMat);
            if (hasSunHat)
            {
                CreatePrimitive(PrimitiveType.Cylinder, "SunHatBrim", head, new Vector3(0f, 0.31f, 0f), new Vector3(0.68f, 0.025f, 0.68f), hatMat);
                CreatePrimitive(PrimitiveType.Cylinder, "SunHatCrown", head, new Vector3(0f, 0.40f, 0f), new Vector3(0.38f, 0.09f, 0.38f), hatMat);
            }

            // Articulated arms (wave overhead when cheering!)
            Transform lArm = new GameObject("LArm").transform;
            lArm.SetParent(root, false);
            lArm.localPosition = new Vector3(-0.26f, 0.56f, 0f);
            CreatePrimitive(PrimitiveType.Capsule, "Mesh", lArm, new Vector3(0f, -0.18f, 0.06f), new Vector3(0.14f, 0.20f, 0.14f), skinMat);

            Transform rArm = new GameObject("RArm").transform;
            rArm.SetParent(root, false);
            rArm.localPosition = new Vector3(0.26f, 0.56f, 0f);
            CreatePrimitive(PrimitiveType.Capsule, "Mesh", rArm, new Vector3(0f, -0.18f, 0.06f), new Vector3(0.14f, 0.20f, 0.14f), skinMat);

            _spectators.Add(new SpectatorRig
            {
                root = root,
                head = head,
                leftArm = lArm,
                rightArm = rArm,
                baseY = seatPos.y,
                phaseOffset = phaseOffset,
                facingYaw = facingYaw
            });
        }

        private void BuildSunsetCoastalBackdrop()
        {
            // Gradient sunset sky backdrop with pink-gold layered clouds
            Material skyMat = MakeMat(_unlitShader, Color.white, 0f);
            skyMat.mainTexture = ProceduralMeshFactory.CreateSunsetSkyTexture(512, 256);
            GameObject skyBackdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            skyBackdrop.name = "SunsetSkyBackdrop";
            skyBackdrop.transform.SetParent(transform, false);
            skyBackdrop.transform.position = new Vector3(0f, 15.5f, 118f);
            skyBackdrop.transform.localScale = new Vector3(310f, 52f, 1f);
            Destroy(skyBackdrop.GetComponent<Collider>());
            skyBackdrop.GetComponent<Renderer>().sharedMaterial = skyMat;

            // Shimmering ocean with warm golden vertical sun-glitter reflection path
            Material oceanMat = MakeMat(_unlitShader, Color.white, 0f);
            oceanMat.mainTexture = ProceduralMeshFactory.CreateOceanSunsetTexture(256);
            GameObject ocean = CreateBox("SunsetOcean", new Vector3(0f, -1.25f, 68f), new Vector3(260f, 0.2f, 96f), oceanMat);
            ocean.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Glowing sunset sun with concentric soft halos
            Material sunCoreMat = MakeMat(_unlitShader, new Color(1.0f, 0.96f, 0.78f), 0f);
            Material sunHalo1Mat = MakeMat(_unlitShader, new Color(1.0f, 0.80f, 0.44f, 0.36f), 0f);
            Material sunHalo2Mat = MakeMat(_unlitShader, new Color(1.0f, 0.62f, 0.38f, 0.18f), 0f);
            CreateSphere("SunsetSunCore", new Vector3(5.5f, 5.8f, 96f), new Vector3(11.5f, 11.5f, 2f), sunCoreMat);
            CreateSphere("SunsetSunHalo1", new Vector3(5.5f, 5.8f, 98f), new Vector3(19f, 19f, 1f), sunHalo1Mat);
            CreateSphere("SunsetSunHalo2", new Vector3(5.5f, 5.8f, 100f), new Vector3(28f, 28f, 1f), sunHalo2Mat);

            // Double-layer smooth coastal mountain ridges
            Material mtnBackMat = MakeMat(_unlitShader, new Color(0.56f, 0.36f, 0.54f), 0f);
            Material mtnFrontMat = MakeMat(_unlitShader, new Color(0.38f, 0.24f, 0.40f), 0f);
            for (int i = -6; i <= 6; i++)
            {
                float s1 = 13f + (Mathf.Abs(i * 7) % 9);
                var p1 = CreateBox($"MtnBack_{i}", new Vector3(i * 14f, -1.2f, 92f), new Vector3(s1, s1, 3f), mtnBackMat);
                p1.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
                float s2 = 9f + (Mathf.Abs(i * 5) % 6);
                var p2 = CreateBox($"MtnFront_{i}", new Vector3(i * 12f + 5f, -1.4f, 84f), new Vector3(s2, s2, 3f), mtnFrontMat);
                p2.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
            }

            // Waterfront promenade white railing & flowering green hedges behind north wall!
            Material railWhite = MakeMat(_stdShader, new Color(0.96f, 0.96f, 0.98f), 0.20f);
            CreateBox("PromenadeTopRail", new Vector3(0f, 2.30f, 20.4f), new Vector3(42f, 0.12f, 0.12f), railWhite);
            for (int rx = -18; rx <= 18; rx += 3)
            {
                CreateBox($"RailPost_{rx}", new Vector3(rx, 1.50f, 20.4f), new Vector3(0.12f, 1.6f, 0.12f), railWhite);
            }
            Material hedgeMat = MakeMat(_stdShader, new Color(0.16f, 0.52f, 0.28f), 0.12f);
            Material flowerCoral = MakeMat(_stdShader, new Color(1.0f, 0.42f, 0.34f), 0.15f);
            Material flowerGold = MakeMat(_stdShader, new Color(1.0f, 0.84f, 0.28f), 0.15f);
            for (int hx = -16; hx <= 16; hx += 4)
            {
                CreateSphere($"Hedge_{hx}", new Vector3(hx, 0.82f, 19.2f), new Vector3(2.8f, 1.6f, 1.6f), hedgeMat);
                CreateSphere($"Flower_{hx}", new Vector3(hx + 0.6f, 1.25f, 18.6f), Vector3.one * 0.32f, (hx / 4) % 2 == 0 ? flowerCoral : flowerGold);
            }

            // Grounded rotating Ferris Wheel with A-frame legs down to promenade deck!
            Vector3 wheelCenter = new Vector3(-13.8f, 8.2f, 46f);
            Material legMat = MakeMat(_unlitShader, new Color(0.86f, 0.80f, 0.78f), 0f);
            for (int leg = -1; leg <= 1; leg += 2)
            {
                var lObj = CreateBox($"FerrisLeg_{leg}", wheelCenter + new Vector3(leg * 3.0f, -4.8f, 0f), new Vector3(0.32f, 10.6f, 0.32f), legMat);
                lObj.transform.rotation = Quaternion.Euler(0f, 0f, -leg * 28f);
            }

            _ferrisWheelPivot = new GameObject("FerrisWheel").transform;
            _ferrisWheelPivot.SetParent(transform, false);
            _ferrisWheelPivot.position = wheelCenter;
            Material wheelMat = MakeMat(_unlitShader, new Color(0.98f, 0.92f, 0.84f), 0f);
            Material hubMat = MakeMat(_unlitShader, new Color(1.0f, 0.88f, 0.45f), 0f);
            Material[] cabColors = {
                MakeMat(_unlitShader, new Color(1.0f, 0.44f, 0.32f), 0f),
                MakeMat(_unlitShader, new Color(0.32f, 0.82f, 1.0f), 0f),
                MakeMat(_unlitShader, new Color(1.0f, 0.86f, 0.28f), 0f),
                MakeMat(_unlitShader, new Color(0.42f, 0.92f, 0.56f), 0f)
            };

            var wheelRing = _ferrisWheelPivot.gameObject.AddComponent<LineRenderer>();
            wheelRing.useWorldSpace = false;
            wheelRing.loop = true;
            const int segs = 32;
            wheelRing.positionCount = segs;
            float wr = 6.2f;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                wheelRing.SetPosition(i, new Vector3(Mathf.Cos(a) * wr, Mathf.Sin(a) * wr, 0f));
            }
            wheelRing.startWidth = 0.26f;
            wheelRing.endWidth = 0.26f;
            wheelRing.material = wheelMat;
            CreateSphere("FerrisHub", wheelCenter, Vector3.one * 1.1f, hubMat);

            for (int i = 0; i < 8; i++)
            {
                float a = (i / 8f) * Mathf.PI * 2f;
                GameObject spoke = CreateBox($"Spoke_{i}", Vector3.zero, new Vector3(wr * 2f, 0.14f, 0.14f), wheelMat);
                spoke.transform.SetParent(_ferrisWheelPivot, false);
                spoke.transform.localRotation = Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg);

                GameObject cab = CreateSphere($"Cab_{i}", new Vector3(Mathf.Cos(a) * wr, Mathf.Sin(a) * wr, 0f), new Vector3(0.86f, 0.96f, 0.86f), cabColors[i % cabColors.Length]);
                cab.transform.SetParent(_ferrisWheelPivot, false);
            }

            // Curved leaning coastal palm trees with drooping fronds!
            Material trunkMat = MakeMat(_stdShader, new Color(0.48f, 0.30f, 0.19f), 0.12f);
            Material leafMat = MakeMat(_stdShader, new Color(0.18f, 0.58f, 0.28f), 0.15f);
            BuildCurvedPalm(new Vector3(-16.2f, -0.2f, 22.5f), 1.4f, 7.6f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(-10.2f, -0.2f, 21.8f), -0.8f, 6.9f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(10.6f, -0.2f, 22.0f), 0.9f, 7.2f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(16.0f, -0.2f, 23.2f), -1.3f, 8.0f, trunkMat, leafMat);

            // ---- 360° South Coastal Resort Backdrop for LAN Client's North-side camera! ----
            GameObject southSky = GameObject.CreatePrimitive(PrimitiveType.Quad);
            southSky.name = "SunsetSkyBackdropSouth";
            southSky.transform.SetParent(transform, false);
            southSky.transform.position = new Vector3(0f, 15.5f, -118f);
            southSky.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            southSky.transform.localScale = new Vector3(310f, 52f, 1f);
            Destroy(southSky.GetComponent<Collider>());
            southSky.GetComponent<Renderer>().sharedMaterial = skyMat;

            GameObject southOcean = CreateBox("SouthOceanBay", new Vector3(0f, -1.25f, -68f), new Vector3(260f, 0.2f, 96f), oceanMat);
            southOcean.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            for (int i = -6; i <= 6; i++)
            {
                float s1 = 12f + (Mathf.Abs(i * 5) % 8);
                var sp1 = CreateBox($"SouthMtnBack_{i}", new Vector3(i * 14f, -1.2f, -92f), new Vector3(s1, s1, 3f), mtnBackMat);
                sp1.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
                float s2 = 8.5f + (Mathf.Abs(i * 7) % 6);
                var sp2 = CreateBox($"SouthMtnFront_{i}", new Vector3(i * 12f - 4f, -1.4f, -84f), new Vector3(s2, s2, 3f), mtnFrontMat);
                sp2.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
            }

            // South white promenade railing & flowering green hedges
            CreateBox("SouthPromenadeTopRail", new Vector3(0f, 2.30f, -20.4f), new Vector3(42f, 0.12f, 0.12f), railWhite);
            for (int rx = -18; rx <= 18; rx += 3)
            {
                CreateBox($"SouthRailPost_{rx}", new Vector3(rx, 1.50f, -20.4f), new Vector3(0.12f, 1.6f, 0.12f), railWhite);
            }
            for (int hx = -16; hx <= 16; hx += 4)
            {
                CreateSphere($"SouthHedge_{hx}", new Vector3(hx, 0.82f, -19.2f), new Vector3(2.8f, 1.6f, 1.6f), hedgeMat);
                CreateSphere($"SouthFlower_{hx}", new Vector3(hx - 0.6f, 1.25f, -18.6f), Vector3.one * 0.32f, (hx / 4) % 2 == 0 ? flowerGold : flowerCoral);
            }

            // South curved coastal palms
            BuildCurvedPalm(new Vector3(-16.0f, -0.2f, -23.0f), 1.3f, 7.8f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(-10.4f, -0.2f, -22.0f), -0.9f, 7.0f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(10.4f, -0.2f, -22.2f), 0.8f, 7.1f, trunkMat, leafMat);
            BuildCurvedPalm(new Vector3(16.0f, -0.2f, -23.2f), -1.2f, 7.9f, trunkMat, leafMat);

            // Charming Coastal Resort Clubhouse landmark behind the South promenade!
            BuildSouthResortClubhouse(new Vector3(0f, -0.2f, -38f));
        }

        private void BuildSouthResortClubhouse(Vector3 baseCenter)
        {
            Material stuccoMat = MakeMat(_stdShader, new Color(0.95f, 0.89f, 0.78f), 0.10f);
            Material roofTileMat = MakeMat(_stdShader, new Color(0.76f, 0.34f, 0.21f), 0.18f);
            Material archDarkMat = MakeMat(_stdShader, new Color(0.18f, 0.14f, 0.16f), 0.20f);
            Material windowWarmMat = MakeMat(_unlitShader, new Color(1.0f, 0.86f, 0.48f), 0f);
            Material trimTealMat = MakeMat(_stdShader, new Color(0.08f, 0.36f, 0.37f), 0.18f);

            // Main resort pavilion body + wings
            CreateBox("ClubhouseMain", baseCenter + new Vector3(0f, 3.6f, 0f), new Vector3(15.5f, 7.2f, 6.2f), stuccoMat);
            CreateBox("ClubhouseWingL", baseCenter + new Vector3(-10.5f, 2.4f, 0.8f), new Vector3(6.8f, 4.8f, 5.2f), stuccoMat);
            CreateBox("ClubhouseWingR", baseCenter + new Vector3(10.5f, 2.4f, 0.8f), new Vector3(6.8f, 4.8f, 5.2f), stuccoMat);
            CreateBox("ClubhouseTrimBand", baseCenter + new Vector3(0f, 7.1f, 3.12f), new Vector3(15.8f, 0.42f, 0.16f), trimTealMat);

            // Sloped terracotta roofs
            var mainRoof = CreateBox("ClubhouseRoofMain", baseCenter + new Vector3(0f, 8.2f, 0f), new Vector3(17.4f, 1.4f, 8.0f), roofTileMat);
            mainRoof.transform.rotation = Quaternion.Euler(14f, 0f, 0f);
            var roofL = CreateBox("ClubhouseRoofL", baseCenter + new Vector3(-10.5f, 5.4f, 0.8f), new Vector3(7.6f, 0.9f, 6.2f), roofTileMat);
            roofL.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            var roofR = CreateBox("ClubhouseRoofR", baseCenter + new Vector3(10.5f, 5.4f, 0.8f), new Vector3(7.6f, 0.9f, 6.2f), roofTileMat);
            roofR.transform.rotation = Quaternion.Euler(12f, 0f, 0f);

            // Arched central entrance & awning facing the court (+Z)
            CreateBox("ClubhouseDoor", baseCenter + new Vector3(0f, 2.0f, 3.16f), new Vector3(3.0f, 3.6f, 0.18f), archDarkMat);
            CreateBox("ClubhouseAwning", baseCenter + new Vector3(0f, 4.1f, 3.85f), new Vector3(4.6f, 0.25f, 1.4f), trimTealMat);

            // Warm sunset-lit resort windows facing the court (+Z)
            for (int wx = -5; wx <= 5; wx += 5)
            {
                if (wx != 0)
                    CreateBox($"ClubWinLow_{wx}", baseCenter + new Vector3(wx, 2.4f, 3.16f), new Vector3(2.0f, 1.8f, 0.14f), windowWarmMat);
                CreateBox($"ClubWinHigh_{wx}", baseCenter + new Vector3(wx, 5.5f, 3.16f), new Vector3(1.8f, 1.4f, 0.14f), windowWarmMat);
            }
            CreateBox("ClubWinWingL", baseCenter + new Vector3(-10.5f, 2.6f, 3.46f), new Vector3(2.4f, 1.8f, 0.14f), windowWarmMat);
            CreateBox("ClubWinWingR", baseCenter + new Vector3(10.5f, 2.6f, 3.46f), new Vector3(2.4f, 1.8f, 0.14f), windowWarmMat);
        }

        private void BuildCurvedPalm(Vector3 basePos, float leanX, float height, Material trunkMat, Material leafMat)
        {
            const int segs = 6;
            Vector3[] spine = new Vector3[segs + 1];
            float[] radii = new float[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float t = i / (float)segs;
                spine[i] = basePos + new Vector3(leanX * t * t, height * t, Mathf.Sin(t * 2.2f) * 0.3f);
                radii[i] = Mathf.Lerp(0.32f, 0.16f, t);
            }
            Mesh trunkMesh = ProceduralMeshFactory.CreateCurvedCylinderMesh(spine, radii, 10);
            var tGo = new GameObject("CurvedPalmTrunk");
            tGo.transform.SetParent(transform, false);
            tGo.AddComponent<MeshFilter>().sharedMesh = trunkMesh;
            tGo.AddComponent<MeshRenderer>().sharedMaterial = trunkMat;

            Vector3 crown = spine[segs];
            for (int f = 0; f < 6; f++)
            {
                float yaw = f * 60f * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
                Vector3[] fSpine = {
                    crown,
                    crown + dir * 1.1f + Vector3.up * 0.45f,
                    crown + dir * 2.4f + Vector3.up * 0.10f,
                    crown + dir * 3.5f - Vector3.up * 0.85f
                };
                float[] fRad = { 0.16f, 0.24f, 0.18f, 0.04f };
                Mesh fMesh = ProceduralMeshFactory.CreateCurvedCylinderMesh(fSpine, fRad, 6);
                var fGo = new GameObject($"PalmFrond_{f}");
                fGo.transform.SetParent(transform, false);
                fGo.AddComponent<MeshFilter>().sharedMesh = fMesh;
                fGo.AddComponent<MeshRenderer>().sharedMaterial = leafMat;
            }
        }

        private void BuildServiceBoxHighlight()
        {
            _serviceBoxHighlight = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _serviceBoxHighlight.name = "TargetServiceBoxHighlight";
            _serviceBoxHighlight.transform.SetParent(transform, false);
            _serviceBoxHighlight.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            Destroy(_serviceBoxHighlight.GetComponent<Collider>());
            _serviceBoxMat = new Material(_unlitShader) { color = new Color(1.0f, 0.92f, 0.28f, 0.22f) };
            _serviceBoxHighlight.GetComponent<Renderer>().sharedMaterial = _serviceBoxMat;
            _serviceBoxHighlight.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _serviceBoxHighlight.SetActive(false);
        }

        private void BuildAimVisuals()
        {
            GameObject rayObj = new GameObject("GroundAimRay");
            rayObj.transform.SetParent(transform, false);
            _aimRay = rayObj.AddComponent<LineRenderer>();
            _aimRay.useWorldSpace = true;
            _aimRay.positionCount = 2;
            _aimRayMat = new Material(_unlitShader) { color = new Color(1f, 1f, 1f, 0.35f) };
            _aimRay.material = _aimRayMat;
            _aimRay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _aimRay.receiveShadows = false;
            rayObj.SetActive(false);

            _aimCursor = new GameObject("GroundAimCursor");
            _aimCursor.transform.SetParent(transform, false);
            var lr = _aimCursor.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 28;
            lr.positionCount = segs;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.45f, 0f, Mathf.Sin(a) * 0.45f));
            }
            lr.startWidth = 0.08f;
            lr.endWidth = 0.08f;
            _aimCursorMat = new Material(_unlitShader) { color = new Color(1f, 1f, 1f, 0.6f) };
            lr.material = _aimCursorMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            GameObject dot = CreatePrimitive(PrimitiveType.Cylinder, "AimCenterDot", _aimCursor.transform, new Vector3(0f, 0.005f, 0f), new Vector3(0.20f, 0.015f, 0.20f), _aimCursorMat);
            dot.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _aimCursor.SetActive(false);
        }

        private GameObject CreateBox(string name, Vector3 pos, Vector3 scale, Material mat)
        {
            return CreatePrimitive(PrimitiveType.Cube, name, transform, pos, scale, mat);
        }

        private GameObject CreateLine(string name, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = CreateBox(name, pos, scale, mat);
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go;
        }

        private GameObject CreateSphere(string name, Vector3 pos, Vector3 scale, Material mat)
        {
            return CreatePrimitive(PrimitiveType.Sphere, name, transform, pos, scale, mat);
        }

        private static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            return go;
        }

        private static Material MakeMat(Shader s, Color c, float smoothness)
        {
            Material m = new Material(s) { color = c };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            return m;
        }

        private static Texture2D BuildNetTexture()
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool wire = (x % 16 <= 1) || (y % 16 <= 1);
                    tex.SetPixel(x, y, wire ? new Color(0.96f, 0.96f, 0.96f, 0.65f) : new Color(0f, 0f, 0f, 0.04f));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
