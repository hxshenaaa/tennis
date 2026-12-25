using System.Collections.Generic;
using AceRally.Audio;
using AceRally.Core;
using AceRally.Gameplay;
using AceRally.InputSystemLocal;
using AceRally.Network;
using AceRally.Visuals;
using UnityEngine;
using UnityEngine.UI;

namespace AceRally.UI
{
    /// <summary>
    /// Procedural UnityEngine.UI HUD with crisp Chinese OS font rendering.
    /// Direct-to-court minimalist overlay: live 3D court fills the screen immediately on launch.
    /// All non-interactive overlays have raycastTarget = false so charging swings is never blocked.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        private TennisMatchManager _match;
        private SwipeInputController _input;
        private LanDiscovery _discovery;
        private LanNetworkManager _net;
        private ProceduralTennisAudio _audio;
        private Font _font;
        private Sprite _roundedSprite;

        private enum SubPanel { Main, HostWait, JoinList, Controls }
        private SubPanel _subPanel = SubPanel.Main;

        // UI references
        private GameObject _titleScreenRoot;
        private RectTransform _heroHeaderRt;
        private Vector2 _heroHeaderBasePos = new Vector2(0f, -20f);
        private GameObject _menuCard;
        private GameObject _mainButtonsGroup;
        private GameObject _hostPanel;
        private GameObject _joinPanel;
        private GameObject _controlsBackdrop;
        private GameObject _inMatchHud;

        private Button _fmtTiebreakBtn;
        private Button _fmtStandardBtn;
        private Button _titleFootworkBtn;
        private Text _titleFootworkBtnText;
        private Text _hostFormatBadgeText;
        private Text _hostIpText;
        private Text _hostStatusText;
        private InputField _ipInput;
        private Text _joinStatusText;
        private Transform _roomListRoot;
        private readonly List<GameObject> _roomButtons = new List<GameObject>();
        private float _roomRefreshTimer;
        private float _waitDotsTimer;

        // Scoreboard
        private Text _p0ScoreText;
        private Text _p1ScoreText;
        private Text _p0GamesText;
        private Text _p1GamesText;
        private Text _p0ServeDot;
        private Text _p1ServeDot;
        private Text _metaBadgeText;
        private Text _footworkBtnText;

        // Charge Bar
        private GameObject _chargeBarRoot;
        private Image _chargeFill;
        private Text _chargeLabel;

        // Telemetry & callout
        private Text _telemetryText;
        private GameObject _calloutBannerBg;
        private Text _calloutText;
        private string _lastCalloutShown = string.Empty;
        private float _calloutAnimTimer;
        private GameObject _rematchBtnObj;
        private Text _rematchBtnText;

        public void Initialize(
            TennisMatchManager match,
            SwipeInputController input,
            LanDiscovery discovery,
            LanNetworkManager net,
            ProceduralTennisAudio audio = null)
        {
            _match = match;
            _input = input;
            _discovery = discovery;
            _net = net;
            _audio = audio;

            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 24);
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _roundedSprite = ProceduralMeshFactory.CreateRoundedRectSprite(64, 14);

            BuildCanvas();

            _match.OnStateChanged += RefreshStateVisibility;
            _match.OnConnectionError += err =>
            {
                if (_joinStatusText != null) _joinStatusText.text = err;
                _subPanel = SubPanel.Main;
                RefreshStateVisibility();
            };

            RefreshStateVisibility();
        }

        public void OpenControlsPanel()
        {
            _subPanel = SubPanel.Controls;
            RefreshStateVisibility();
        }

        public void OpenJoinPanelForDemo()
        {
            _subPanel = SubPanel.JoinList;
            _match?.OpenJoinPanel();
            RefreshStateVisibility();
        }

        public void CloseSubPanels()
        {
            _match?.CloseJoinPanel();
            _subPanel = SubPanel.Main;
            RefreshStateVisibility();
        }

        private void BuildCanvas()
        {
            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            BuildTopScoreboard();
            BuildTopRightUtility();
            BuildBottomHud();
            BuildCalloutAndRematch();
            BuildTitleScreen();
        }

        private void BuildTopScoreboard()
        {
            _inMatchHud = new GameObject("InMatchHUD", typeof(RectTransform));
            _inMatchHud.transform.SetParent(transform, false);
            var fullRt = _inMatchHud.GetComponent<RectTransform>();
            fullRt.anchorMin = Vector2.zero;
            fullRt.anchorMax = Vector2.one;
            fullRt.offsetMin = Vector2.zero;
            fullRt.offsetMax = Vector2.zero;

            var board = CreatePanel("Scoreboard", _inMatchHud.transform, new Color(0.06f, 0.14f, 0.16f, 0.84f), false);
            SetRect(board, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -18f), new Vector2(360f, 82f));

            // Row 0: Local / P0
            _p0ServeDot = CreateText("P0Serve", board.transform, "●", 18, new Color(1f, 0.9f, 0.2f), TextAnchor.MiddleCenter);
            SetRect(_p0ServeDot.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(8, -10), new Vector2(24, 28));

            var p0Name = CreateText("P0Name", board.transform, "我方", 20, new Color(0.45f, 0.82f, 1f), TextAnchor.MiddleLeft);
            SetRect(p0Name.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -8), new Vector2(110, 30));

            _p0GamesText = CreateText("P0Games", board.transform, "0局", 16, new Color(0.82f, 0.90f, 0.92f), TextAnchor.MiddleCenter);
            SetRect(_p0GamesText.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(160, -9), new Vector2(56, 28));

            _p0ScoreText = CreateText("P0Score", board.transform, "0", 24, Color.white, TextAnchor.MiddleCenter);
            SetRect(_p0ScoreText.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(226, -7), new Vector2(60, 32));

            // Row 1: Opponent / P1
            _p1ServeDot = CreateText("P1Serve", board.transform, "", 18, new Color(1f, 0.9f, 0.2f), TextAnchor.MiddleCenter);
            SetRect(_p1ServeDot.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(8, -44), new Vector2(24, 28));

            var p1Name = CreateText("P1Name", board.transform, "对手", 20, new Color(1f, 0.56f, 0.50f), TextAnchor.MiddleLeft);
            SetRect(p1Name.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -42), new Vector2(110, 30));

            _p1GamesText = CreateText("P1Games", board.transform, "0局", 16, new Color(0.82f, 0.90f, 0.92f), TextAnchor.MiddleCenter);
            SetRect(_p1GamesText.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(160, -43), new Vector2(56, 28));

            _p1ScoreText = CreateText("P1Score", board.transform, "0", 24, Color.white, TextAnchor.MiddleCenter);
            SetRect(_p1ScoreText.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(226, -41), new Vector2(60, 32));

            _metaBadgeText = CreateText("MetaBadge", board.transform, "抢七\n1发", 13, new Color(1f, 0.90f, 0.55f), TextAnchor.MiddleCenter);
            SetRect(_metaBadgeText.gameObject, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-8, 0), new Vector2(66, 68));
        }

        private void BuildTopRightUtility()
        {
            var bar = new GameObject("TopRightBar", typeof(RectTransform));
            bar.transform.SetParent(_inMatchHud.transform, false);
            SetRect(bar, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-20, -18), new Vector2(370, 40));

            var fwBtn = CreateButton("FootworkBtn", bar.transform, "辅助跑位: 关", new Color(0.12f, 0.28f, 0.30f, 0.88f), 14, () => _match.ToggleAutoFootwork());
            SetRect(fwBtn.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0), new Vector2(160, 36));
            _footworkBtnText = fwBtn.GetComponentInChildren<Text>();

            var restartBtn = CreateButton("RestartBtn", bar.transform, "重开", new Color(0.18f, 0.42f, 0.38f, 0.90f), 14, () => _match.RequestRematch());
            SetRect(restartBtn.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(170, 0), new Vector2(88, 36));

            var backBtn = CreateButton("BackBtn", bar.transform, "返回", new Color(0.55f, 0.22f, 0.20f, 0.90f), 14, () =>
            {
                _subPanel = SubPanel.Main;
                _match.ReturnToMenu();
            });
            SetRect(backBtn.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(268, 0), new Vector2(92, 36));
        }

        private void BuildBottomHud()
        {
            // Player-adjacent Floating Diegetic Charge Gauge (left-pivoted to the right of player's shoulder!)
            _chargeBarRoot = CreatePanel("ChargeBarRoot", _inMatchHud.transform, new Color(0.05f, 0.10f, 0.12f, 0.84f), false);
            SetRect(_chargeBarRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(138f, 20f));

            var fillBg = CreatePanel("ChargeBg", _chargeBarRoot.transform, new Color(0.16f, 0.20f, 0.22f, 0.96f), false);
            SetRect(fillBg, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(126f, 10f));

            var fillGo = CreatePanel("ChargeFill", fillBg.transform, new Color(0.28f, 1f, 0.45f, 1f), false);
            _chargeFill = fillGo.GetComponent<Image>();
            var frt = fillGo.GetComponent<RectTransform>();
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(0.5f, 1f);
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;

            // Overcharge warning tick
            var tickOver = CreatePanel("OverchargeTick", fillBg.transform, new Color(1f, 0.22f, 0.20f, 0.95f), false);
            float overFrac = Mathf.InverseLerp(CourtConstants.ChargeMinPower, CourtConstants.ChargeMaxPower, CourtConstants.ChargeOverchargeThreshold);
            var trt = tickOver.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(overFrac, 0f);
            trt.anchorMax = new Vector2(overFrac + 0.022f, 1f);
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            _chargeLabel = CreateText("ChargeLabel", _chargeBarRoot.transform, "上旋 0%", 13, Color.white, TextAnchor.MiddleCenter);
            var cOutline = _chargeLabel.gameObject.AddComponent<Outline>();
            cOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            cOutline.effectDistance = new Vector2(1f, -1f);
            SetRect(_chargeLabel.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(170f, 20f));
            _chargeBarRoot.SetActive(false);

            // Bottom-left telemetry pill
            var telPanel = CreatePanel("TelemetryPanel", _inMatchHud.transform, new Color(0.05f, 0.12f, 0.14f, 0.72f), false);
            SetRect(telPanel, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 12f), new Vector2(340f, 30f));
            _telemetryText = CreateText("TelemetryText", telPanel.transform, "等待击球...", 14, new Color(0.92f, 0.96f, 0.95f), TextAnchor.MiddleLeft);
            SetRect(_telemetryText.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _telemetryText.rectTransform.offsetMin = new Vector2(10f, 0f);
            _telemetryText.rectTransform.offsetMax = new Vector2(-10f, 0f);

            // Bottom-right controls hint
            var hintPanel = CreatePanel("HintPanel", _inMatchHud.transform, new Color(0.05f, 0.12f, 0.14f, 0.72f), false);
            SetRect(hintPanel, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-18f, 12f), new Vector2(790f, 30f));
            var hintText = CreateText(
                "HintText",
                hintPanel.transform,
                "WASD: 跑位 | Space: 红土滑步 | 鼠标瞄准 | 左键蓄力: 上旋/发球 | 右键: 切球/放小球 | Shift+左键: 高吊",
                13,
                new Color(0.95f, 0.95f, 0.90f),
                TextAnchor.MiddleCenter);
            SetRect(hintText.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        }

        private void BuildCalloutAndRematch()
        {
            _calloutBannerBg = CreatePanel("CalloutAceRibbon", transform, new Color(0.24f, 0.14f, 0.02f, 0.84f), false);
            SetRect(_calloutBannerBg, new Vector2(0.5f, 0.74f), new Vector2(0.5f, 0.74f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(460f, 68f));
            _calloutBannerBg.SetActive(false);

            _calloutText = CreateText("CalloutText", transform, "", 40, new Color(1f, 0.92f, 0.3f), TextAnchor.MiddleCenter);
            SetRect(_calloutText.gameObject, new Vector2(0.5f, 0.74f), new Vector2(0.5f, 0.74f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760f, 80f));
            var outline = _calloutText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.78f);
            outline.effectDistance = new Vector2(2f, -2f);

            var rematchBtn = CreateButton("RematchBtn", transform, "再来一局", new Color(0.14f, 0.68f, 0.42f, 0.96f), 22, () => _match.RequestRematch());
            SetRect(rematchBtn.gameObject, new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(210f, 54f));
            _rematchBtnObj = rematchBtn.gameObject;
            _rematchBtnText = rematchBtn.GetComponentInChildren<Text>();
            _rematchBtnObj.SetActive(false);
        }

        private void BuildTitleScreen()
        {
            _titleScreenRoot = new GameObject("TitleScreenRoot", typeof(RectTransform));
            _titleScreenRoot.transform.SetParent(transform, false);
            var rootRt = _titleScreenRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            // Top & bottom atmospheric gradient scrims leaving the live 3D court wide open!
            var topScrim = new GameObject("TopScrim", typeof(RectTransform), typeof(RawImage));
            topScrim.transform.SetParent(_titleScreenRoot.transform, false);
            var tsImg = topScrim.GetComponent<RawImage>();
            tsImg.texture = ProceduralMeshFactory.CreateLinearGradientTexture(
                64, new Color(0.03f, 0.10f, 0.13f, 0.62f), new Color(0.03f, 0.10f, 0.13f, 0f));
            tsImg.raycastTarget = false;
            var tsRt = topScrim.GetComponent<RectTransform>();
            tsRt.anchorMin = new Vector2(0f, 1f);
            tsRt.anchorMax = new Vector2(1f, 1f);
            tsRt.pivot = new Vector2(0.5f, 1f);
            tsRt.anchoredPosition = Vector2.zero;
            tsRt.sizeDelta = new Vector2(0f, 195f);

            var botScrim = new GameObject("BottomScrim", typeof(RectTransform), typeof(RawImage));
            botScrim.transform.SetParent(_titleScreenRoot.transform, false);
            var bsImg = botScrim.GetComponent<RawImage>();
            bsImg.texture = ProceduralMeshFactory.CreateLinearGradientTexture(
                64, new Color(0.03f, 0.10f, 0.13f, 0f), new Color(0.03f, 0.10f, 0.13f, 0.72f));
            bsImg.raycastTarget = false;
            var bsRt = botScrim.GetComponent<RectTransform>();
            bsRt.anchorMin = new Vector2(0f, 0f);
            bsRt.anchorMax = new Vector2(1f, 0f);
            bsRt.pivot = new Vector2(0.5f, 0f);
            bsRt.anchoredPosition = Vector2.zero;
            bsRt.sizeDelta = new Vector2(0f, 245f);

            // Floating Hero Brand Header (gentle bob in Update)
            var hero = new GameObject("HeroBrandHeader", typeof(RectTransform));
            hero.transform.SetParent(_titleScreenRoot.transform, false);
            _heroHeaderRt = hero.GetComponent<RectTransform>();
            SetRect(hero, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), _heroHeaderBasePos, new Vector2(520f, 102f));

            var emblemGo = new GameObject("TitleEmblem", typeof(RectTransform), typeof(RawImage));
            emblemGo.transform.SetParent(hero.transform, false);
            var embImg = emblemGo.GetComponent<RawImage>();
            embImg.texture = ProceduralMeshFactory.CreateTitleEmblemTexture(128);
            embImg.raycastTarget = false;
            SetRect(emblemGo, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(74f, 74f));

            var titleTxt = CreateText("HeroTitle", hero.transform, "ACE RALLY", 54, new Color(1f, 0.89f, 0.30f), TextAnchor.MiddleLeft);
            titleTxt.fontStyle = FontStyle.Bold;
            var tOutline = titleTxt.gameObject.AddComponent<Outline>();
            tOutline.effectColor = new Color(0.05f, 0.12f, 0.14f, 0.90f);
            tOutline.effectDistance = new Vector2(2.5f, -2.5f);
            var tShadow = titleTxt.gameObject.AddComponent<Shadow>();
            tShadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            tShadow.effectDistance = new Vector2(0f, -5f);
            SetRect(titleTxt.gameObject, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(102f, 12f), new Vector2(410f, 64f));

            var badgeBg = CreatePanel("EditionBadge", hero.transform, new Color(0.04f, 0.18f, 0.21f, 0.88f), false);
            SetRect(badgeBg, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(104f, -30f), new Vector2(276f, 26f));
            var badgeTxt = CreateText("EditionLabel", badgeBg.transform, "局域网 3D 红土网球 · LAN EDITION", 13, new Color(1f, 0.88f, 0.42f), TextAnchor.MiddleCenter);
            badgeTxt.fontStyle = FontStyle.Bold;
            SetRect(badgeTxt.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // Lower-Center Glass Action Deck
            _menuCard = CreatePanel("ActionDeck", _titleScreenRoot.transform, new Color(0.035f, 0.11f, 0.125f, 0.88f), true);
            SetRect(_menuCard, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(668f, 212f));

            // 3px golden top accent bar
            var accentBar = new GameObject("GoldAccentBar", typeof(RectTransform), typeof(Image));
            accentBar.transform.SetParent(_menuCard.transform, false);
            var abImg = accentBar.GetComponent<Image>();
            abImg.color = new Color(1f, 0.84f, 0.24f, 0.92f);
            abImg.raycastTarget = false;
            SetRect(accentBar, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(636f, 3f));

            // Main buttons group
            _mainButtonsGroup = new GameObject("MainButtonsGroup", typeof(RectTransform));
            _mainButtonsGroup.transform.SetParent(_menuCard.transform, false);
            SetRect(_mainButtonsGroup, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // Compact settings row
            _fmtTiebreakBtn = CreateButton("FmtTiebreak", _mainButtonsGroup.transform, "抢七 (7分)", new Color(0.95f, 0.65f, 0.16f, 0.95f), 13, () =>
            {
                _match.SetFormat(MatchFormat.Tiebreak7);
                UpdateFormatPillColors();
            });
            SetRect(_fmtTiebreakBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-246f, -14f), new Vector2(112f, 30f));

            _fmtStandardBtn = CreateButton("FmtStandard", _mainButtonsGroup.transform, "标准局 (3局胜)", new Color(0.14f, 0.26f, 0.29f, 0.95f), 13, () =>
            {
                _match.SetFormat(MatchFormat.StandardBestOf3Games);
                UpdateFormatPillColors();
            });
            SetRect(_fmtStandardBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-122f, -14f), new Vector2(124f, 30f));

            _titleFootworkBtn = CreateButton("TitleFootworkBtn", _mainButtonsGroup.transform, "纯手动 WASD", new Color(0.14f, 0.28f, 0.30f, 0.95f), 13, () =>
            {
                _match.ToggleAutoFootwork();
                UpdateTitleFootworkLabel();
            });
            SetRect(_titleFootworkBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(16f, -14f), new Vector2(136f, 30f));
            _titleFootworkBtnText = _titleFootworkBtn.GetComponentInChildren<Text>();

            var guideBtn = CreateButton("ControlsBtn", _mainButtonsGroup.transform, "操作指南", new Color(0.19f, 0.36f, 0.44f, 0.96f), 13, () =>
            {
                _subPanel = SubPanel.Controls;
                RefreshStateVisibility();
            });
            SetRect(guideBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(144f, -14f), new Vector2(104f, 30f));

            var quitBtn = CreateButton("QuitBtn", _mainButtonsGroup.transform, "退出", new Color(0.48f, 0.20f, 0.20f, 0.94f), 13, () =>
            {
                Application.Quit();
            });
            SetRect(quitBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(254f, -14f), new Vector2(96f, 30f));

            // Primary Hero CTA
            var playBtn = CreateButton("PlayAIBtn", _mainButtonsGroup.transform, "", new Color(0.11f, 0.65f, 0.38f, 0.98f), 22, () => _match.StartOfflineAI());
            SetRect(playBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -58f), new Vector2(624f, 54f));
            var playLbl = CreateText("PlayHeroLabel", playBtn.transform, "立即开打 · 单人 vs AI", 22, Color.white, TextAnchor.MiddleCenter);
            playLbl.fontStyle = FontStyle.Bold;
            SetRect(playLbl.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(-18f, 0f), Vector2.zero);
            var keyBadge = CreatePanel("EnterBadge", playBtn.transform, new Color(1f, 1f, 1f, 0.20f), false);
            SetRect(keyBadge, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(108f, 26f));
            var keyBadgeTxt = CreateText("EnterBadgeText", keyBadge.transform, "Enter / Space", 12, Color.white, TextAnchor.MiddleCenter);
            SetRect(keyBadgeTxt.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // Secondary LAN Row
            var hostBtn = CreateButton("HostBtn", _mainButtonsGroup.transform, "", new Color(0.12f, 0.47f, 0.82f, 0.97f), 18, () =>
            {
                _subPanel = SubPanel.HostWait;
                _match.StartLanHost("Ace Rally 房间");
                RefreshStateVisibility();
            });
            SetRect(hostBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-160f, -126f), new Vector2(304f, 56f));
            var hostTitle = CreateText("HostMainTxt", hostBtn.transform, "创建局域网房间", 18, Color.white, TextAnchor.MiddleCenter);
            hostTitle.fontStyle = FontStyle.Bold;
            SetRect(hostTitle.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(280f, 26f));
            var hostSub = CreateText("HostSubTxt", hostBtn.transform, "房主视角 · UDP 自动广播", 11, new Color(0.84f, 0.94f, 1f), TextAnchor.MiddleCenter);
            SetRect(hostSub.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -12f), new Vector2(280f, 18f));

            var joinBtn = CreateButton("JoinBtn", _mainButtonsGroup.transform, "", new Color(0.87f, 0.42f, 0.17f, 0.97f), 18, () =>
            {
                _subPanel = SubPanel.JoinList;
                _match.OpenJoinPanel();
                RefreshStateVisibility();
            });
            SetRect(joinBtn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(160f, -126f), new Vector2(304f, 56f));
            var joinTitle = CreateText("JoinMainTxt", joinBtn.transform, "加入局域网房间", 18, Color.white, TextAnchor.MiddleCenter);
            joinTitle.fontStyle = FontStyle.Bold;
            SetRect(joinTitle.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(280f, 26f));
            var joinSub = CreateText("JoinSubTxt", joinBtn.transform, "自动扫描 / 输入 IP 直连", 11, new Color(1f, 0.92f, 0.84f), TextAnchor.MiddleCenter);
            SetRect(joinSub.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -12f), new Vector2(280f, 18f));

            // Host waiting panel
            _hostPanel = new GameObject("HostPanel", typeof(RectTransform));
            _hostPanel.transform.SetParent(_menuCard.transform, false);
            SetRect(_hostPanel, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var hostFmtBg = CreatePanel("HostFormatBadge", _hostPanel.transform, new Color(0.14f, 0.42f, 0.38f, 0.92f), false);
            SetRect(hostFmtBg, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(210f, 28f));
            _hostFormatBadgeText = CreateText("HostFormatText", hostFmtBg.transform, "赛制: 抢七 (7分)", 13, new Color(1f, 0.92f, 0.52f), TextAnchor.MiddleCenter);
            SetRect(_hostFormatBadgeText.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            _hostIpText = CreateText("HostIpText", _hostPanel.transform, "本机 IP: ...", 20, new Color(0.52f, 0.96f, 0.72f), TextAnchor.MiddleCenter);
            _hostIpText.fontStyle = FontStyle.Bold;
            SetRect(_hostIpText.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 20f), new Vector2(620f, 34f));

            _hostStatusText = CreateText("HostStatus", _hostPanel.transform, "等待好友加入...", 15, Color.white, TextAnchor.MiddleCenter);
            SetRect(_hostStatusText.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -14f), new Vector2(620f, 26f));

            var hostTip = CreateText("HostTip", _hostPanel.transform, "正在 UDP 广播房间（本机双开直接点加入即可）", 12, new Color(0.76f, 0.88f, 0.90f), TextAnchor.MiddleCenter);
            SetRect(hostTip.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -38f), new Vector2(600f, 22f));

            var cancelHostBtn = CreateButton("CancelHost", _hostPanel.transform, "取消等待", new Color(0.60f, 0.24f, 0.22f, 0.95f), 15, () =>
            {
                _subPanel = SubPanel.Main;
                _match.ReturnToMenu();
                RefreshStateVisibility();
            });
            SetRect(cancelHostBtn.gameObject, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(180f, 40f));

            // Join panel
            _joinPanel = new GameObject("JoinPanel", typeof(RectTransform));
            _joinPanel.transform.SetParent(_menuCard.transform, false);
            SetRect(_joinPanel, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var joinHeader = CreateText("JoinHeader", _joinPanel.transform, "局域网房间扫描（UDP 47777）", 13, new Color(1f, 0.88f, 0.45f), TextAnchor.MiddleLeft);
            SetRect(joinHeader.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-142f, -14f), new Vector2(342f, 22f));

            var roomsContainer = CreatePanel("RoomsList", _joinPanel.transform, new Color(0.025f, 0.07f, 0.09f, 0.90f), true);
            SetRect(roomsContainer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-142f, 6f), new Vector2(342f, 118f));
            _roomListRoot = roomsContainer.transform;

            _joinStatusText = CreateText("JoinStatus", _joinPanel.transform, "正在扫描局域网房间...", 12, new Color(0.92f, 0.90f, 0.68f), TextAnchor.MiddleLeft);
            SetRect(_joinStatusText.gameObject, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-142f, 16f), new Vector2(342f, 24f));

            var directLabel = CreateText("DirectIpLabel", _joinPanel.transform, "或输入房主 IP 直连", 14, new Color(0.88f, 0.95f, 0.96f), TextAnchor.MiddleCenter);
            SetRect(directLabel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(178f, 44f), new Vector2(246f, 24f));

            _ipInput = CreateInputField("IpInput", _joinPanel.transform, "127.0.0.1");
            SetRect(_ipInput.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(178f, 8f), new Vector2(246f, 40f));

            var connectBtn = CreateButton("ConnectBtn", _joinPanel.transform, "直连该 IP", new Color(0.14f, 0.58f, 0.86f, 0.97f), 15, () =>
            {
                _match.JoinLanRoom(_ipInput.text, CourtConstants.GameTcpPort);
            });
            SetRect(connectBtn.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(118f, -44f), new Vector2(126f, 40f));

            var cancelJoinBtn = CreateButton("CancelJoin", _joinPanel.transform, "返回", new Color(0.56f, 0.24f, 0.22f, 0.96f), 15, () =>
            {
                _match.CloseJoinPanel();
                _subPanel = SubPanel.Main;
                _match.ReturnToMenu();
                RefreshStateVisibility();
            });
            SetRect(cancelJoinBtn.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(246f, -44f), new Vector2(110f, 40f));

            // Footer strip
            var footerLeft = CreateText("FooterLeft", _titleScreenRoot.transform, "ACE RALLY LAN · P1 红土手感版", 11, new Color(0.84f, 0.92f, 0.92f, 0.72f), TextAnchor.MiddleLeft);
            SetRect(footerLeft.gameObject, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 4f), new Vector2(360f, 18f));
            var footerRight = CreateText("FooterRight", _titleScreenRoot.transform, "支持局域网联机 · 本机双开可直接对战", 11, new Color(0.84f, 0.92f, 0.92f, 0.72f), TextAnchor.MiddleRight);
            SetRect(footerRight.gameObject, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-18f, 4f), new Vector2(360f, 18f));

            // Controls Guide modal overlay
            BuildControlsModal();
            UpdateFormatPillColors();
            UpdateTitleFootworkLabel();
        }

        private void BuildControlsModal()
        {
            _controlsBackdrop = new GameObject("ControlsBackdrop", typeof(RectTransform), typeof(Image));
            _controlsBackdrop.transform.SetParent(_titleScreenRoot.transform, false);
            var bdImg = _controlsBackdrop.GetComponent<Image>();
            bdImg.color = new Color(0.02f, 0.06f, 0.08f, 0.62f);
            bdImg.raycastTarget = true;
            var bdRt = _controlsBackdrop.GetComponent<RectTransform>();
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;

            var modal = CreatePanel("ControlsModal", _controlsBackdrop.transform, new Color(0.04f, 0.13f, 0.15f, 0.96f), true);
            SetRect(modal, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760f, 350f));

            var title = CreateText("ModalTitle", modal.transform, "操作指南 · 真实物理手感", 24, new Color(1f, 0.89f, 0.30f), TextAnchor.MiddleCenter);
            title.fontStyle = FontStyle.Bold;
            SetRect(title.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(680f, 36f));

            var divider = new GameObject("ModalDivider", typeof(RectTransform), typeof(Image));
            divider.transform.SetParent(modal.transform, false);
            divider.GetComponent<Image>().color = new Color(1f, 0.84f, 0.24f, 0.65f);
            divider.GetComponent<Image>().raycastTarget = false;
            SetRect(divider, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(692f, 2f));

            string[,] items =
            {
                { "WASD / 方向键", "全场自由跑位\n支持上网压迫与底线退防" },
                { "Space", "红土滑步冲刺\n+0.55m 救球范围 + 沙地滑痕" },
                { "鼠标移动", "1:1 地面指向瞄准\n无锁界可打大角度出界" },
                { "左键按住 / 松开", "上旋蓄力击球\n发球最高点金环可轰完美发球" },
                { "右键按住 / 松开", "切球 / 网前放小球\n底线过载蓄力仍会出界" },
                { "Shift+左 / 中键", "高吊球 · C 取消蓄力\nTab 切换辅助跑位" }
            };

            for (int i = 0; i < 6; i++)
            {
                int col = i / 3;
                int row = i % 3;
                float cx = col == 0 ? -174f : 174f;
                float cy = 58f - row * 68f;

                var cell = CreatePanel($"CtrlCell_{i}", modal.transform, new Color(0.08f, 0.20f, 0.22f, 0.88f), false);
                SetRect(cell, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(cx, cy), new Vector2(332f, 56f));

                var cap = CreatePanel("KeyCap", cell.transform, new Color(0.95f, 0.72f, 0.20f, 0.96f), false);
                SetRect(cap, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(124f, 34f));
                var capTxt = CreateText("KeyTxt", cap.transform, items[i, 0], 12, new Color(0.06f, 0.12f, 0.14f), TextAnchor.MiddleCenter);
                capTxt.fontStyle = FontStyle.Bold;
                SetRect(capTxt.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

                var descTxt = CreateText("DescTxt", cell.transform, items[i, 1], 12, new Color(0.92f, 0.96f, 0.96f), TextAnchor.MiddleLeft);
                SetRect(descTxt.gameObject, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), new Vector2(142f, 0f), new Vector2(-150f, 44f));
            }

            var closeBtn = CreateButton("CloseControlsBtn", modal.transform, "返回开始界面", new Color(0.11f, 0.65f, 0.38f, 0.97f), 16, () =>
            {
                _subPanel = SubPanel.Main;
                RefreshStateVisibility();
            });
            SetRect(closeBtn.gameObject, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(204f, 44f));

            _controlsBackdrop.SetActive(false);
        }

        private void UpdateTitleFootworkLabel()
        {
            if (_titleFootworkBtnText == null || _match == null) return;
            var local = _match.GetLocalPlayer();
            bool assistOn = local != null && local.AutoFootworkEnabled;
            _titleFootworkBtnText.text = assistOn ? "辅助跑位: 开" : "纯手动 WASD";
            if (_titleFootworkBtn != null)
            {
                _titleFootworkBtn.GetComponent<Image>().color = assistOn
                    ? new Color(0.16f, 0.56f, 0.44f, 0.95f)
                    : new Color(0.14f, 0.28f, 0.30f, 0.95f);
            }
        }

        private void UpdateFormatPillColors()
        {
            if (_fmtTiebreakBtn == null || _fmtStandardBtn == null) return;
            bool tb = _match.SelectedFormat == MatchFormat.Tiebreak7;
            _fmtTiebreakBtn.GetComponent<Image>().color = tb ? new Color(0.95f, 0.65f, 0.16f, 0.95f) : new Color(0.16f, 0.28f, 0.30f, 0.95f);
            _fmtStandardBtn.GetComponent<Image>().color = !tb ? new Color(0.95f, 0.65f, 0.16f, 0.95f) : new Color(0.16f, 0.28f, 0.30f, 0.95f);
        }

        private void RefreshStateVisibility()
        {
            if (_match == null) return;
            bool inMenuOrWait = _match.Phase == MatchPhase.ReadyOverlay || _match.Phase == MatchPhase.WaitingForOpponent;
            _titleScreenRoot.SetActive(inMenuOrWait);
            _inMatchHud.SetActive(!inMenuOrWait);

            if (inMenuOrWait)
            {
                if (_match.Phase == MatchPhase.ReadyOverlay && _subPanel != SubPanel.JoinList && _subPanel != SubPanel.Controls)
                    _subPanel = SubPanel.Main;

                _menuCard.SetActive(_subPanel != SubPanel.Controls);
                _mainButtonsGroup.SetActive(_subPanel == SubPanel.Main);
                _hostPanel.SetActive(_subPanel == SubPanel.HostWait);
                _joinPanel.SetActive(_subPanel == SubPanel.JoinList);
                if (_controlsBackdrop != null) _controlsBackdrop.SetActive(_subPanel == SubPanel.Controls);

                if (_subPanel == SubPanel.HostWait)
                {
                    var ips = LanDiscovery.GetLocalIPv4Addresses();
                    _hostIpText.text = $"本机 IP: {string.Join(" / ", ips)}  端口: {CourtConstants.GameTcpPort}";
                    if (_hostFormatBadgeText != null)
                    {
                        _hostFormatBadgeText.text = _match.SelectedFormat == MatchFormat.Tiebreak7
                            ? "赛制: 抢七 (7分)"
                            : "赛制: 标准局 (3局胜)";
                    }
                }
            }
            UpdateFormatPillColors();
            UpdateTitleFootworkLabel();
        }

        private void Update()
        {
            if (_match == null) return;

            bool inTitle = _titleScreenRoot != null && _titleScreenRoot.activeSelf;
            if (inTitle)
            {
                if (_heroHeaderRt != null)
                {
                    float bob = Mathf.Sin(Time.unscaledTime * 1.9f) * 4f;
                    _heroHeaderRt.anchoredPosition = _heroHeaderBasePos + new Vector2(0f, bob);
                }

                if (_subPanel == SubPanel.HostWait && _hostStatusText != null)
                {
                    _waitDotsTimer += Time.unscaledDeltaTime;
                    int dots = 1 + (Mathf.FloorToInt(_waitDotsTimer * 2.2f) % 3);
                    _hostStatusText.text = "等待好友加入" + new string('.', dots);
                }

                if (UnityEngine.Input.GetKeyDown(KeyCode.Escape) && _subPanel != SubPanel.Main)
                {
                    _audio?.PlayUiClick();
                    if (_subPanel == SubPanel.HostWait)
                    {
                        _subPanel = SubPanel.Main;
                        _match.ReturnToMenu();
                    }
                    else
                    {
                        _match.CloseJoinPanel();
                        _subPanel = SubPanel.Main;
                    }
                    RefreshStateVisibility();
                    return;
                }
            }

            // Quick keyboard start when on main Start Screen.
            if (_match.Phase == MatchPhase.ReadyOverlay && _subPanel == SubPanel.Main)
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetKeyDown(KeyCode.Return))
                {
                    _audio?.PlayUiClick();
                    _match.StartOfflineAI();
                    return;
                }
            }

            if (_subPanel == SubPanel.JoinList && _discovery != null)
            {
                _roomRefreshTimer -= Time.unscaledDeltaTime;
                if (_roomRefreshTimer <= 0f)
                {
                    _roomRefreshTimer = 0.4f;
                    RefreshDiscoveredRoomsUI();
                }
            }

            // Scoreboard update
            int localIdx = _match.LocalPlayerIndex;
            int oppIdx = 1 - localIdx;
            var s = _match.Score;
            _p0ScoreText.text = s.GetPointLabel(localIdx);
            _p1ScoreText.text = s.GetPointLabel(oppIdx);
            _p0GamesText.text = s.format == MatchFormat.Tiebreak7 ? "" : $"{(localIdx == 0 ? s.p0Games : s.p1Games)}局";
            _p1GamesText.text = s.format == MatchFormat.Tiebreak7 ? "" : $"{(oppIdx == 0 ? s.p0Games : s.p1Games)}局";
            _p0ServeDot.text = s.serverIndex == localIdx ? "●" : "";
            _p1ServeDot.text = s.serverIndex == oppIdx ? "●" : "";

            string modeStr = s.format == MatchFormat.Tiebreak7 ? "抢七7分" : "标准3局";
            string pingStr = _match.Role == NetworkRole.OfflineAI ? "" : $"\n{_net.PingMs}ms";
            _metaBadgeText.text = $"{modeStr}\n{s.serveAttempt}发{pingStr}";

            var localPlayer = _match.GetLocalPlayer();
            if (localPlayer != null && _footworkBtnText != null)
            {
                _footworkBtnText.text = localPlayer.AutoFootworkEnabled ? "辅助跑位: 开 (Tab)" : "辅助跑位: 关 (Tab)";
            }

            // Player-adjacent floating diegetic charge gauge
            bool showCharge = _input != null && _input.IsCharging && _inMatchHud.activeSelf && localPlayer != null;
            _chargeBarRoot.SetActive(showCharge);
            if (showCharge)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Vector3 worldAnchor = localPlayer.Position + new Vector3(0.78f * localPlayer.ForwardZSign, 1.52f, 0f);
                    Vector3 sp = cam.WorldToScreenPoint(worldAnchor);
                    RectTransform parentRt = _inMatchHud.GetComponent<RectTransform>();
                    if (sp.z > 0.1f && RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, new Vector2(sp.x, sp.y), null, out Vector2 localPt))
                    {
                        float halfW = parentRt.rect.width * 0.5f;
                        float halfH = parentRt.rect.height * 0.5f;
                        localPt.x = Mathf.Clamp(localPt.x, -halfW + 16f, halfW - 154f);
                        localPt.y = Mathf.Clamp(localPt.y, -halfH + 62f, halfH - 54f);
                        _chargeBarRoot.GetComponent<RectTransform>().anchoredPosition = localPt;
                    }
                }

                float norm = _input.ChargeNormalized01;
                var frt = _chargeFill.rectTransform;
                frt.anchorMax = new Vector2(Mathf.Clamp01(norm), 1f);

                float p = _input.CurrentChargePower;
                Color col;
                string labelText;
                if (p < 0.25f)
                {
                    col = new Color(0.45f, 0.80f, 1f);
                    labelText = $"{GetShotLabel(_input.CurrentShotType)} {Mathf.RoundToInt(p * 100f)}%";
                }
                else if (p < 0.65f)
                {
                    col = new Color(0.28f, 1f, 0.45f);
                    labelText = $"{GetShotLabel(_input.CurrentShotType)} {Mathf.RoundToInt(p * 100f)}%";
                }
                else if (p < CourtConstants.ChargeOverchargeThreshold)
                {
                    col = new Color(1f, 0.82f, 0.16f);
                    labelText = $"{GetShotLabel(_input.CurrentShotType)} {Mathf.RoundToInt(p * 100f)}%";
                }
                else
                {
                    col = new Color(1f, 0.22f, 0.20f);
                    labelText = "过载!";
                }
                _chargeFill.color = col;
                _chargeLabel.text = labelText;
                _chargeLabel.color = p >= CourtConstants.ChargeOverchargeThreshold ? new Color(1f, 0.45f, 0.42f) : Color.white;
            }

            // Telemetry
            var tel = _match.LastTelemetry;
            if (tel.hasData)
            {
                string side = tel.hitterIndex == localIdx ? "我方" : "对手";
                string colorHex = tel.isOutOrFault ? "#FF7066" : "#80FFA0";
                _telemetryText.text = $"{side} {GetShotLabel(tel.shotType)} | {tel.speedKmh:F0} km/h | {tel.aimAngleDeg:+0.0;-0.0;0.0}° | <color={colorHex}>{tel.verdict}</color>";
            }
            else
            {
                _telemetryText.text = "等待击球...";
            }

            // Center callout with dramatic elastic pop-in (especially golden ribbon on ACE!)
            string currentCallout = _match.ActiveCallout;
            if (currentCallout != _lastCalloutShown)
            {
                _lastCalloutShown = currentCallout;
                _calloutAnimTimer = 0f;
            }
            _calloutText.text = currentCallout;
            _calloutText.color = _match.ActiveCalloutColor;

            bool isAce = !string.IsNullOrEmpty(currentCallout) && currentCallout.StartsWith("ACE!");
            _calloutBannerBg.SetActive(isAce);
            if (!string.IsNullOrEmpty(currentCallout))
            {
                _calloutAnimTimer += Time.unscaledDeltaTime;
                float dur = isAce ? 0.32f : 0.18f;
                float p = Mathf.Clamp01(_calloutAnimTimer / dur);
                float startScale = isAce ? 1.75f : 1.28f;
                float popScale = Mathf.Lerp(startScale, 1.0f, 1f - Mathf.Pow(1f - p, 3f));
                _calloutText.transform.localScale = Vector3.one * popScale;
                if (isAce)
                {
                    _calloutBannerBg.transform.localScale = Vector3.one * popScale;
                    float pulse = 0.78f + 0.14f * Mathf.Sin(Time.unscaledTime * 14f);
                    _calloutBannerBg.GetComponent<Image>().color = new Color(0.26f, 0.16f, 0.02f, pulse);
                }
            }
            else
            {
                _calloutText.transform.localScale = Vector3.one;
            }

            // Rematch button on MatchOver
            bool showRematch = _match.Phase == MatchPhase.MatchOver;
            _rematchBtnObj.SetActive(showRematch);
            if (showRematch)
            {
                _rematchBtnText.text = _match.Role == NetworkRole.LanClient
                    ? (_match.RematchRequestedByLocal ? "等待房主重开..." : "请求再来一局")
                    : "再来一局";
            }
        }

        private void RefreshDiscoveredRoomsUI()
        {
            for (int i = 0; i < _roomButtons.Count; i++)
            {
                if (_roomButtons[i] != null) Destroy(_roomButtons[i]);
            }
            _roomButtons.Clear();

            var rooms = _discovery.DiscoveredRooms;
            if (rooms.Count == 0)
            {
                _joinStatusText.text = "未发现局域网房间，可等待或右侧输入 IP 直连";
                return;
            }
            _joinStatusText.text = $"发现 {rooms.Count} 个房间（点击直接加入）:";

            for (int i = 0; i < Mathf.Min(rooms.Count, 3); i++)
            {
                var r = rooms[i];
                string fmt = r.format == MatchFormat.Tiebreak7 ? "抢七" : "3局";
                string label = $"{r.roomName} ({r.hostIp}) [{fmt}]";
                string ipCopy = r.hostIp;
                int portCopy = r.port;
                var btn = CreateButton($"Room_{i}", _roomListRoot, label, new Color(0.14f, 0.56f, 0.44f, 0.95f), 14, () =>
                {
                    _match.JoinLanRoom(ipCopy, portCopy);
                });
                SetRect(btn.gameObject, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f - i * 36f), new Vector2(326f, 32f));
                _roomButtons.Add(btn.gameObject);
            }
        }

        private static string GetShotLabel(ShotType t)
        {
            switch (t)
            {
                case ShotType.Drive: return "上旋";
                case ShotType.Slice: return "切球";
                case ShotType.Lob: return "高吊";
                case ShotType.Serve: return "发球";
                case ShotType.Smash: return "扣杀";
                default: return "击球";
            }
        }

        private GameObject CreatePanel(string name, Transform parent, Color col, bool raycastTarget)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = col;
            if (_roundedSprite != null)
            {
                img.sprite = _roundedSprite;
                img.type = Image.Type.Sliced;
            }
            img.raycastTarget = raycastTarget;
            return go;
        }

        private Text CreateText(string name, Transform parent, string content, int fontSize, Color col, TextAnchor align)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = _font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.color = col;
            txt.alignment = align;
            txt.raycastTarget = false;
            txt.supportRichText = true;
            return txt;
        }

        private Button CreateButton(string name, Transform parent, string label, Color bgCol, int fontSize, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = CreatePanel(name, parent, bgCol, true);
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                _audio?.PlayUiClick();
                onClick?.Invoke();
            });
            var colors = btn.colors;
            colors.highlightedColor = bgCol * 1.15f;
            colors.pressedColor = bgCol * 0.85f;
            btn.colors = colors;

            var txt = CreateText("Label", go.transform, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            SetRect(txt.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            return btn;
        }

        private InputField CreateInputField(string name, Transform parent, string initialText)
        {
            GameObject go = CreatePanel(name, parent, new Color(0.95f, 0.97f, 0.98f, 1f), true);
            var input = go.AddComponent<InputField>();
            var txt = CreateText("Text", go.transform, initialText, 18, new Color(0.08f, 0.14f, 0.16f), TextAnchor.MiddleLeft);
            SetRect(txt.gameObject, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            txt.rectTransform.offsetMin = new Vector2(10f, 0f);
            txt.rectTransform.offsetMax = new Vector2(-10f, 0f);
            input.textComponent = txt;
            input.text = initialText;
            return input;
        }

        private static void SetRect(GameObject go, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }
    }
}
