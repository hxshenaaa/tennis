import * as THREE from 'three';
import { CourtConstants } from '../core/CourtConstants';
import { ShotType, type Vec3 } from '../core/GameTypes';
import { clamp, lerp, setThreePosFromUnityXYZ, setUnityEuler } from '../core/MathCoords';
import type { PlayerVisualAdapter } from '../gameplay/TennisPlayerController';
import {
  createCurvedBrimGeometry,
  createLatheGeometry,
  createOvalDiscGeometry,
  createOvalTorusGeometry,
  createRoundedShoeGeometry,
  RibbonTrail
} from './ProceduralGeometry';
import {
  createGripTexture,
  createJerseyTexture,
  createSoftParticleTexture,
  createSoftSkidTexture,
  createStringGridTexture,
  type RGB
} from './ProceduralTextures';

interface DustParticle {
  mesh: THREE.Mesh;
  mat: THREE.MeshBasicMaterial;
  vel: THREE.Vector3;
  age: number;
  life: number;
  startSize: number;
  endSize: number;
  startAlpha: number;
}

interface SkidEntry {
  mesh: THREE.Mesh;
  mat: THREE.MeshBasicMaterial;
  age: number;
  life: number;
}

function rgbFromHex(hex: number): RGB {
  return {
    r: ((hex >> 16) & 255) / 255,
    g: ((hex >> 8) & 255) / 255,
    b: (hex & 255) / 255
  };
}

/**
 * 14-bone articulated stylized chibi tennis rig ported 1:1 from Unity
 * AceRally.Visuals.StylizedCharacterVisual.
 */
export class StylizedCharacterVisual implements PlayerVisualAdapter {
  readonly root = new THREE.Group();

  private scene: THREE.Scene;
  private camera: THREE.PerspectiveCamera;

  private pelvis!: THREE.Group;
  private torso!: THREE.Group;
  private chest!: THREE.Group;
  private headPivot!: THREE.Group;
  private ponytailPivot: THREE.Group | null = null;

  private lShoulder!: THREE.Group;
  private lElbow!: THREE.Group;
  private rShoulder!: THREE.Group;
  private rElbow!: THREE.Group;
  private rWrist!: THREE.Group;

  private lHip!: THREE.Group;
  private lKnee!: THREE.Group;
  private rHip!: THREE.Group;
  private rKnee!: THREE.Group;

  private racketTip!: THREE.Object3D;
  private swingTrail!: RibbonTrail;
  private reachRingMesh!: THREE.Mesh;
  private reachRingMat!: THREE.MeshBasicMaterial;

  private animTime = 0;
  private swingTimer = 0;
  private swingDuration = 0.28;
  private swingForehand = true;
  private swingServe = false;
  private swingShotType: ShotType = ShotType.Drive;
  private hasPonytail = false;
  private swingHitStopTimer = 0;
  private footDustTimer = 0;
  private slideDustTimer = 0;
  private slideSkidTimer = 0;
  private prevVel: Vec3 = { x: 0, y: 0, z: 0 };
  private clock = 0;

  private dustTex: THREE.CanvasTexture;
  private skidTex: THREE.CanvasTexture;
  private dustParticles: DustParticle[] = [];
  private skidMarks: SkidEntry[] = [];
  private tmpTipWorld = new THREE.Vector3();
  private dustGeo = new THREE.PlaneGeometry(1, 1);

  constructor(
    scene: THREE.Scene,
    camera: THREE.PerspectiveCamera,
    shirtHex: number,
    bottomHex: number,
    capHex: number,
    isLocalPrimaryStyle: boolean
  ) {
    this.scene = scene;
    this.camera = camera;
    this.dustTex = createSoftParticleTexture(64);
    this.skidTex = createSoftSkidTexture(32, 64);
    scene.add(this.root);
    this.build(shirtHex, bottomHex, capHex, isLocalPrimaryStyle);
  }

  private build(
    shirtHex: number,
    bottomHex: number,
    capHex: number,
    isLocalPlayer: boolean
  ): void {
    const accentHex = isLocalPlayer ? 0xfad933 : 0xffeb8c;
    const skinHex = isLocalPlayer ? 0xffd9b8 : 0xf5c9a3;
    const hairHex = isLocalPlayer ? 0x734529 : 0x2e2938;

    const skinMat = this.makeStd(skinHex, 0.84);
    const jerseyMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createJerseyTexture(rgbFromHex(shirtHex), { r: 1, g: 1, b: 1 }, rgbFromHex(accentHex)),
      roughness: 0.8
    });
    const bottomMat = this.makeStd(bottomHex, 0.82);
    const capMat = this.makeStd(capHex, 0.78);
    const brimMat = this.makeStd(isLocalPlayer ? shirtHex : capHex, 0.75);
    const hairMat = this.makeStd(hairHex, 0.72);
    const whiteMat = this.makeStd(0xf7f7fa, 0.82);
    const shoeCol = new THREE.Color(shirtHex).multiplyScalar(0.85).add(new THREE.Color(0x262626));
    const shoeMat = this.makeStd(shoeCol.getHex(), 0.65);
    const darkMat = this.makeStd(0x1f212e, 0.45);
    const bandMat = this.makeStd(accentHex, 0.8);
    const blushMat = new THREE.MeshBasicMaterial({
      color: 0xff8585,
      transparent: true,
      opacity: 0.45
    });

    // Drop shadow
    const shadow = new THREE.Mesh(
      new THREE.CircleGeometry(0.59, 24),
      new THREE.MeshBasicMaterial({
        color: 0x000000,
        transparent: true,
        opacity: 0.28,
        depthWrite: false
      })
    );
    shadow.rotation.x = -Math.PI / 2;
    shadow.position.set(0, 0.015, 0);
    this.root.add(shadow);

    // Reach Ring at feet
    this.reachRingMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.24,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    this.reachRingMesh = new THREE.Mesh(
      new THREE.RingGeometry(1.03, 1.11, 40),
      this.reachRingMat
    );
    this.reachRingMesh.rotation.x = -Math.PI / 2;
    this.reachRingMesh.position.set(0, 0.025, 0);
    this.reachRingMesh.renderOrder = 1;
    this.root.add(this.reachRingMesh);
    this.setReachRingVisible(isLocalPlayer);

    const limbUpperGeo = createLatheGeometry(
      [
        [0.088, -0.26],
        [0.095, -0.14],
        [0.112, 0]
      ],
      14
    );
    const limbLowerGeo = createLatheGeometry(
      [
        [0.072, -0.28],
        [0.082, -0.14],
        [0.09, 0]
      ],
      14
    );
    const armGeo = createLatheGeometry(
      [
        [0.062, -0.24],
        [0.072, -0.1],
        [0.082, 0]
      ],
      12
    );
    const shoeGeo = createRoundedShoeGeometry();

    // Pelvis
    this.pelvis = this.createPivot(this.root, 0, 0.68, 0);

    // Legs
    const leftLeg = this.buildLeg(this.pelvis, -0.14, -0.02, limbUpperGeo, limbLowerGeo, shoeGeo, skinMat, whiteMat, shoeMat);
    this.lHip = leftLeg.hip;
    this.lKnee = leftLeg.knee;

    const rightLeg = this.buildLeg(this.pelvis, 0.14, -0.02, limbUpperGeo, limbLowerGeo, shoeGeo, skinMat, whiteMat, shoeMat);
    this.rHip = rightLeg.hip;
    this.rKnee = rightLeg.knee;

    if (isLocalPlayer) {
      const skirtGeo = createLatheGeometry(
        [
          [0.36, -0.18],
          [0.3, -0.06],
          [0.24, 0.08]
        ],
        24,
        true,
        true,
        0.022,
        12
      );
      this.addMesh(this.pelvis, skirtGeo, bottomMat, 0, 0.04, 0);
      const trimGeo = createLatheGeometry(
        [
          [0.365, -0.185],
          [0.352, -0.155]
        ],
        24,
        false,
        false,
        0.022,
        12
      );
      this.addMesh(this.pelvis, trimGeo, whiteMat, 0, 0.04, 0);
    } else {
      const shortsGeo = createLatheGeometry(
        [
          [0.27, -0.14],
          [0.26, -0.02],
          [0.24, 0.1]
        ],
        20
      );
      this.addMesh(this.pelvis, shortsGeo, bottomMat, 0, 0.04, 0);
    }

    // Torso & Chest
    this.torso = this.createPivot(this.pelvis, 0, 0.1, 0);
    this.chest = this.createPivot(this.torso, 0, 0.18, 0);

    const torsoGeo = createLatheGeometry(
      [
        [0.22, -0.1],
        [0.2, 0.06],
        [0.26, 0.24],
        [0.24, 0.34],
        [0.11, 0.38]
      ],
      22
    );
    this.addMesh(this.chest, torsoGeo, jerseyMat, 0, -0.06, 0);

    // Neck
    const neck = new THREE.Mesh(new THREE.CylinderGeometry(0.08, 0.08, 0.14, 12), skinMat);
    neck.position.set(0, 0.36, 0);
    this.chest.add(neck);

    // Head
    this.headPivot = this.createPivot(this.chest, 0, 0.42, 0);
    const headGeo = createLatheGeometry(
      [
        [0.11, 0],
        [0.22, 0.06],
        [0.27, 0.2],
        [0.27, 0.34],
        [0.22, 0.44],
        [0.08, 0.48]
      ],
      24
    );
    this.addMesh(this.headPivot, headGeo, skinMat, 0, 0, 0);

    for (const side of [-1, 1]) {
      const eye = new THREE.Mesh(new THREE.SphereGeometry(0.032, 10, 8), darkMat);
      setThreePosFromUnityXYZ(eye.position, side * 0.095, 0.22, 0.245);
      eye.scale.set(0.88, 1.12, 0.56);
      this.headPivot.add(eye);

      const catchlight = new THREE.Mesh(new THREE.SphereGeometry(0.011, 6, 6), whiteMat);
      setThreePosFromUnityXYZ(catchlight.position, side * 0.095 + 0.015, 0.24, 0.262);
      this.headPivot.add(catchlight);

      const blush = new THREE.Mesh(new THREE.SphereGeometry(0.03, 8, 6), blushMat);
      setThreePosFromUnityXYZ(blush.position, side * 0.155, 0.17, 0.22);
      blush.scale.set(1.03, 0.58, 0.34);
      this.headPivot.add(blush);
    }

    const hairBackGeo = createLatheGeometry(
      [
        [0.24, 0.12],
        [0.285, 0.24],
        [0.275, 0.36],
        [0.18, 0.46]
      ],
      20
    );
    this.addMesh(this.headPivot, hairBackGeo, hairMat, 0, 0.01, -0.02);

    const capGeo = createLatheGeometry(
      [
        [0.285, 0],
        [0.28, 0.08],
        [0.23, 0.17],
        [0.1, 0.21]
      ],
      22,
      false,
      true
    );
    this.addMesh(this.headPivot, capGeo, capMat, 0, 0.3, -0.01);

    const brimGeo = createCurvedBrimGeometry(0.36, 0.24, 0.045);
    this.addMesh(this.headPivot, brimGeo, brimMat, 0, 0.31, 0.16);

    // Bouncy ponytail for P0
    this.hasPonytail = isLocalPlayer;
    if (this.hasPonytail) {
      this.ponytailPivot = this.createPivot(this.headPivot, 0, 0.28, -0.26);
      const tailGeo = createLatheGeometry(
        [
          [0.035, -0.34],
          [0.092, -0.2],
          [0.085, -0.06],
          [0.048, 0]
        ],
        14
      );
      const tailMesh = this.addMesh(this.ponytailPivot, tailGeo, hairMat, 0, 0, 0);
      setUnityEuler(tailMesh, -28, 0, 0);

      const scrunchie = new THREE.Mesh(new THREE.CylinderGeometry(0.055, 0.055, 0.07, 10), bandMat);
      this.ponytailPivot.add(scrunchie);
    }

    // Left balance arm
    this.lShoulder = this.createPivot(this.chest, -0.27, 0.26, 0);
    const lSleeve = new THREE.Mesh(new THREE.SphereGeometry(0.08, 10, 8), jerseyMat);
    this.lShoulder.add(lSleeve);
    this.addMesh(this.lShoulder, armGeo, skinMat, 0, 0, 0);
    this.lElbow = this.createPivot(this.lShoulder, 0, -0.24, 0);
    this.addMesh(this.lElbow, armGeo, skinMat, 0, 0, 0);
    const lHand = new THREE.Mesh(new THREE.SphereGeometry(0.06, 8, 8), skinMat);
    lHand.position.set(0, -0.25, 0);
    this.lElbow.add(lHand);
    const lBand = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.07, 0.08, 10), bandMat);
    lBand.position.set(0, -0.18, 0);
    this.lElbow.add(lBand);

    // Right racket arm
    this.rShoulder = this.createPivot(this.chest, 0.27, 0.26, 0);
    const rSleeve = new THREE.Mesh(new THREE.SphereGeometry(0.08, 10, 8), jerseyMat);
    this.rShoulder.add(rSleeve);
    this.addMesh(this.rShoulder, armGeo, skinMat, 0, 0, 0);
    this.rElbow = this.createPivot(this.rShoulder, 0, -0.24, 0);
    this.addMesh(this.rElbow, armGeo, skinMat, 0, 0, 0);
    const rBand = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.07, 0.09, 10), bandMat);
    rBand.position.set(0, -0.18, 0);
    this.rElbow.add(rBand);
    this.rWrist = this.createPivot(this.rElbow, 0, -0.25, 0);
    const rHand = new THREE.Mesh(new THREE.SphereGeometry(0.06, 8, 8), skinMat);
    this.rWrist.add(rHand);

    this.buildProRacket(this.rWrist, isLocalPlayer ? accentHex : 0xff6b47);
  }

  private buildLeg(
    parent: THREE.Group,
    hx: number,
    hy: number,
    upperGeo: THREE.BufferGeometry,
    lowerGeo: THREE.BufferGeometry,
    shoeGeo: THREE.BufferGeometry,
    skinMat: THREE.Material,
    sockMat: THREE.Material,
    shoeMat: THREE.Material
  ): { hip: THREE.Group; knee: THREE.Group } {
    const hip = this.createPivot(parent, hx, hy, 0);
    this.addMesh(hip, upperGeo, skinMat, 0, 0, 0);
    const knee = this.createPivot(hip, 0, -0.26, 0);
    this.addMesh(knee, lowerGeo, skinMat, 0, 0, 0);
    const sock = new THREE.Mesh(new THREE.CylinderGeometry(0.075, 0.075, 0.18, 10), sockMat);
    sock.position.set(0, -0.24, 0);
    knee.add(sock);
    this.addMesh(knee, shoeGeo, shoeMat, 0, -0.37, 0.02);
    return { hip, knee };
  }

  private buildProRacket(wrist: THREE.Group, accentHex: number): void {
    const racket = this.createPivot(wrist, 0, -0.02, 0.02);
    setUnityEuler(racket, 72, 0, -8);
    racket.scale.setScalar(1.18);

    const gripMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createGripTexture(128, { r: 0.16, g: 0.18, b: 0.22 }, { r: 0.08, g: 0.09, b: 0.11 }),
      roughness: 0.85
    });
    const frameMat = this.makeStd(0x242933, 0.28, 0.45);
    const accentMat = this.makeStd(accentHex, 0.45);

    const butt = new THREE.Mesh(new THREE.CylinderGeometry(0.036, 0.036, 0.036, 10), accentMat);
    butt.position.set(0, 0.02, 0);
    racket.add(butt);

    const handle = new THREE.Mesh(new THREE.CylinderGeometry(0.028, 0.028, 0.26, 10), gripMat);
    handle.position.set(0, 0.15, 0);
    racket.add(handle);

    for (const side of [-1, 1]) {
      const strut = new THREE.Mesh(new THREE.CylinderGeometry(0.018, 0.018, 0.24, 8), frameMat);
      strut.position.set(side * 0.075, 0.36, 0);
      setUnityEuler(strut, 0, 0, -side * 34);
      racket.add(strut);
    }

    const bridge = new THREE.Mesh(new THREE.BoxGeometry(0.2, 0.028, 0.034), accentMat);
    bridge.position.set(0, 0.45, 0);
    racket.add(bridge);

    // Hollow elliptical tubular hoop
    this.addMesh(racket, createOvalTorusGeometry(0.23, 0.29, 0.022, 36, 10), frameMat, 0, 0.73, 0);

    const headBumper = new THREE.Mesh(new THREE.BoxGeometry(0.18, 0.03, 0.048), accentMat);
    headBumper.position.set(0, 1.02, 0);
    racket.add(headBumper);
    for (const side of [-1, 1]) {
      const sideAcc = new THREE.Mesh(new THREE.BoxGeometry(0.03, 0.14, 0.048), accentMat);
      sideAcc.position.set(side * 0.228, 0.73, 0);
      racket.add(sideAcc);
    }

    // See-through cross-hatched string bed
    const accentRgb = rgbFromHex(accentHex);
    const strMat = new THREE.MeshBasicMaterial({
      map: createStringGridTexture(
        256,
        { r: 0.96, g: 0.96, b: 0.92, a: 0.9 },
        { r: accentRgb.r, g: accentRgb.g, b: accentRgb.b, a: 0.85 }
      ),
      transparent: true,
      side: THREE.DoubleSide,
      depthWrite: false
    });
    const strMesh = new THREE.Mesh(createOvalDiscGeometry(0.218, 0.278, 32), strMat);
    strMesh.position.set(0, 0.73, 0);
    racket.add(strMesh);

    this.racketTip = new THREE.Object3D();
    this.racketTip.position.set(0, 1.02, 0);
    racket.add(this.racketTip);

    this.swingTrail = new RibbonTrail(this.scene, 18, 0.18, 0.42, 0.04, 0.06);
  }

  setReachRingVisible(visible: boolean): void {
    this.reachRingMesh.visible = visible;
  }

  triggerVisualHitStop(duration = CourtConstants.VisualHitStopDuration): void {
    this.swingHitStopTimer = Math.max(this.swingHitStopTimer, duration);
  }

  triggerSwing(isForehand: boolean, isServe: boolean, shotType: ShotType, _powerNorm: number): void {
    this.swingForehand = isForehand;
    this.swingServe = isServe;
    this.swingShotType = shotType;
    this.swingDuration = isServe ? 0.36 : shotType === ShotType.Smash ? 0.3 : 0.26;
    this.swingTimer = this.swingDuration;

    if (shotType === ShotType.Smash) this.swingTrail.setColor(0xff6b24, 0.9);
    else if (shotType === ShotType.Slice) this.swingTrail.setColor(0x42f0ff, 0.85);
    else if (shotType === ShotType.Lob) this.swingTrail.setColor(0xd68fff, 0.85);
    else this.swingTrail.setColor(0xffe647, 0.88);
    this.swingTrail.clear();
  }

  setWorldPose(
    worldPos: Vec3,
    forwardZSign: number,
    velocity: Vec3,
    ballPos: Vec3,
    ballActive: boolean,
    isCharging: boolean,
    isServingToss: boolean,
    preferForehand: boolean,
    _chargeShotType: ShotType,
    chargePowerNorm: number,
    ballHittable: boolean,
    isCelebrating: boolean,
    isSliding: boolean,
    dt: number
  ): void {
    this.clock += dt;
    setThreePosFromUnityXYZ(this.root.position, worldPos.x, worldPos.y, worldPos.z);
    const baseYaw = forwardZSign >= 0 ? 0 : 180;
    setUnityEuler(this.root, 0, baseYaw, 0);

    this.updateDustAndSkids(dt);

    const speed = Math.hypot(velocity.x, velocity.z);
    this.animTime += dt * (speed > 0.35 ? 12.2 : 3.6);

    const lateralV = velocity.x * forwardZSign;
    const forwardV = velocity.z * forwardZSign;
    const moveLeanFwd = clamp(forwardV * 1.9, -10, 15);
    const moveLeanSide = clamp(-lateralV * 1.8, -14, 14);

    if (isCelebrating) {
      const hop = Math.abs(Math.sin(this.animTime * 1.9)) * 0.44;
      this.pelvis.position.set(0, 0.68 + hop, 0);
      setUnityEuler(this.pelvis, -4, Math.sin(this.animTime) * 16, 0);
      setUnityEuler(this.chest, -10, 0, 0);
      setUnityEuler(this.rShoulder, -158, 0, 18);
      setUnityEuler(this.rElbow, -16, 0, 0);
      setUnityEuler(this.rWrist, 0, 0, 0);
      setUnityEuler(this.lShoulder, -148, 0, -18);
      setUnityEuler(this.lElbow, -18, 0, 0);
      this.setLegPose(this.lHip, this.lKnee, -18, 28);
      this.setLegPose(this.rHip, this.rKnee, -18, 28);
      this.updateSwingTrail(dt, false);
      this.updatePonytail(dt, velocity, forwardZSign);
      this.prevVel = { ...velocity };
      return;
    }

    if (isSliding) {
      const slideSign = lateralV >= -0.05 ? 1 : -1;
      this.pelvis.position.set(0, 0.44, 0);
      setUnityEuler(this.pelvis, 14, slideSign * 16, -slideSign * 22);
      setUnityEuler(this.torso, 0, 0, 0);
      setUnityEuler(this.chest, 10, -slideSign * 14, slideSign * 10);

      if (slideSign >= 0) {
        setUnityEuler(this.rHip, -38, 0, 24);
        setUnityEuler(this.rKnee, 10, 0, 0);
        setUnityEuler(this.lHip, -44, 0, -18);
        setUnityEuler(this.lKnee, 65, 0, 0);
      } else {
        setUnityEuler(this.lHip, -38, 0, -24);
        setUnityEuler(this.lKnee, 10, 0, 0);
        setUnityEuler(this.rHip, -44, 0, 18);
        setUnityEuler(this.rKnee, 65, 0, 0);
      }

      setUnityEuler(this.lShoulder, -24, -slideSign * 28, -52);
      setUnityEuler(this.lElbow, -18, 0, 0);
      setUnityEuler(this.rShoulder, -46, slideSign * 42, 44);
      setUnityEuler(this.rElbow, -18, 0, 0);
      setUnityEuler(this.rWrist, -16, 0, 0);

      this.updateSlideClayEffects(dt, worldPos, velocity);
    } else if (speed > 0.35) {
      const stride = Math.sin(this.animTime);
      const bob = Math.abs(Math.cos(this.animTime)) * 0.11;
      this.pelvis.position.set(0, 0.66 + bob, 0);
      setUnityEuler(this.pelvis, moveLeanFwd, 0, moveLeanSide);
      setUnityEuler(this.torso, 0, 0, 0);
      setUnityEuler(this.chest, 6, -stride * 10, 0);

      this.setLegPose(this.lHip, this.lKnee, -stride * 38, Math.max(8, stride > 0 ? stride * 52 : 12));
      this.setLegPose(this.rHip, this.rKnee, stride * 38, Math.max(8, stride < 0 ? -stride * 52 : 12));

      setUnityEuler(this.lShoulder, stride * 28 - 18, 0, -18);
      setUnityEuler(this.lElbow, -48, 0, 0);
      setUnityEuler(this.rShoulder, -stride * 14 - 26, -14, 18);
      setUnityEuler(this.rElbow, -42, 0, 0);
      setUnityEuler(this.rWrist, -10, 0, 0);
    } else {
      const bounce = Math.sin(this.animTime) * 0.025;
      this.pelvis.position.set(0, 0.61 + bounce, 0);
      setUnityEuler(this.pelvis, 10, 0, 0);
      setUnityEuler(this.torso, 0, 0, 0);
      setUnityEuler(this.chest, 8, 0, 0);

      this.setLegPose(this.lHip, this.lKnee, -22, 36);
      this.setLegPose(this.rHip, this.rKnee, -22, 36);

      setUnityEuler(this.rShoulder, -38, -24, 16);
      setUnityEuler(this.rElbow, -52, 0, 0);
      setUnityEuler(this.rWrist, -12, 0, 0);
      setUnityEuler(this.lShoulder, -46, 32, -14);
      setUnityEuler(this.lElbow, -54, 0, 0);
    }

    if (this.swingTimer > 0) {
      if (this.swingHitStopTimer > 0) this.swingHitStopTimer -= dt;
      else this.swingTimer -= dt;

      const p = 1 - clamp(this.swingTimer / this.swingDuration, 0, 1);
      const whip = 1 - Math.pow(1 - p, 3);
      this.updateSwingTrail(dt, this.swingTimer > 0.02);

      if (this.swingServe || this.swingShotType === ShotType.Smash) {
        const jump = Math.sin(p * Math.PI) * 0.42;
        this.pelvis.position.y += jump;
        setUnityEuler(this.chest, lerp(-24, 22, whip), lerp(26, -32, whip), 0);
        setUnityEuler(this.rShoulder, lerp(-172, -18, whip), lerp(25, -38, whip), 12);
        setUnityEuler(this.rElbow, lerp(-35, -10, whip), 0, 0);
        setUnityEuler(this.rWrist, lerp(-20, 38, whip), 0, 0);
        setUnityEuler(this.lShoulder, lerp(-145, 18, whip), 0, -18);
        setUnityEuler(this.lElbow, -28, 0, 0);
      } else if (this.swingShotType === ShotType.Slice) {
        const s = this.swingForehand ? 1 : -1;
        setUnityEuler(this.chest, 10, lerp(s * 42, -s * 28, whip), 0);
        setUnityEuler(this.rShoulder, lerp(-108, -14, whip), lerp(s * 68, -s * 38, whip), s * 32);
        setUnityEuler(this.rElbow, lerp(-45, -8, whip), 0, 0);
        setUnityEuler(this.rWrist, -24, 0, s * 18);
        setUnityEuler(this.lShoulder, -15, -s * 25, -24);
      } else if (this.swingForehand) {
        setUnityEuler(this.chest, 6, lerp(54, -52, whip), 0);
        setUnityEuler(this.rShoulder, lerp(-18, -92, whip), lerp(78, -88, whip), lerp(32, 22, whip));
        setUnityEuler(this.rElbow, lerp(-32, -58, whip), 0, 0);
        setUnityEuler(this.rWrist, lerp(-12, 26, whip), 0, -15 * whip);
        setUnityEuler(this.lShoulder, -38, -45, -28);
        setUnityEuler(this.lElbow, -52, 0, 0);
      } else {
        setUnityEuler(this.chest, 6, lerp(-58, 48, whip), 0);
        setUnityEuler(this.rShoulder, lerp(-18, -96, whip), lerp(-82, 76, whip), -28);
        setUnityEuler(this.rElbow, lerp(-36, -22, whip), 0, 0);
        setUnityEuler(this.rWrist, -12, 0, 18 * whip);
        setUnityEuler(this.lShoulder, lerp(-42, 22, whip), 30, -24);
      }
    } else if (isCharging) {
      this.updateSwingTrail(dt, false);
      const tremor = chargePowerNorm > 0.85 ? Math.sin(this.clock * 48) * 3.5 : 0;
      if (isServingToss) {
        this.pelvis.position.set(0, 0.57, 0);
        this.setLegPose(this.lHip, this.lKnee, -28, 48);
        this.setLegPose(this.rHip, this.rKnee, -22, 42);
        setUnityEuler(this.chest, -20, 34, -8);
        setUnityEuler(this.lShoulder, -168, 8, -10);
        setUnityEuler(this.lElbow, -6, 0, 0);
        setUnityEuler(this.rShoulder, -125 + tremor, 52, 34);
        setUnityEuler(this.rElbow, -98, 0, 0);
        setUnityEuler(this.rWrist, -24, 0, 0);
      } else if (preferForehand) {
        this.pelvis.position.set(0, 0.58, 0);
        this.setLegPose(this.lHip, this.lKnee, -26, 42);
        this.setLegPose(this.rHip, this.rKnee, -24, 44);
        setUnityEuler(this.chest, 10, 52 + tremor, 0);
        setUnityEuler(this.rShoulder, -24 + tremor, 76, 26);
        setUnityEuler(this.rElbow, -48, 0, 0);
        setUnityEuler(this.rWrist, -22, 0, 0);
        setUnityEuler(this.lShoulder, -74, 28, -20);
        setUnityEuler(this.lElbow, -16, 0, 0);
      } else {
        this.pelvis.position.set(0, 0.58, 0);
        this.setLegPose(this.lHip, this.lKnee, -26, 42);
        this.setLegPose(this.rHip, this.rKnee, -24, 44);
        setUnityEuler(this.chest, 10, -58 + tremor, 0);
        setUnityEuler(this.rShoulder, -30 + tremor, -76, -22);
        setUnityEuler(this.rElbow, -44, 0, 0);
        setUnityEuler(this.rWrist, -16, 0, 0);
        setUnityEuler(this.lShoulder, -52, 48, -12);
        setUnityEuler(this.lElbow, -48, 0, 0);
      }
    } else {
      this.updateSwingTrail(dt, false);
    }

    // Subtle head tracking toward live ball
    if (ballActive) {
      const tx = ballPos.x - worldPos.x;
      const ty = ballPos.y - 1.45;
      const tz = ballPos.z - worldPos.z;
      const relYaw = clamp((Math.atan2(tx * forwardZSign, tz * forwardZSign) * 180) / Math.PI, -40, 40);
      const relPitch = clamp((-Math.atan2(ty, Math.hypot(tx, tz) + 0.5) * 180) / Math.PI, -24, 16);
      const k = 1 - Math.exp(-10 * dt);
      this.headPivot.rotation.x = lerp(this.headPivot.rotation.x, (-relPitch * Math.PI) / 180, k);
      this.headPivot.rotation.y = lerp(this.headPivot.rotation.y, (-relYaw * 0.45 * Math.PI) / 180, k);
    } else {
      const k = 1 - Math.exp(-8 * dt);
      this.headPivot.rotation.x = lerp(this.headPivot.rotation.x, 0, k);
      this.headPivot.rotation.y = lerp(this.headPivot.rotation.y, 0, k);
    }

    this.updatePonytail(dt, velocity, forwardZSign);
    if (!isSliding) {
      this.updateFootClayDust(dt, worldPos, velocity, speed);
    }
    this.prevVel = { ...velocity };

    // Reach ring feedback
    const kRing = 1 - Math.exp(-14 * dt);
    const targetColor = ballHittable ? 0x47ff73 : isCharging ? 0xffd138 : 0xffffff;
    const targetOpacity = ballHittable ? 0.88 : isCharging ? 0.58 : 0.22;
    this.reachRingMat.color.lerp(new THREE.Color(targetColor), kRing);
    this.reachRingMat.opacity = lerp(this.reachRingMat.opacity, targetOpacity, kRing);
    const targetScale = ballHittable ? 1.12 : 1.0;
    const curScale = this.reachRingMesh.scale.x;
    this.reachRingMesh.scale.setScalar(lerp(curScale, targetScale, 1 - Math.exp(-12 * dt)));
  }

  private updateSwingTrail(dt: number, emit: boolean): void {
    this.swingTrail.emitting = emit;
    this.root.updateMatrixWorld(true);
    this.racketTip.getWorldPosition(this.tmpTipWorld);
    this.swingTrail.update(dt, this.tmpTipWorld, this.camera.position);
  }

  private updatePonytail(dt: number, velocity: Vec3, forwardZSign: number): void {
    if (!this.hasPonytail || !this.ponytailPivot) return;
    const spd = Math.hypot(velocity.x, velocity.y, velocity.z);
    const swingLag = clamp(spd * 4.2, 0, 36) + Math.sin(this.animTime * 1.4) * (spd > 0.35 ? 14 : 4);
    const sideLag = clamp(velocity.x * forwardZSign * 4.5, -26, 26);
    const k = 1 - Math.exp(-12 * dt);
    this.ponytailPivot.rotation.x = lerp(this.ponytailPivot.rotation.x, (-swingLag * Math.PI) / 180, k);
    this.ponytailPivot.rotation.z = lerp(this.ponytailPivot.rotation.z, (sideLag * Math.PI) / 180, k);
  }

  private updateFootClayDust(dt: number, worldPos: Vec3, velocity: Vec3, speed: number): void {
    if (this.footDustTimer > 0) this.footDustTimer -= dt;
    if (speed < 4.2 || this.footDustTimer > 0) return;

    const prevSpd = Math.hypot(this.prevVel.x, this.prevVel.z);
    const dot =
      prevSpd > 2 && speed > 0.1
        ? (this.prevVel.x * velocity.x + this.prevVel.z * velocity.z) / (prevSpd * speed)
        : 1;
    const sharpCut = dot < 0.82;
    this.footDustTimer = sharpCut ? 0.08 : 0.16;

    const count = sharpCut ? 4 : 2;
    for (let i = 0; i < count; i++) {
      this.spawnDust(
        worldPos.x + (Math.random() - 0.5) * 0.36,
        0.1,
        worldPos.z + (Math.random() - 0.5) * 0.36,
        (Math.random() - 0.5) * 1.1,
        0.7 + Math.random() * (sharpCut ? 1.3 : 0.7),
        (Math.random() - 0.5) * 1.1,
        0.16,
        sharpCut ? 0.36 : 0.28,
        0.32,
        0.48,
        0xd67547
      );
    }
  }

  private updateSlideClayEffects(dt: number, worldPos: Vec3, velocity: Vec3): void {
    this.slideDustTimer -= dt;
    if (this.slideDustTimer <= 0) {
      this.slideDustTimer = 0.05;
      for (let i = 0; i < 4; i++) {
        this.spawnDust(
          worldPos.x + (Math.random() - 0.5) * 0.45,
          0.14,
          worldPos.z + (Math.random() - 0.5) * 0.45,
          (Math.random() - 0.5) * 2.2,
          1.2 + Math.random() * 2.0,
          (Math.random() - 0.5) * 2.2,
          0.26,
          0.66,
          0.42,
          0.52,
          0xe69461
        );
      }
    }

    this.slideSkidTimer -= dt;
    if (this.slideSkidTimer <= 0) {
      this.slideSkidTimer = 0.038;
      const yaw = Math.atan2(velocity.x, -velocity.z);
      const mat = new THREE.MeshBasicMaterial({
        map: this.skidTex,
        color: 0x66240f,
        transparent: true,
        opacity: 0.54,
        depthWrite: false
      });
      const skid = new THREE.Mesh(this.dustGeo, mat);
      setThreePosFromUnityXYZ(skid.position, worldPos.x, 0.011, worldPos.z);
      skid.rotation.order = 'YXZ';
      skid.rotation.y = -yaw;
      skid.rotation.x = -Math.PI / 2;
      skid.scale.set(0.32, 0.72, 1);
      this.scene.add(skid);
      this.skidMarks.push({ mesh: skid, mat, age: 0, life: 4.5 });
    }
  }

  private spawnDust(
    x: number,
    y: number,
    z: number,
    vx: number,
    vy: number,
    vz: number,
    startSize: number,
    endSize: number,
    life: number,
    startAlpha: number,
    hex: number
  ): void {
    const mat = new THREE.MeshBasicMaterial({
      map: this.dustTex,
      color: hex,
      transparent: true,
      opacity: startAlpha,
      depthWrite: false
    });
    const mesh = new THREE.Mesh(this.dustGeo, mat);
    setThreePosFromUnityXYZ(mesh.position, x, y, z);
    mesh.scale.setScalar(startSize);
    this.scene.add(mesh);
    this.dustParticles.push({
      mesh,
      mat,
      vel: new THREE.Vector3(vx, vy, -vz),
      age: 0,
      life,
      startSize,
      endSize,
      startAlpha
    });
  }

  private updateDustAndSkids(dt: number): void {
    for (let i = this.dustParticles.length - 1; i >= 0; i--) {
      const p = this.dustParticles[i];
      p.age += dt;
      if (p.age >= p.life) {
        this.scene.remove(p.mesh);
        p.mat.dispose();
        this.dustParticles.splice(i, 1);
        continue;
      }
      const t = p.age / p.life;
      p.mesh.position.addScaledVector(p.vel, dt);
      p.mesh.quaternion.copy(this.camera.quaternion);
      p.mesh.scale.setScalar(lerp(p.startSize, p.endSize, t));
      p.mat.opacity = p.startAlpha * (1 - t);
    }

    for (let i = this.skidMarks.length - 1; i >= 0; i--) {
      const s = this.skidMarks[i];
      s.age += dt;
      if (s.age >= s.life) {
        this.scene.remove(s.mesh);
        s.mat.dispose();
        this.skidMarks.splice(i, 1);
        continue;
      }
      s.mat.opacity = 0.48 * (1 - s.age / s.life);
    }
  }

  private setLegPose(hip: THREE.Group, knee: THREE.Group, hipPitch: number, kneeFlex: number): void {
    setUnityEuler(hip, hipPitch, 0, 0);
    setUnityEuler(knee, kneeFlex, 0, 0);
  }

  private createPivot(parent: THREE.Object3D, lx: number, ly: number, lz: number): THREE.Group {
    const g = new THREE.Group();
    setThreePosFromUnityXYZ(g.position, lx, ly, lz);
    parent.add(g);
    return g;
  }

  private addMesh(
    parent: THREE.Object3D,
    geo: THREE.BufferGeometry,
    mat: THREE.Material,
    lx: number,
    ly: number,
    lz: number
  ): THREE.Mesh {
    const m = new THREE.Mesh(geo, mat);
    setThreePosFromUnityXYZ(m.position, lx, ly, lz);
    m.castShadow = true;
    m.receiveShadow = true;
    parent.add(m);
    return m;
  }

  private makeStd(colorHex: number, roughness = 0.8, metalness = 0): THREE.MeshStandardMaterial {
    return new THREE.MeshStandardMaterial({ color: colorHex, roughness, metalness });
  }
}
