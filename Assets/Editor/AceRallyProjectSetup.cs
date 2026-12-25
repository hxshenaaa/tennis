using System;
using System.IO;
using System.Threading;
using AceRally.Core;
using AceRally.Gameplay;
using AceRally.Network;
using AceRally.Physics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AceRally.Editor
{
    public static class AceRallyProjectSetup
    {
        private const string ScenePath = "Assets/Scenes/MainCourt.unity";
        private const string BuildExePath = "Builds/Win64/AceRally.exe";
        private const string ShaderKeeperPrefabPath = "Assets/Resources/AceRallyShaderKeeper.prefab";

        [MenuItem("AceRally/1. Setup Main Scene & Settings")]
        public static void SetupSceneAndBuildSettings()
        {
            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory("Assets/Resources");

            // Player Settings: windowed 1280x720 + runInBackground for effortless dual-window LAN testing.
            PlayerSettings.productName = "Ace Rally LAN";
            PlayerSettings.companyName = "AceRally";
            PlayerSettings.runInBackground = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;

            // Preserve Built-in shaders in Standalone builds (prevents pink materials!).
            CreateShaderKeeperPrefab();

            // Create clean MainCourt scene.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("AceRallyRoot");
            root.AddComponent<AceRallyBootstrap>();

            var camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.95f, 0.62f, 0.45f);
            camObj.transform.position = new Vector3(0f, 9.2f, -19.8f);
            camObj.transform.LookAt(new Vector3(0f, 0.8f, 3.5f));
            camObj.AddComponent<AudioListener>();

            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[ACE_RALLY_SETUP] MainCourt.unity & PlayerSettings configured cleanly.");
        }

        private static void CreateShaderKeeperPrefab()
        {
            string[] shaderNames = { "Standard", "Sprites/Default", "Particles/Standard Unlit", "UI/Default", "Diffuse" };
            var holder = new GameObject("AceRallyShaderKeeper");
            for (int i = 0; i < shaderNames.Length; i++)
            {
                Shader s = Shader.Find(shaderNames[i]);
                if (s == null) continue;
                var matPath = $"Assets/Resources/Keep_{i}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(s);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                if (shaderNames[i] == "Standard")
                {
                    mat.EnableKeyword("_NORMALMAP");
                    EditorUtility.SetDirty(mat);
                }
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = $"ShaderRef_{i}";
                quad.transform.SetParent(holder.transform, false);
                quad.GetComponent<Renderer>().sharedMaterial = mat;
            }
            PrefabUtility.SaveAsPrefabAsset(holder, ShaderKeeperPrefabPath);
            UnityEngine.Object.DestroyImmediate(holder);
        }

        [MenuItem("AceRally/2. Run Logic & Network Self-Verification")]
        public static void RunSelfVerification()
        {
            Debug.Log("[ACE_RALLY_VERIFY] Starting headless verification...");

            // 1. Camera-ray ground aiming verification for BOTH Host (+Z) and Client (-Z)
            VerifyGroundAiming();

            // 2. Ballistic physics & court rule separation (NET / IN / OUT_LONG / OUT_WIDE / Slice / Lob / Serve)
            VerifyBallisticsAndRules();

            // 3. Full-depth WASD clamping bounds for P0 and mirrored P1
            VerifyDepthMovementBounds();

            // 4. NetProtocol binary round-trip encoding/decoding
            VerifyProtocolRoundTrip();

            // 5. Real loopback TCP Host <-> Client connection & packet exchange
            VerifyLoopbackTcp();

            Debug.Log("[ACE_RALLY_VERIFY] ALL PASSED");
        }

        private static void VerifyGroundAiming()
        {
            var camGo = new GameObject("VerifyCam");
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 46f;
            cam.pixelRect = new Rect(0, 0, 1280, 720);

            try
            {
                // Host (+Z)
                cam.transform.position = new Vector3(0f, 9.2f, -19.8f);
                cam.transform.LookAt(new Vector3(0f, 0.8f, 3.5f));
                Vector3 hostOrigin = new Vector3(0f, 0f, -11.5f);

                Vector3 centerScreen = cam.WorldToScreenPoint(new Vector3(0f, 0f, 8f));
                Vector2 aimFwd = SwipeShotCalculator.ComputeGroundAimDirection(cam, hostOrigin, centerScreen, 1f, out _);
                Assert(aimFwd.y > 0.98f && Mathf.Abs(aimFwd.x) < 0.08f, $"Host forward aim wrong: {aimFwd}");

                // Point far RIGHT outside sideline (x = +10) -> must NOT clamp!
                Vector3 wideScreen = cam.WorldToScreenPoint(new Vector3(10f, 0f, 6f));
                Vector2 aimWide = SwipeShotCalculator.ComputeGroundAimDirection(cam, hostOrigin, wideScreen, 1f, out Vector3 wideTarget);
                Assert(aimWide.x > 0.45f && wideTarget.x > 9.0f, $"Host wide aim clamped or wrong: dir={aimWide}, target={wideTarget}");

                // Client (-Z mirrored camera)
                cam.transform.position = new Vector3(0f, 9.2f, 19.8f);
                cam.transform.LookAt(new Vector3(0f, 0.8f, -3.5f));
                Vector3 clientOrigin = new Vector3(0f, 0f, 11.5f);

                Vector3 clientFwdScreen = cam.WorldToScreenPoint(new Vector3(0f, 0f, -8f));
                Vector2 cFwd = SwipeShotCalculator.ComputeGroundAimDirection(cam, clientOrigin, clientFwdScreen, -1f, out _);
                Assert(cFwd.y < -0.98f && Mathf.Abs(cFwd.x) < 0.08f, $"Client forward aim wrong: {cFwd}");

                // Screen-right for Client is world -X!
                Vector3 clientRightScreen = cam.WorldToScreenPoint(new Vector3(-10f, 0f, -6f));
                Vector2 cRight = SwipeShotCalculator.ComputeGroundAimDirection(cam, clientOrigin, clientRightScreen, -1f, out Vector3 cTarget);
                Assert(cRight.x < -0.45f && cTarget.x < -9.0f, $"Client screen-right aim wrong: dir={cRight}, target={cTarget}");

                Debug.Log($"[ACE_RALLY_VERIFY] Ground aiming OK (HostFwd={aimFwd}, HostWide={aimWide}, ClientFwd={cFwd}, ClientRight={cRight})");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void VerifyBallisticsAndRules()
        {
            Vector3 pPos = new Vector3(0f, 0f, -11.5f);
            Vector3 cPos = new Vector3(0f, 1.0f, -11.5f);

            // Weak Drive hits net
            var weak = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 0.16f, ShotType.Drive, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(cPos, weak.launchVelocity, weak.topspin, out Vector3 wEnd, out bool wNet, out _);
            Assert(wNet || wEnd.z < 0f, $"Weak drive should hit net or stay short: hitNet={wNet}, end={wEnd}");

            // Mid-power Drive lands IN
            var mid = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 0.62f, ShotType.Drive, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(cPos, mid.launchVelocity, mid.topspin, out Vector3 mEnd, out bool mNet, out _);
            Assert(!mNet && mEnd.z > 1f && mEnd.z < CourtConstants.CourtHalfLength && Mathf.Abs(mEnd.x) < CourtConstants.SinglesHalfWidth,
                $"Mid drive should land IN: hitNet={mNet}, end={mEnd}");

            // Overcharged Drive sails OUT LONG!
            var hard = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 1.18f, ShotType.Drive, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(cPos, hard.launchVelocity, hard.topspin, out Vector3 hEnd, out bool hNet, out _);
            Assert(!hNet && hEnd.z > CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity,
                $"Overcharged drive should go OUT LONG: hitNet={hNet}, end={hEnd}");

            // Wide aim Drive goes OUT WIDE!
            Vector2 wideDir = new Vector2(Mathf.Sin(35f * Mathf.Deg2Rad), Mathf.Cos(35f * Mathf.Deg2Rad));
            var wide = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, wideDir, 0.70f, ShotType.Drive, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(cPos, wide.launchVelocity, wide.topspin, out Vector3 wdEnd, out bool wdNet, out _);
            Assert(!wdNet && Mathf.Abs(wdEnd.x) > CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity,
                $"Wide 35-deg drive should go OUT WIDE: hitNet={wdNet}, end={wdEnd}");

            // Slice stays lower/shorter than Lob
            var slice = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 0.60f, ShotType.Slice, false);
            var lob = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 0.65f, ShotType.Lob, false);
            Assert(lob.launchVelocity.y > slice.launchVelocity.y + 3.0f && slice.topspin < 0f,
                $"Lob/Slice physics mismatch: lobVy={lob.launchVelocity.y}, sliceVy={slice.launchVelocity.y}, sliceSpin={slice.topspin}");

            // Serve checks (P0 Deuce side x=+1.8, z=-12.1 -> target diagonal box x in [-4.115,0], z in [0,6.4])
            Vector3 sPlayer = new Vector3(1.8f, 0f, -12.1f);
            Vector3 sContact = new Vector3(1.8f, 2.55f, -11.9f);
            Vector2 diagAim = new Vector2(-2.1f - 1.8f, 4.2f - (-11.9f)).normalized;

            var sGood = SwipeShotCalculator.CalculateShot(sContact, sPlayer, 1f, diagAim, 0.75f, ShotType.Serve, true, 0.6f);
            BallPhysics.SimulateUntilFirstBounceOrNet(sContact, sGood.launchVelocity, sGood.topspin, out Vector3 sgEnd, out bool sgNet, out _);
            Assert(!sgNet && TennisMatchManager.IsPointInServiceBox(sgEnd, 0, true),
                $"Good diagonal serve should land IN box: hitNet={sgNet}, end={sgEnd}");

            var sWeak = SwipeShotCalculator.CalculateShot(sContact, sPlayer, 1f, diagAim, 0.35f, ShotType.Serve, true, 0.6f);
            BallPhysics.SimulateUntilFirstBounceOrNet(sContact, sWeak.launchVelocity, sWeak.topspin, out Vector3 swEnd, out bool swNet, out _);
            Assert(swNet || !TennisMatchManager.IsPointInServiceBox(swEnd, 0, true),
                $"Weak serve should fault: hitNet={swNet}, end={swEnd}");

            var sHard = SwipeShotCalculator.CalculateShot(sContact, sPlayer, 1f, diagAim, 1.18f, ShotType.Serve, true, 0.6f);
            BallPhysics.SimulateUntilFirstBounceOrNet(sContact, sHard.launchVelocity, sHard.topspin, out Vector3 shEnd, out bool shNet, out _);
            Assert(!shNet && !TennisMatchManager.IsPointInServiceBox(shEnd, 0, true),
                $"Overpowered serve should fault LONG: hitNet={shNet}, end={shEnd}");

            var sWrongBox = SwipeShotCalculator.CalculateShot(sContact, sPlayer, 1f, new Vector2(0f, 1f), 0.75f, ShotType.Serve, true, 0.6f);
            BallPhysics.SimulateUntilFirstBounceOrNet(sContact, sWrongBox.launchVelocity, sWrongBox.topspin, out Vector3 sbEnd, out bool sbNet, out _);
            Assert(!sbNet && !TennisMatchManager.IsPointInServiceBox(sbEnd, 0, true),
                $"Straight serve from deuce side should fault wrong box: end={sbEnd}");

            // P1: Apex Sweet-Spot Serve boost (faster by >6 km/h AND dips inside diagonal box!)
            var sApex = SwipeShotCalculator.CalculateShot(sContact, sPlayer, 1f, diagAim, 0.75f, ShotType.Serve, true, 1.0f);
            BallPhysics.SimulateUntilFirstBounceOrNet(sContact, sApex.launchVelocity, sApex.topspin, out Vector3 saEnd, out bool saNet, out _);
            Assert(sApex.speedKmh > sGood.speedKmh + 6f && !saNet && TennisMatchManager.IsPointInServiceBox(saEnd, 0, true),
                $"Apex serve should be faster and land IN box: good={sGood.speedKmh:F1}km/h, apex={sApex.speedKmh:F1}km/h, hitNet={saNet}, end={saEnd}");

            // P1: Mid-court soft Slice acts as Drop Shot (clears net, lands short inside service box) while overcharged baseline Slice still goes long!
            Vector3 dropContact = new Vector3(0f, 1.0f, -5.5f);
            Vector3 dropPlayer = new Vector3(0f, 0f, -5.5f);
            var dropShot = SwipeShotCalculator.CalculateShot(dropContact, dropPlayer, 1f, new Vector2(0f, 1f), 0.26f, ShotType.Slice, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(dropContact, dropShot.launchVelocity, dropShot.topspin, out Vector3 dsEnd, out bool dsNet, out _);
            Assert(!dsNet && dsEnd.z > 0.2f && dsEnd.z < CourtConstants.ServiceLineZ,
                $"Drop shot should clear net and land short inside service box: hitNet={dsNet}, end={dsEnd}");

            var sliceHard = SwipeShotCalculator.CalculateShot(cPos, pPos, 1f, new Vector2(0f, 1f), 1.18f, ShotType.Slice, false);
            BallPhysics.SimulateUntilFirstBounceOrNet(cPos, sliceHard.launchVelocity, sliceHard.topspin, out Vector3 slEnd, out bool slNet, out _);
            Assert(!slNet && slEnd.z > CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity,
                $"Overcharged baseline slice should still go OUT LONG: hitNet={slNet}, end={slEnd}");

            Debug.Log($"[ACE_RALLY_VERIFY] Ballistics OK (weakNet={wNet}, mid={mEnd}, hard={hEnd}, wide={wdEnd}, serveGood={sgEnd}/{sGood.speedKmh:F0}kmh, serveApex={saEnd}/{sApex.speedKmh:F0}kmh, drop={dsEnd}, sliceHard={slEnd})");
        }

        private static void VerifyDepthMovementBounds()
        {
            Vector3 p0Net = TennisPlayerController.ClampCourtPosition(new Vector3(0f, 0f, 5f), -1f);
            Vector3 p0Back = TennisPlayerController.ClampCourtPosition(new Vector3(0f, 0f, -25f), -1f);
            Assert(Mathf.Abs(p0Net.z - (-CourtConstants.PlayerMinZFromNet)) < 0.01f, $"P0 net clamp wrong: {p0Net}");
            Assert(Mathf.Abs(p0Back.z - (-CourtConstants.PlayerMaxZFromNet)) < 0.01f, $"P0 back clamp wrong: {p0Back}");

            Vector3 p1Net = TennisPlayerController.ClampCourtPosition(new Vector3(0f, 0f, -5f), 1f);
            Vector3 p1Back = TennisPlayerController.ClampCourtPosition(new Vector3(0f, 0f, 25f), 1f);
            Assert(Mathf.Abs(p1Net.z - CourtConstants.PlayerMinZFromNet) < 0.01f, $"P1 net clamp wrong: {p1Net}");
            Assert(Mathf.Abs(p1Back.z - CourtConstants.PlayerMaxZFromNet) < 0.01f, $"P1 back clamp wrong: {p1Back}");

            Debug.Log("[ACE_RALLY_VERIFY] Full-depth WASD bounds OK");
        }

        private static void VerifyProtocolRoundTrip()
        {
            var snap = new StateSnapshotMessage
            {
                tick = 42,
                phase = MatchPhase.InRally,
                phaseTimer = 1.25f,
                p0Pos = new Vector3(1.5f, 0f, -10.2f),
                p0Sliding = true,
                p1Pos = new Vector3(-2.1f, 0f, 11.4f),
                p1Sliding = false,
                ballPos = new Vector3(0.4f, 2.1f, 3.3f),
                ballVel = new Vector3(-4f, 5f, 18f),
                ballTopspin = 0.85f,
                ballActive = true,
                ballLastHitter = 0,
                rallyHitCount = 7
            };
            snap.score.Reset(MatchFormat.StandardBestOf3Games, 1);
            snap.score.p0Points = 3;
            snap.score.p1Games = 2;

            byte[] framed = NetProtocol.EncodeStateSnapshot(snap);
            using (var ms = new MemoryStream(framed, 4, framed.Length - 4))
            using (var br = new BinaryReader(ms))
            {
                var pt = (PacketType)br.ReadByte();
                Assert(pt == PacketType.StateSnapshot, $"Wrong packet type: {pt}");
                var dec = NetProtocol.DecodeStateSnapshot(br);
                Assert(dec.tick == 42 && dec.score.p0Points == 3 && dec.score.p1Games == 2 && dec.p0Sliding && !dec.p1Sliding && Vector3.Distance(dec.ballPos, snap.ballPos) < 1e-4f,
                    "StateSnapshot round-trip mismatch");
            }

            var ci = new ClientInputMessage { posX = -2.2f, posZ = 9.5f, velX = 6.1f, velZ = -1.2f, isCharging = true, isServingToss = false, isSliding = true };
            byte[] cif = NetProtocol.EncodeClientInput(ci);
            using (var ms = new MemoryStream(cif, 4, cif.Length - 4))
            using (var br = new BinaryReader(ms))
            {
                Assert((PacketType)br.ReadByte() == PacketType.ClientInput, "ClientInput type mismatch");
                var dec = NetProtocol.DecodeClientInput(br);
                Assert(dec.isSliding && dec.isCharging && Mathf.Abs(dec.posX - (-2.2f)) < 1e-4f, "ClientInput round-trip mismatch");
            }

            var cmd = new SwipeShotCommand { worldAimDirXZ = new Vector2(-0.35f, 0.93f), rawPower = 0.82f, shotType = ShotType.Lob, tossHeightNorm = 0.7f };
            byte[] cf = NetProtocol.EncodeClientSwipe(cmd);
            using (var ms = new MemoryStream(cf, 4, cf.Length - 4))
            using (var br = new BinaryReader(ms))
            {
                Assert((PacketType)br.ReadByte() == PacketType.ClientSwipe, "ClientSwipe type mismatch");
                var dec = NetProtocol.DecodeClientSwipe(br);
                Assert(dec.shotType == ShotType.Lob && Mathf.Abs(dec.rawPower - 0.82f) < 1e-4f, "ClientSwipe mismatch");
            }

            Debug.Log("[ACE_RALLY_VERIFY] NetProtocol round-trip OK");
        }

        private static void VerifyLoopbackTcp()
        {
            const int testPort = 47798;
            var hostGo = new GameObject("VerifyHost");
            var clientGo = new GameObject("VerifyClient");
            var host = hostGo.AddComponent<LanNetworkManager>();
            var client = clientGo.AddComponent<LanNetworkManager>();

            try
            {
                bool gotHelloOnHost = false;
                bool gotStartOnClient = false;

                host.OnPacketReceived += (t, br) =>
                {
                    if (t == PacketType.Hello) gotHelloOnHost = true;
                };
                client.OnPacketReceived += (t, br) =>
                {
                    if (t == PacketType.MatchStart)
                    {
                        var m = NetProtocol.DecodeMatchStart(br);
                        gotStartOnClient = (m.format == MatchFormat.Tiebreak7 && m.roomName == "VERIFY_ROOM");
                    }
                };

                host.StartHost(testPort);
                client.ConnectToHost("127.0.0.1", testPort, 3.0f);

                var deadline = DateTime.UtcNow.AddSeconds(3.0);
                while (DateTime.UtcNow < deadline && (!host.IsConnected || !client.IsConnected))
                {
                    host.PollMessages();
                    client.PollMessages();
                    Thread.Sleep(20);
                }
                Assert(host.IsConnected && client.IsConnected, $"Loopback TCP connect failed: host={host.IsConnected}, client={client.IsConnected}");

                host.SendRaw(NetProtocol.EncodeMatchStart(new MatchStartMessage
                {
                    format = MatchFormat.Tiebreak7,
                    initialServer = 0,
                    roomName = "VERIFY_ROOM"
                }));

                deadline = DateTime.UtcNow.AddSeconds(2.0);
                while (DateTime.UtcNow < deadline && (!gotHelloOnHost || !gotStartOnClient))
                {
                    host.PollMessages();
                    client.PollMessages();
                    Thread.Sleep(20);
                }
                Assert(gotHelloOnHost && gotStartOnClient, $"Loopback TCP packet exchange failed: hello={gotHelloOnHost}, start={gotStartOnClient}");
                Debug.Log("[ACE_RALLY_VERIFY] Loopback TCP handshake & packet exchange OK");
            }
            finally
            {
                host.Disconnect(false);
                client.Disconnect(false);
                UnityEngine.Object.DestroyImmediate(hostGo);
                UnityEngine.Object.DestroyImmediate(clientGo);
            }
        }

        [MenuItem("AceRally/3. Build Windows Standalone (Win64)")]
        public static void BuildWindowsPlayer()
        {
            SetupSceneAndBuildSettings();
            Directory.CreateDirectory("Builds/Win64");

            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildExePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(opts);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                throw new Exception($"[ACE_RALLY_BUILD] Build failed: {report.summary.result}, errors={report.summary.totalErrors}");
            }
            Debug.Log($"[ACE_RALLY_BUILD] SUCCEEDED -> {Path.GetFullPath(BuildExePath)} ({report.summary.totalSize} bytes)");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[ACE_RALLY_VERIFY_FAIL] {msg}");
        }
    }
}
