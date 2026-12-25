import * as THREE from 'three';
import { CourtConstants } from '../core/CourtConstants';
import {
  ShotType,
  type SwipeShotCommand,
  type Vec2,
  type Vec3
} from '../core/GameTypes';
import { clamp, clamp01, inverseLerp } from '../core/MathCoords';
import { SwipeShotCalculator } from '../physics/SwipeShotCalculator';

/**
 * Scheme A interaction controller:
 * - Continuous mouse cursor ground-plane aiming (zero sideline clamping).
 * - Hold LMB (DOM 0) = Drive charge (or Serve toss/charge during ServeReady).
 * - Hold RMB (DOM 2) = Slice / Drop Shot charge (or Spin Serve during ServeReady).
 * - Hold Shift+LMB or MMB (DOM 1) = Lob charge.
 * - Release button to swing (with 0.20s swing buffer). Press C to cancel a held charge.
 */
export class SwipeInputController {
  currentAimWorldDirXZ: Vec2 = { x: 0, y: 1 };
  currentGroundTargetPoint: Vec3 = { x: 0, y: 0.02, z: 6 };
  isCharging = false;
  currentChargePower: number = CourtConstants.ChargeMinPower;
  currentShotType: ShotType = ShotType.Drive;
  useVirtualInput = false;

  onServeTossStarted?: (shotType: ShotType) => void;
  onShotReleased?: (cmd: SwipeShotCommand) => void;

  private cam: THREE.PerspectiveCamera | null = null;
  private domElement: HTMLElement | null = null;
  private raycaster = new THREE.Raycaster();
  private ndc = new THREE.Vector2();

  private getPlayerOrigin: (() => Vec3) | null = null;
  private getForwardZSign: (() => number) | null = null;
  private canAcceptInput: (() => boolean) | null = null;
  private isServeReadyForLocal: (() => boolean) | null = null;
  private getLiveServeTossApexNorm: (() => number) | null = null;

  private activeLogicalButton = -1; // 0=LMB, 1=RMB, 2=MMB
  private chargeElapsed = 0;
  private startedDuringServe = false;

  private mouseClientX = 640;
  private mouseClientY = 360;
  private shiftHeld = false;
  private btnDown = [false, false, false];
  private btnUp = [false, false, false];
  private cancelKeyPressed = false;

  private vMouseNdcX = 0;
  private vMouseNdcY = 0;
  private vShift = false;
  private vDown = [false, false, false];
  private vUp = [false, false, false];

  private listenersAttached = false;

  get chargeNormalized01(): number {
    return inverseLerp(
      CourtConstants.ChargeMinPower,
      CourtConstants.ChargeMaxPower,
      this.currentChargePower
    );
  }

  initialize(
    cam: THREE.PerspectiveCamera,
    domElement: HTMLElement,
    getPlayerOrigin: () => Vec3,
    getForwardZSign: () => number,
    canAcceptInput: () => boolean,
    isServeReadyForLocal: () => boolean
  ): void {
    this.cam = cam;
    this.domElement = domElement;
    this.getPlayerOrigin = getPlayerOrigin;
    this.getForwardZSign = getForwardZSign;
    this.canAcceptInput = canAcceptInput;
    this.isServeReadyForLocal = isServeReadyForLocal;
    this.attachDomListeners();
  }

  setCamera(cam: THREE.PerspectiveCamera): void {
    this.cam = cam;
  }

  setServeTossApexEvaluator(fn: () => number): void {
    this.getLiveServeTossApexNorm = fn;
  }

  setVirtualMouseNdc(ndcX: number, ndcY: number, shiftHeld = false): void {
    this.vMouseNdcX = ndcX;
    this.vMouseNdcY = ndcY;
    this.vShift = shiftHeld;
  }

  triggerVirtualButton(logicalBtn: 0 | 1 | 2, down: boolean, up: boolean): void {
    if (down) this.vDown[logicalBtn] = true;
    if (up) this.vUp[logicalBtn] = true;
  }

  cancelCharge(): void {
    this.isCharging = false;
    this.activeLogicalButton = -1;
    this.startedDuringServe = false;
    this.chargeElapsed = 0;
    this.currentChargePower = CourtConstants.ChargeMinPower;
  }

  private mapDomButtonToLogical(domButton: number): -1 | 0 | 1 | 2 {
    // DOM: 0=LMB, 1=MMB, 2=RMB -> Unity logical: 0=LMB, 1=RMB, 2=MMB
    if (domButton === 0) return 0;
    if (domButton === 2) return 1;
    if (domButton === 1) return 2;
    return -1;
  }

  private isInteractiveTarget(target: EventTarget | null): boolean {
    if (!(target instanceof HTMLElement)) return false;
    return Boolean(target.closest('button, input, select, textarea, a, [data-ui-interactive="true"]'));
  }

  private readonly handleMouseMove = (e: PointerEvent | MouseEvent): void => {
    this.mouseClientX = e.clientX;
    this.mouseClientY = e.clientY;
    this.shiftHeld = e.shiftKey;
  };

  private readonly handleMouseDown = (e: PointerEvent | MouseEvent): void => {
    this.mouseClientX = e.clientX;
    this.mouseClientY = e.clientY;
    this.shiftHeld = e.shiftKey;
    const logical = this.mapDomButtonToLogical(e.button);
    if (logical < 0) return;
    if (this.isInteractiveTarget(e.target)) return;
    if (logical === 2) {
      e.preventDefault(); // Prevent middle-click autoscroll
    }
    this.btnDown[logical] = true;
  };

  private readonly handleMouseUp = (e: PointerEvent | MouseEvent): void => {
    this.mouseClientX = e.clientX;
    this.mouseClientY = e.clientY;
    this.shiftHeld = e.shiftKey;
    const logical = this.mapDomButtonToLogical(e.button);
    if (logical < 0) return;
    this.btnUp[logical] = true;
  };

  private readonly handleKeyDown = (e: KeyboardEvent): void => {
    if (e.key === 'Shift') this.shiftHeld = true;
    if (e.code === 'KeyC' && this.isCharging) {
      this.cancelKeyPressed = true;
    }
  };

  private readonly handleKeyUp = (e: KeyboardEvent): void => {
    if (e.key === 'Shift') this.shiftHeld = false;
  };

  private readonly handleContextMenu = (e: MouseEvent): void => {
    e.preventDefault();
  };

  private readonly handleBlur = (): void => {
    this.cancelCharge();
    this.shiftHeld = false;
    this.btnDown = [false, false, false];
    this.btnUp = [false, false, false];
  };

  private attachDomListeners(): void {
    if (this.listenersAttached || typeof window === 'undefined') return;
    this.listenersAttached = true;
    window.addEventListener('pointermove', this.handleMouseMove);
    window.addEventListener('pointerdown', this.handleMouseDown);
    window.addEventListener('pointerup', this.handleMouseUp);
    window.addEventListener('keydown', this.handleKeyDown);
    window.addEventListener('keyup', this.handleKeyUp);
    window.addEventListener('contextmenu', this.handleContextMenu);
    window.addEventListener('blur', this.handleBlur);
  }

  dispose(): void {
    if (!this.listenersAttached || typeof window === 'undefined') return;
    this.listenersAttached = false;
    window.removeEventListener('pointermove', this.handleMouseMove);
    window.removeEventListener('pointerdown', this.handleMouseDown);
    window.removeEventListener('pointerup', this.handleMouseUp);
    window.removeEventListener('keydown', this.handleKeyDown);
    window.removeEventListener('keyup', this.handleKeyUp);
    window.removeEventListener('contextmenu', this.handleContextMenu);
    window.removeEventListener('blur', this.handleBlur);
  }

  update(dt: number): void {
    const fwdSign = this.getForwardZSign ? this.getForwardZSign() : 1;
    const origin = this.getPlayerOrigin
      ? this.getPlayerOrigin()
      : { x: 0, y: 0, z: -fwdSign * 11.5 };

    // Always update ground aim cursor cleanly so the player sees their aim line even before charging.
    if (this.cam) {
      if (this.useVirtualInput) {
        this.ndc.set(this.vMouseNdcX, this.vMouseNdcY);
      } else if (this.domElement) {
        const rect = this.domElement.getBoundingClientRect();
        const w = Math.max(1, rect.width);
        const h = Math.max(1, rect.height);
        this.ndc.set(
          ((this.mouseClientX - rect.left) / w) * 2 - 1,
          -(((this.mouseClientY - rect.top) / h) * 2 - 1)
        );
      }
      this.cam.updateMatrixWorld();
      this.raycaster.setFromCamera(this.ndc, this.cam);
      const aimRes = SwipeShotCalculator.computeGroundAimFromThreeRay(
        this.raycaster.ray,
        origin,
        fwdSign
      );
      this.currentAimWorldDirXZ = aimRes.aimDirXZ;
      this.currentGroundTargetPoint = aimRes.groundTargetPoint;
    }

    const down = this.useVirtualInput ? this.vDown : this.btnDown;
    const up = this.useVirtualInput ? this.vUp : this.btnUp;
    const shift = this.useVirtualInput ? this.vShift : this.shiftHeld;

    const allowed = !this.canAcceptInput || this.canAcceptInput();
    if (!allowed) {
      if (this.isCharging) this.cancelCharge();
      this.clearEdges();
      return;
    }

    if (!this.useVirtualInput && this.isCharging && this.cancelKeyPressed) {
      this.cancelKeyPressed = false;
      this.cancelCharge();
      this.clearEdges();
      return;
    }
    this.cancelKeyPressed = false;

    const isServeReady = this.isServeReadyForLocal ? this.isServeReadyForLocal() : false;

    if (!this.isCharging) {
      let pressedBtn = -1;
      let shot: ShotType = ShotType.Drive;
      if (down[0]) {
        pressedBtn = 0;
        shot = isServeReady ? ShotType.Serve : shift ? ShotType.Lob : ShotType.Drive;
      } else if (down[1]) {
        pressedBtn = 1;
        shot = ShotType.Slice;
      } else if (down[2]) {
        pressedBtn = 2;
        shot = isServeReady ? ShotType.Serve : ShotType.Lob;
      }

      if (pressedBtn >= 0) {
        this.activeLogicalButton = pressedBtn;
        this.currentShotType = shot;
        this.isCharging = true;
        this.chargeElapsed = 0;
        this.currentChargePower = CourtConstants.ChargeMinPower;
        this.startedDuringServe = isServeReady;
        if (isServeReady) {
          this.onServeTossStarted?.(shot);
        }
      }
    } else {
      this.chargeElapsed += Math.max(0, dt);
      this.currentChargePower = clamp(
        CourtConstants.ChargeMinPower + this.chargeElapsed * CourtConstants.ChargeRatePerSec,
        CourtConstants.ChargeMinPower,
        CourtConstants.ChargeMaxPower
      );

      // Allow switching to Lob if Shift is held during LMB charge in a rally.
      if (!this.startedDuringServe && this.activeLogicalButton === 0) {
        this.currentShotType = shift ? ShotType.Lob : ShotType.Drive;
      }

      if (up[this.activeLogicalButton]) {
        const tossNorm =
          this.startedDuringServe && this.getLiveServeTossApexNorm
            ? clamp01(this.getLiveServeTossApexNorm())
            : clamp01(0.28 + this.chargeElapsed * 1.15);

        const cmd: SwipeShotCommand = {
          worldAimDirXZ: { x: this.currentAimWorldDirXZ.x, y: this.currentAimWorldDirXZ.y },
          rawPower: this.currentChargePower,
          shotType: this.startedDuringServe
            ? this.currentShotType === ShotType.Slice
              ? ShotType.Slice
              : ShotType.Serve
            : this.currentShotType,
          tossHeightNorm: tossNorm
        };

        this.cancelCharge();
        this.onShotReleased?.(cmd);
      }
    }

    this.clearEdges();
  }

  private clearEdges(): void {
    this.btnDown[0] = this.btnDown[1] = this.btnDown[2] = false;
    this.btnUp[0] = this.btnUp[1] = this.btnUp[2] = false;
    this.vDown[0] = this.vDown[1] = this.vDown[2] = false;
    this.vUp[0] = this.vUp[1] = this.vUp[2] = false;
  }
}
