using System;
using System.Collections.Generic;
using AceRally.Core;
using AceRally.Physics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AceRally.InputSystemLocal
{
    /// <summary>
    /// Scheme A interaction controller:
    /// - Continuous mouse cursor ground-plane aiming (zero sideline clamping).
    /// - Hold LMB = Drive charge (or Serve toss/charge during ServeReady).
    /// - Hold RMB = Slice charge (or Spin Serve during ServeReady).
    /// - Hold Shift+LMB or MMB = Lob charge.
    /// - Release button to swing (with 0.20s swing buffer). Press C to cancel a held charge.
    /// </summary>
    public class SwipeInputController : MonoBehaviour
    {
        public Vector2 CurrentAimWorldDirXZ { get; private set; } = new Vector2(0f, 1f);
        public Vector3 CurrentGroundTargetPoint { get; private set; } = new Vector3(0f, 0.02f, 6f);
        public bool IsCharging { get; private set; }
        public float CurrentChargePower { get; private set; } = CourtConstants.ChargeMinPower;
        public ShotType CurrentShotType { get; private set; } = ShotType.Drive;
        public bool UseVirtualInput { get; set; }
        public float ChargeNormalized01 => Mathf.InverseLerp(
            CourtConstants.ChargeMinPower,
            CourtConstants.ChargeMaxPower,
            CurrentChargePower);

        public event Action<ShotType> OnServeTossStarted;
        public event Action<SwipeShotCommand> OnShotReleased;

        private Camera _cam;
        private Func<Vector3> _getPlayerOrigin;
        private Func<float> _getForwardZSign;
        private Func<bool> _canAcceptInput;
        private Func<bool> _isServeReadyForLocal;
        private Func<float> _getLiveServeTossApexNorm;

        private int _activeMouseButton = -1; // 0=LMB, 1=RMB, 2=MMB
        private float _chargeStartTime;
        private bool _startedDuringServe;
        private readonly List<RaycastResult> _uiHits = new List<RaycastResult>(8);

        // Optional virtual input state for automated live playtesting (never active in normal play).
        private Vector2 _vMousePos;
        private bool _vLmbDown;
        private bool _vLmbUp;
        private bool _vRmbDown;
        private bool _vRmbUp;
        private bool _vMmbDown;
        private bool _vMmbUp;
        private bool _vShift;

        public void SetVirtualMouse(Vector2 screenPos, bool shiftHeld = false)
        {
            _vMousePos = screenPos;
            _vShift = shiftHeld;
        }

        public void TriggerVirtualButton(int button, bool down, bool up)
        {
            if (button == 0) { if (down) _vLmbDown = true; if (up) _vLmbUp = true; }
            else if (button == 1) { if (down) _vRmbDown = true; if (up) _vRmbUp = true; }
            else if (button == 2) { if (down) _vMmbDown = true; if (up) _vMmbUp = true; }
        }

        public void ClearVirtualEdges()
        {
            _vLmbDown = _vLmbUp = _vRmbDown = _vRmbUp = _vMmbDown = _vMmbUp = false;
        }

        public void Initialize(
            Camera cam,
            Func<Vector3> getPlayerOrigin,
            Func<float> getForwardZSign,
            Func<bool> canAcceptInput,
            Func<bool> isServeReadyForLocal)
        {
            _cam = cam;
            _getPlayerOrigin = getPlayerOrigin;
            _getForwardZSign = getForwardZSign;
            _canAcceptInput = canAcceptInput;
            _isServeReadyForLocal = isServeReadyForLocal;
        }

        public void SetCamera(Camera cam)
        {
            _cam = cam;
        }

        public void SetServeTossApexEvaluator(Func<float> evaluator)
        {
            _getLiveServeTossApexNorm = evaluator;
        }

        public void CancelCharge()
        {
            IsCharging = false;
            _activeMouseButton = -1;
            _startedDuringServe = false;
            CurrentChargePower = CourtConstants.ChargeMinPower;
        }

        private void Update()
        {
            float fwdSign = _getForwardZSign != null ? _getForwardZSign() : 1f;
            Vector3 origin = _getPlayerOrigin != null ? _getPlayerOrigin() : new Vector3(0f, 0f, -fwdSign * 11.5f);

            Vector2 mousePos = UseVirtualInput ? _vMousePos : (Vector2)UnityEngine.Input.mousePosition;

            // Always update ground aim cursor cleanly so the player sees their aim line even before charging.
            CurrentAimWorldDirXZ = SwipeShotCalculator.ComputeGroundAimDirection(
                _cam,
                origin,
                mousePos,
                fwdSign,
                out Vector3 targetPt);
            CurrentGroundTargetPoint = targetPt;

            bool allowed = _canAcceptInput == null || _canAcceptInput();
            if (!allowed)
            {
                if (IsCharging) CancelCharge();
                if (UseVirtualInput) ClearVirtualEdges();
                return;
            }

            if (!UseVirtualInput && IsCharging && UnityEngine.Input.GetKeyDown(KeyCode.C))
            {
                CancelCharge();
                return;
            }

            bool isServeReady = _isServeReadyForLocal != null && _isServeReadyForLocal();
            bool shift = UseVirtualInput
                ? _vShift
                : (UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift));

            if (!IsCharging)
            {
                int pressedBtn = -1;
                ShotType shot = ShotType.Drive;
                bool b0Down = UseVirtualInput ? _vLmbDown : UnityEngine.Input.GetMouseButtonDown(0);
                bool b1Down = UseVirtualInput ? _vRmbDown : UnityEngine.Input.GetMouseButtonDown(1);
                bool b2Down = UseVirtualInput ? _vMmbDown : UnityEngine.Input.GetMouseButtonDown(2);

                if (b0Down)
                {
                    pressedBtn = 0;
                    shot = isServeReady ? ShotType.Serve : (shift ? ShotType.Lob : ShotType.Drive);
                }
                else if (b1Down)
                {
                    pressedBtn = 1;
                    shot = isServeReady ? ShotType.Slice : ShotType.Slice;
                }
                else if (b2Down)
                {
                    pressedBtn = 2;
                    shot = isServeReady ? ShotType.Serve : ShotType.Lob;
                }

                if (pressedBtn >= 0 && (UseVirtualInput || !IsPointerOverInteractiveUI(mousePos)))
                {
                    _activeMouseButton = pressedBtn;
                    CurrentShotType = shot;
                    IsCharging = true;
                    _chargeStartTime = Time.time;
                    CurrentChargePower = CourtConstants.ChargeMinPower;
                    _startedDuringServe = isServeReady;

                    if (isServeReady)
                    {
                        OnServeTossStarted?.Invoke(shot);
                    }
                }
            }
            else
            {
                // Smoothly ramp charge power while holding the mouse button.
                float elapsed = Mathf.Max(0f, Time.time - _chargeStartTime);
                CurrentChargePower = Mathf.Clamp(
                    CourtConstants.ChargeMinPower + elapsed * CourtConstants.ChargeRatePerSec,
                    CourtConstants.ChargeMinPower,
                    CourtConstants.ChargeMaxPower);

                // Allow switching to Lob if Shift is held during LMB charge in a rally.
                if (!_startedDuringServe && _activeMouseButton == 0)
                {
                    CurrentShotType = shift ? ShotType.Lob : ShotType.Drive;
                }

                bool activeUp = UseVirtualInput
                    ? (_activeMouseButton == 0 ? _vLmbUp : (_activeMouseButton == 1 ? _vRmbUp : _vMmbUp))
                    : UnityEngine.Input.GetMouseButtonUp(_activeMouseButton);

                if (activeUp)
                {
                    float tossNorm = (_startedDuringServe && _getLiveServeTossApexNorm != null)
                        ? Mathf.Clamp01(_getLiveServeTossApexNorm())
                        : Mathf.Clamp01(0.28f + elapsed * 1.15f);
                    var cmd = new SwipeShotCommand
                    {
                        worldAimDirXZ = CurrentAimWorldDirXZ,
                        rawPower = CurrentChargePower,
                        shotType = _startedDuringServe
                            ? (CurrentShotType == ShotType.Slice ? ShotType.Slice : ShotType.Serve)
                            : CurrentShotType,
                        tossHeightNorm = tossNorm
                    };

                    IsCharging = false;
                    _activeMouseButton = -1;
                    _startedDuringServe = false;
                    CurrentChargePower = CourtConstants.ChargeMinPower;

                    OnShotReleased?.Invoke(cmd);
                }
            }

            if (UseVirtualInput) ClearVirtualEdges();
        }

        private bool IsPointerOverInteractiveUI(Vector2 screenPos)
        {
            if (EventSystem.current == null) return false;
            var eventData = new PointerEventData(EventSystem.current)
            {
                position = screenPos
            };
            _uiHits.Clear();
            EventSystem.current.RaycastAll(eventData, _uiHits);
            for (int i = 0; i < _uiHits.Count; i++)
            {
                GameObject go = _uiHits[i].gameObject;
                if (go == null) continue;
                var selectable = go.GetComponentInParent<Selectable>();
                if (selectable != null && selectable.IsInteractable())
                {
                    return true;
                }
            }
            return false;
        }
    }
}
