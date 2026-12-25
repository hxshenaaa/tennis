import * as THREE from 'three';
import type { Vec2, Vec3 } from '../core/GameTypes';
import { lerp, setThreePosFromUnityXYZ, setUnityEuler } from '../core/MathCoords';
import type { CameraAdapter } from '../gameplay/TennisMatchManager';

/**
 * Broadcast behind-player 3D camera automatically oriented for Host (South looking North/-Z_three)
 * or Client (North looking South/+Z_three), with gentle Z-depth breathing and impact shake.
 */
export class CameraController implements CameraAdapter {
  readonly cam: THREE.PerspectiveCamera;
  sideIndex = 0; // 0 = South looking North, 1 = North looking South

  private currentLogicalPos = new THREE.Vector3(0, 10.4, -24.6);
  private shakeTimer = 0;
  private shakeAmp = 0;
  private titleOrbitTime = 0;
  private tmpForward = new THREE.Vector3();
  private tmpRight = new THREE.Vector3();

  constructor(aspect = 16 / 9) {
    this.cam = new THREE.PerspectiveCamera(50, aspect, 0.2, 280);
    this.setSide(0, true);
  }

  resize(width: number, height: number): void {
    this.cam.aspect = width / Math.max(1, height);
    this.cam.updateProjectionMatrix();
  }

  setSide(playerIndex: number, snap = true): void {
    this.sideIndex = playerIndex === 1 ? 1 : 0;
    if (!snap) return;
    const sideSign = this.sideIndex === 0 ? -1 : 1;
    this.currentLogicalPos.set(0, 10.4, sideSign * 24.6);
    setThreePosFromUnityXYZ(this.cam.position, 0, 10.4, sideSign * 24.6);
    this.cam.lookAt(0, 0.6, -(sideSign * 1.5));
    this.cam.updateMatrixWorld();
  }

  updateTitleCamera(dt: number, lookFocus: Vec3): void {
    this.titleOrbitTime += dt;
    const angleDeg = Math.sin(this.titleOrbitTime * 0.28) * 16;
    const rad = (angleDeg * Math.PI) / 180;
    const radius = 26.8 + Math.cos(this.titleOrbitTime * 0.42) * 1.1;
    const height = 11.2 + Math.sin(this.titleOrbitTime * 0.35) * 0.6;
    const desiredX = Math.sin(rad) * radius;
    const desiredZ = -Math.cos(rad) * radius;
    const k = 1 - Math.exp(-4.5 * dt);
    this.currentLogicalPos.x = lerp(this.currentLogicalPos.x, desiredX, k);
    this.currentLogicalPos.y = lerp(this.currentLogicalPos.y, height, k);
    this.currentLogicalPos.z = lerp(this.currentLogicalPos.z, desiredZ, k);

    setThreePosFromUnityXYZ(
      this.cam.position,
      this.currentLogicalPos.x,
      this.currentLogicalPos.y,
      this.currentLogicalPos.z
    );
    this.cam.lookAt(lookFocus.x * 0.16, 0.2, 2.4); // Unity lookAt z=-2.4 -> Three z=+2.4
    this.cam.updateMatrixWorld();
  }

  addImpactShake(intensity: number): void {
    this.shakeAmp = Math.max(this.shakeAmp, intensity);
    this.shakeTimer = 0.14;
  }

  updateCamera(dt: number, localPlayerPos: Vec3): void {
    const sideSign = this.sideIndex === 0 ? -1 : 1;
    const depthShift = (Math.abs(localPlayerPos.z) - 11.5) * 0.28;
    const desiredX = localPlayerPos.x * 0.34;
    const desiredY = 10.4 + depthShift * 0.12;
    const desiredZ = sideSign * (24.6 + depthShift);

    const k = 1 - Math.exp(-7.5 * dt);
    this.currentLogicalPos.x = lerp(this.currentLogicalPos.x, desiredX, k);
    this.currentLogicalPos.y = lerp(this.currentLogicalPos.y, desiredY, k);
    this.currentLogicalPos.z = lerp(this.currentLogicalPos.z, desiredZ, k);

    let sx = 0;
    let sy = 0;
    let sz = 0;
    if (this.shakeTimer > 0) {
      this.shakeTimer -= dt;
      const amp = this.shakeAmp * Math.max(0, this.shakeTimer / 0.14);
      sx = (Math.random() * 2 - 1) * amp;
      sy = (Math.random() * 2 - 1) * amp;
      sz = (Math.random() * 2 - 1) * amp;
    }

    setThreePosFromUnityXYZ(
      this.cam.position,
      this.currentLogicalPos.x + sx,
      this.currentLogicalPos.y + sy,
      this.currentLogicalPos.z + sz
    );
    this.cam.lookAt(localPlayerPos.x * 0.14, 0.6, -(sideSign * (1.5 + depthShift * 0.2)));
    this.cam.updateMatrixWorld();
  }

  getLogicalForwardXZ(): Vec2 {
    this.cam.getWorldDirection(this.tmpForward);
    // Z_three = -z
    return { x: this.tmpForward.x, y: -this.tmpForward.z };
  }

  getLogicalRightXZ(): Vec2 {
    this.tmpRight.setFromMatrixColumn(this.cam.matrixWorld, 0);
    return { x: this.tmpRight.x, y: -this.tmpRight.z };
  }

  projectUnityWorldToScreen(
    unityPos: Vec3,
    viewportW: number,
    viewportH: number
  ): { x: number; y: number; visible: boolean } {
    const v = new THREE.Vector3(unityPos.x, unityPos.y, -unityPos.z);
    v.project(this.cam);
    return {
      x: (v.x * 0.5 + 0.5) * viewportW,
      y: (-v.y * 0.5 + 0.5) * viewportH,
      visible: v.z >= -1 && v.z <= 1
    };
  }
}

export { setUnityEuler };
