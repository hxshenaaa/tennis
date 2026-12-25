using AceRally.Audio;
using AceRally.Gameplay;
using AceRally.InputSystemLocal;
using AceRally.Network;
using AceRally.Physics;
using AceRally.UI;
using AceRally.Visuals;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AceRally.Core
{
    /// <summary>
    /// Root scene bootstrapper: immediately launches onto the live sunset coastal 3D court
    /// with full audio, camera, input, physics, AI, LAN discovery/TCP, and procedural HUD wired.
    /// </summary>
    public class AceRallyBootstrap : MonoBehaviour
    {
        private static bool _initialized;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureBootstrapperExists()
        {
            if (FindObjectOfType<AceRallyBootstrap>() == null)
            {
                var root = new GameObject("AceRallyRoot");
                root.AddComponent<AceRallyBootstrap>();
            }
        }

        private void Awake()
        {
            if (_initialized) return;
            _initialized = true;

            // Critical for testing two standalone LAN windows side by side on one desktop!
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = 120;

            EnsureEventSystem();

            // Build sunset coastal clay stadium
            var courtObj = new GameObject("CourtArena");
            courtObj.transform.SetParent(transform, false);
            var court = courtObj.AddComponent<CourtSceneBuilder>();
            court.BuildCourt();

            // Camera
            var camObj = Camera.main != null ? Camera.main.gameObject : new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            if (camObj.GetComponent<AudioListener>() == null) camObj.AddComponent<AudioListener>();
            var cameraCtrl = camObj.GetComponent<CameraController>() ?? camObj.AddComponent<CameraController>();

            // Audio
            var audioObj = new GameObject("AudioSystem");
            audioObj.transform.SetParent(transform, false);
            var audioSys = audioObj.AddComponent<ProceduralTennisAudio>();

            // Ball physics + visuals
            var ballObj = new GameObject("TennisBall");
            ballObj.transform.SetParent(transform, false);
            var ballPhysics = ballObj.AddComponent<BallPhysics>();
            var ballVisual = ballObj.AddComponent<BallVisualController>();

            // Players (P0 South Blue/White, P1 North Red/White)
            var p0 = CreatePlayer("Player0_Host", 0, new Color(0.12f, 0.42f, 0.90f), new Color(0.10f, 0.16f, 0.34f), new Color(0.96f, 0.96f, 0.98f), true);
            var p1 = CreatePlayer("Player1_Client", 1, new Color(0.90f, 0.24f, 0.22f), new Color(0.18f, 0.18f, 0.24f), new Color(0.98f, 0.88f, 0.28f), false);

            // AI, Input, Networking
            var ai = gameObject.AddComponent<TennisAIController>();
            var input = gameObject.AddComponent<SwipeInputController>();
            var discovery = gameObject.AddComponent<LanDiscovery>();
            var net = gameObject.AddComponent<LanNetworkManager>();
            var match = gameObject.AddComponent<TennisMatchManager>();

            input.Initialize(
                cameraCtrl.Cam,
                () => match.GetLocalPlayer() != null ? match.GetLocalPlayer().Position : Vector3.zero,
                () => match.GetLocalPlayer() != null ? match.GetLocalPlayer().ForwardZSign : 1f,
                () => match.CanLocalSwingInput(),
                () => match.Phase == MatchPhase.ServeReady && match.IsLocalServer());

            match.Initialize(ballPhysics, ballVisual, court, cameraCtrl, p0, p1, ai, input, discovery, net, audioSys);

            // HUD
            var hudObj = new GameObject("GameHUD");
            var hud = hudObj.AddComponent<GameHUD>();
            hud.Initialize(match, input, discovery, net, audioSys);

            // CLI-gated automated live playtest & dual-process LAN test recorder (zero overhead in normal play).
            if (PlaytestRecorder.TryGetCliMode(out PlaytestMode recMode, out string recordDir))
            {
                var rec = gameObject.AddComponent<PlaytestRecorder>();
                rec.Initialize(recMode, match, input, p0, p1, ballPhysics, cameraCtrl.Cam, discovery, net, recordDir, hud);
            }
        }

        private TennisPlayerController CreatePlayer(string objName, int index, Color shirt, Color shorts, Color cap, bool isPrimaryLocalVisual)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var visual = go.AddComponent<StylizedCharacterVisual>();
            visual.Build(shirt, shorts, cap, isPrimaryLocalVisual);
            var ctrl = go.AddComponent<TennisPlayerController>();
            ctrl.Initialize(index, visual);
            return ctrl;
        }

        private static void EnsureEventSystem()
        {
            if (FindObjectOfType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }
        }

        private void OnDestroy()
        {
            _initialized = false;
        }
    }
}
