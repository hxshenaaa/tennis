import * as THREE from 'three';
import { CourtConstants } from '../core/CourtConstants';
import { ShotType, type Vec3 } from '../core/GameTypes';
import { clamp01, deltaAngleDeg, lerp, SeededRng, setThreePosFromUnityXYZ, setUnityEuler } from '../core/MathCoords';
import type { CourtVisualAdapter } from '../gameplay/TennisMatchManager';
import {
  createCoastalOcean,
  createSunsetSkyDome,
  type AnimatedBackdropPart
} from './CoastalShaders';
import {
  createCoastalMountainRangeGeometry,
  createCurvedCylinderGeometry,
  createPalmFrondGeometry,
  createScallopedValanceGeometry
} from './ProceduralGeometry';
import {
  createAcrylicSurroundTexture,
  createDustyLineTexture,
  createNetTexture,
  createPalmTrunkTexture,
  createRealisticClayPBR,
  createSoftParticleTexture,
  createStripedCanopyTexture,
  createTravertinePaverTexture,
  createWallBannerTexture
} from './ProceduralTextures';

interface SpectatorRig {
  root: THREE.Group;
  head: THREE.Group;
  leftArm: THREE.Group;
  rightArm: THREE.Group;
  baseY: number;
  phaseOffset: number;
  facingYaw: number;
  unityPos: Vec3;
}

interface SailboatRig {
  root: THREE.Group;
  baseX: number;
  baseZUnity: number;
  speed: number;
  dir: number;
  phase: number;
  minX: number;
  maxX: number;
}

interface PalmCrownRig {
  pivot: THREE.Group;
  phase: number;
  amp: number;
}

/**
 * Mediterranean sunset coastal resort clay stadium with atmospheric sky dome,
 * animated coastal ocean shader with surf foam, sculpted 3D mountain ridges,
 * harbour pier & counter-rotating dual-rim Ferris wheel, animated sailboats,
 * stone balustrade with warm globe lamps, bougainvillea planters, tailored
 * scalloped bleacher canopies, and lush feathered palm trees.
 */
export class CourtSceneBuilder implements CourtVisualAdapter {
  readonly group = new THREE.Group();

  private serviceBoxHighlight!: THREE.Mesh;
  private skyDome!: AnimatedBackdropPart;
  private ocean!: AnimatedBackdropPart;
  private ferrisWheelPivot!: THREE.Group;
  private ferrisCabins: THREE.Group[] = [];
  private sailboats: SailboatRig[] = [];
  private palmCrowns: PalmCrownRig[] = [];

  private aimRayMesh!: THREE.Mesh;
  private aimRayMat!: THREE.MeshBasicMaterial;
  private aimCursorGroup!: THREE.Group;
  private aimCursorMat!: THREE.MeshBasicMaterial;
  private aimCenterDotMat!: THREE.MeshBasicMaterial;

  private spectators: SpectatorRig[] = [];
  private crowdCheerTimer = 0;
  private crowdTime = 0;
  private animClock = 0;

  buildCourt(scene: THREE.Scene): void {
    scene.add(this.group);
    this.setupLighting(scene);
    this.buildFloorAndLines();
    this.buildNet();
    this.buildWallsAndProps();
    this.buildCoveredBleachersAndCrowd();
    this.buildSunsetCoastalBackdrop();
    this.buildServiceBoxHighlight();
    this.buildAimVisuals();
  }

  update(dt: number): void {
    this.animClock += dt;

    if (this.skyDome) this.skyDome.update(this.animClock);
    if (this.ocean) this.ocean.update(this.animClock);

    if (this.ferrisWheelPivot) {
      this.ferrisWheelPivot.rotation.z += ((5.5 * Math.PI) / 180) * dt;
      // Keep every passenger gondola hanging vertically
      const invZ = -this.ferrisWheelPivot.rotation.z;
      for (let i = 0; i < this.ferrisCabins.length; i++) {
        this.ferrisCabins[i].rotation.z = invZ;
      }
    }

    // Gentle breeze sway on palm crowns
    for (let i = 0; i < this.palmCrowns.length; i++) {
      const pc = this.palmCrowns[i];
      pc.pivot.rotation.z = Math.sin(this.animClock * 1.15 + pc.phase) * pc.amp;
      pc.pivot.rotation.x = Math.cos(this.animClock * 0.85 + pc.phase * 1.3) * (pc.amp * 0.65);
    }

    // Slowly drifting & bobbing sailboats on the sunset bay
    for (let i = 0; i < this.sailboats.length; i++) {
      const b = this.sailboats[i];
      b.baseX += b.speed * b.dir * dt;
      if (b.baseX > b.maxX) {
        b.baseX = b.maxX;
        b.dir = -1;
      } else if (b.baseX < b.minX) {
        b.baseX = b.minX;
        b.dir = 1;
      }
      const bob = Math.sin(this.animClock * 1.6 + b.phase) * 0.08;
      const roll = Math.sin(this.animClock * 1.2 + b.phase * 0.7) * 0.045;
      setThreePosFromUnityXYZ(b.root.position, b.baseX, -1.16 + bob, b.baseZUnity);
      b.root.rotation.y = b.dir > 0 ? 0 : Math.PI;
      b.root.rotation.x = roll;
    }
  }

  triggerCrowdCheer(duration = 2.0): void {
    this.crowdCheerTimer = Math.max(this.crowdCheerTimer, duration);
  }

  updateCrowd(dt: number, ballPos: Vec3, ballActive: boolean): void {
    this.crowdTime += dt;
    const cheering = this.crowdCheerTimer > 0;
    if (cheering) this.crowdCheerTimer -= dt;

    const kHead = 1 - Math.exp(-7 * dt);
    const kIdle = 1 - Math.exp(-5 * dt);
    const kArm = 1 - Math.exp(-8 * dt);

    for (let i = 0; i < this.spectators.length; i++) {
      const sp = this.spectators[i];
      const phase = this.crowdTime * (cheering ? 12 : 2.8) + sp.phaseOffset;
      const hop = cheering ? Math.abs(Math.sin(phase)) * 0.22 : Math.sin(phase) * 0.02;
      sp.root.position.y = sp.baseY + hop;

      let targetHeadYaw = 0;
      if (ballActive) {
        const dx = ballPos.x - sp.unityPos.x;
        const dz = ballPos.z - sp.unityPos.z;
        const worldYaw = (Math.atan2(dx, dz) * 180) / Math.PI;
        targetHeadYaw = Math.max(-36, Math.min(36, deltaAngleDeg(sp.facingYaw, worldYaw)));
      }
      const targetRadY = (-targetHeadYaw * Math.PI) / 180;
      sp.head.rotation.y = lerp(sp.head.rotation.y, targetRadY, ballActive ? kHead : kIdle);

      if (cheering) {
        const wave = Math.sin(phase * 1.4) * 20;
        setUnityEuler(sp.leftArm, -152 + wave, 0, -18);
        setUnityEuler(sp.rightArm, -152 - wave, 0, 18);
      } else {
        sp.leftArm.rotation.x = lerp(sp.leftArm.rotation.x, (22 * Math.PI) / 180, kArm);
        sp.leftArm.rotation.z = lerp(sp.leftArm.rotation.z, (-10 * Math.PI) / 180, kArm);
        sp.rightArm.rotation.x = lerp(sp.rightArm.rotation.x, (22 * Math.PI) / 180, kArm);
        sp.rightArm.rotation.z = lerp(sp.rightArm.rotation.z, (10 * Math.PI) / 180, kArm);
      }
    }
  }

  setTargetServiceBox(
    visible: boolean,
    receiverSideSign: number,
    isDeuceSide: boolean,
    serverIndex: number
  ): void {
    this.serviceBoxHighlight.visible = visible;
    if (!visible) return;

    const fwdSign = serverIndex === 0 ? 1 : -1;
    const targetBoxSideX = (isDeuceSide ? -1 : 1) * fwdSign;
    const centerX = targetBoxSideX * (CourtConstants.SinglesHalfWidth * 0.5);
    const centerZ = receiverSideSign * (CourtConstants.ServiceLineZ * 0.5);

    setThreePosFromUnityXYZ(this.serviceBoxHighlight.position, centerX, 0.009, centerZ);
    this.serviceBoxHighlight.scale.set(
      CourtConstants.SinglesHalfWidth - 0.08,
      CourtConstants.ServiceLineZ - 0.08,
      1
    );
  }

  setAimVisualVisible(
    visible: boolean,
    playerOrigin: Vec3,
    groundTarget: Vec3,
    chargePower: number,
    shotType: ShotType
  ): void {
    this.aimRayMesh.visible = visible;
    this.aimCursorGroup.visible = visible;
    if (!visible) return;

    let colorHex = 0xffffff;
    let alpha = 0.36;
    if (chargePower <= 0.01) {
      colorHex = 0xffffff;
      alpha = 0.34;
    } else if (chargePower < 0.25) {
      colorHex = 0x73ccff;
      alpha = 0.72;
    } else if (chargePower < 0.65) {
      colorHex = 0x47ff73;
      alpha = 0.86;
    } else if (chargePower < CourtConstants.ChargeOverchargeThreshold) {
      colorHex = 0xffd129;
      alpha = 0.92;
    } else {
      colorHex = 0xff332e;
      alpha = 0.65 + 0.35 * Math.sin(this.animClock * 22);
    }

    if (
      shotType === ShotType.Slice &&
      chargePower > 0.01 &&
      chargePower < CourtConstants.ChargeOverchargeThreshold
    ) {
      colorHex = 0x40ebff;
      alpha = 0.88;
    } else if (
      shotType === ShotType.Lob &&
      chargePower > 0.01 &&
      chargePower < CourtConstants.ChargeOverchargeThreshold
    ) {
      colorHex = 0xd68fff;
      alpha = 0.88;
    }

    const p0x = playerOrigin.x;
    const p0z = -playerOrigin.z;
    const p1x = groundTarget.x;
    const p1z = -groundTarget.z;
    const dx = p1x - p0x;
    const dz = p1z - p0z;
    const len = Math.hypot(dx, dz);
    const width = chargePower > 0.01 ? lerp(0.06, 0.14, clamp01(chargePower / 1.1)) : 0.045;

    this.aimRayMesh.position.set((p0x + p1x) * 0.5, 0.045, (p0z + p1z) * 0.5);
    this.aimRayMesh.rotation.set(-Math.PI / 2, 0, Math.atan2(-dz, dx));
    this.aimRayMesh.scale.set(Math.max(0.05, len), width, 1);
    this.aimRayMat.color.setHex(colorHex);
    this.aimRayMat.opacity = alpha;

    this.aimCursorGroup.position.set(p1x, 0.042, p1z);
    const ringScale =
      chargePower > 0.01 ? lerp(0.75, 1.35, clamp01(chargePower / 1.2)) : 0.82;
    this.aimCursorGroup.scale.setScalar(ringScale);
    this.aimCursorMat.color.setHex(colorHex);
    this.aimCursorMat.opacity = alpha;
    this.aimCenterDotMat.color.setHex(colorHex);
    this.aimCenterDotMat.opacity = alpha;
  }

  private setupLighting(scene: THREE.Scene): void {
    scene.background = new THREE.Color(0xf0a078);
    scene.fog = new THREE.Fog(0xf0a078, 78, 225);

    // Warm sunset sky + soft terracotta ground hemisphere bounce
    const hemi = new THREE.HemisphereLight(0xf6c9b2, 0x6a4b44, 1.0);
    scene.add(hemi);

    // Golden sunset key light with crisp soft shadows
    const key = new THREE.DirectionalLight(0xffe0b5, 1.6);
    setThreePosFromUnityXYZ(key.position, 22, 24, -26);
    key.castShadow = true;
    key.shadow.mapSize.set(2048, 2048);
    key.shadow.camera.near = 5;
    key.shadow.camera.far = 98;
    const d = 26;
    key.shadow.camera.left = -d;
    key.shadow.camera.right = d;
    key.shadow.camera.top = d;
    key.shadow.camera.bottom = -d;
    key.shadow.bias = -0.0005;
    key.shadow.normalBias = 0.03;
    scene.add(key);

    // Cool twilight-blue opposite fill light so shadows look rich & dimensional
    const fill = new THREE.DirectionalLight(0x9ab8ed, 0.58);
    setThreePosFromUnityXYZ(fill.position, -20, 22, 26);
    scene.add(fill);
  }

  private buildFloorAndLines(): void {
    // Travertine sandstone promenade deck extending cleanly to the seawall edges (z = ±24)
    const deckMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createTravertinePaverTexture(256),
      roughness: 0.88,
      metalness: 0
    });
    const deck = this.createBox('CoastalDeck', 0, -0.45, 0, 128, 0.4, 48, deckMat);
    deck.receiveShadow = true;

    // Dressed stone seawall coping curb along North & South promenade edges
    const seawallMat = this.makeStd(0xc9b49a, 0.86);
    for (const zDir of [1, -1]) {
      this.createBox(`Seawall_${zDir}`, 0, -0.82, zDir * 24.15, 128, 1.15, 0.7, seawallMat);
      // Warm sandy beach apron meeting the surf foam
      const sandMat = this.makeStd(0xe3c396, 0.96);
      const sand = this.createBox(`BeachApron_${zDir}`, 0, -1.16, zDir * 25.4, 128, 0.25, 3.0, sandMat, false);
      sand.receiveShadow = true;
    }

    // Matte tournament emerald-teal acrylic outer court surround
    const surroundMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createAcrylicSurroundTexture(256),
      roughness: 0.9,
      metalness: 0
    });
    const surround = this.createBox('OuterSurround', 0, -0.13, 0, 26, 0.2, 38, surroundMat);
    surround.receiveShadow = true;

    const clayW = CourtConstants.DoublesHalfWidth * 2 + 1.8;
    const clayL = CourtConstants.CourtHalfLength * 2 + 2.8;

    const curbMat = this.makeStd(0x753621, 0.92);
    const curb = this.createBox('ClayCurb', 0, -0.022, 0, clayW + 0.3, 0.038, clayL + 0.3, curbMat);
    curb.receiveShadow = true;

    const { albedo, normalMap } = createRealisticClayPBR(1024, 512, 512);
    const clayMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: albedo,
      normalMap,
      normalScale: new THREE.Vector2(0.45, 0.45),
      roughness: 0.94,
      metalness: 0
    });
    const clayFloor = new THREE.Mesh(new THREE.PlaneGeometry(clayW, clayL), clayMat);
    clayFloor.name = 'ClayCourt';
    clayFloor.rotation.x = -Math.PI / 2;
    clayFloor.position.set(0, 0, 0);
    clayFloor.receiveShadow = true;
    this.group.add(clayFloor);

    const netShadow = new THREE.Mesh(
      new THREE.PlaneGeometry(CourtConstants.NetHalfWidth * 2, 0.36),
      new THREE.MeshBasicMaterial({
        color: 0x2e1208,
        transparent: true,
        opacity: 0.22,
        depthWrite: false
      })
    );
    netShadow.rotation.x = -Math.PI / 2;
    netShadow.position.set(0, 0.002, 0);
    this.group.add(netShadow);

    // Dusty chalk/PVC ITF court lines
    const lineMat = new THREE.MeshStandardMaterial({
      color: 0xf2ebe0,
      map: createDustyLineTexture(128),
      roughness: 0.92,
      metalness: 0
    });
    const lw = 0.085;
    const ly = 0.004;
    const hl = CourtConstants.CourtHalfLength;
    const dw = CourtConstants.DoublesHalfWidth;
    const sw = CourtConstants.SinglesHalfWidth;
    const sl = CourtConstants.ServiceLineZ;

    this.createLine(0, ly, -hl, dw * 2 + lw, lw, lineMat);
    this.createLine(0, ly, hl, dw * 2 + lw, lw, lineMat);
    this.createLine(-dw, ly, 0, lw, hl * 2, lineMat);
    this.createLine(dw, ly, 0, lw, hl * 2, lineMat);
    this.createLine(-sw, ly, 0, lw, hl * 2, lineMat);
    this.createLine(sw, ly, 0, lw, hl * 2, lineMat);
    this.createLine(0, ly, -sl, sw * 2, lw, lineMat);
    this.createLine(0, ly, sl, sw * 2, lw, lineMat);
    this.createLine(0, ly, 0, lw, sl * 2, lineMat);
    this.createLine(0, ly, -hl + 0.14, lw, 0.28, lineMat);
    this.createLine(0, ly, hl - 0.14, lw, 0.28, lineMat);
  }

  private buildNet(): void {
    const postMat = this.makeStd(0x1c212b, 0.38, 0.2);
    const tapeMat = this.makeStd(0xfafafa, 0.8);
    const brassMat = this.makeStd(0xebc74d, 0.35, 0.6);
    const nhw = CourtConstants.NetHalfWidth;

    for (const side of [-1, 1]) {
      const post = new THREE.Mesh(
        new THREE.CylinderGeometry(0.06, 0.06, CourtConstants.NetPostHeight + 0.08, 14),
        postMat
      );
      post.position.set(side * nhw, CourtConstants.NetPostHeight * 0.5, 0);
      post.castShadow = true;
      post.receiveShadow = true;
      this.group.add(post);

      this.createBox('PostBase', side * nhw, 0.04, 0, 0.24, 0.08, 0.24, postMat);
      this.createSphere('PostCap', side * nhw, CourtConstants.NetPostHeight + 0.04, 0, 0.15, 0.1, 0.15, brassMat);
    }

    const netMat = new THREE.MeshBasicMaterial({
      map: createNetTexture(64),
      color: 0xf5f5f5,
      transparent: true,
      opacity: 0.88,
      side: THREE.DoubleSide,
      depthWrite: false
    });
    const netMesh = new THREE.Mesh(
      new THREE.PlaneGeometry(nhw * 2, CourtConstants.NetCenterHeight + 0.04),
      netMat
    );
    netMesh.position.set(0, CourtConstants.NetCenterHeight * 0.5 + 0.02, 0);
    this.group.add(netMesh);

    const tapeSegs = 20;
    const spine: THREE.Vector3[] = [];
    const radii: number[] = [];
    for (let i = 0; i <= tapeSegs; i++) {
      const x = lerp(-nhw, nhw, i / tapeSegs);
      const norm = Math.abs(x) / nhw;
      const y = lerp(CourtConstants.NetCenterHeight + 0.02, CourtConstants.NetPostHeight, norm * norm);
      spine.push(new THREE.Vector3(x, y, 0));
      radii.push(0.038);
    }
    const tapeMesh = new THREE.Mesh(createCurvedCylinderGeometry(spine, radii, 8), tapeMat);
    tapeMesh.castShadow = true;
    this.group.add(tapeMesh);

    this.createBox(
      'NetCenterStrap',
      0,
      CourtConstants.NetCenterHeight * 0.5,
      0,
      0.065,
      CourtConstants.NetCenterHeight + 0.02,
      0.065,
      tapeMat
    );
  }

  private buildWallsAndProps(): void {
    const wallMat = this.makeStd(0x0f474d, 0.8);
    const trimMat = this.makeStd(0xf2cc57, 0.62);
    const whiteMat = this.makeStd(0xf5f5f7, 0.82);
    const benchWood = this.makeStd(0xc27d45, 0.78);
    const metalDark = this.makeStd(0x2e3842, 0.45, 0.4);
    const coolerRed = this.makeStd(0xdb382b, 0.62);
    const bottleTeal = this.makeStd(0x24b0a8, 0.42);
    const bottleGold = this.makeStd(0xf5c842, 0.42);
    const terraMat = this.makeStd(0xba6242, 0.86);
    const boxwoodMat = this.makeStd(0x276e36, 0.88);
    const boxwoodLitMat = this.makeStd(0x3a8c44, 0.86);

    this.createBox('WallNorth', 0, 0.72, 17.0, 20.6, 1.44, 0.45, wallMat);
    this.createBox('WallNorthTrim', 0, 1.48, 17.0, 20.8, 0.1, 0.52, trimMat);
    this.createBox('WallWest', -10.1, 0.72, 0, 0.45, 1.44, 34.4, wallMat);
    this.createBox('WallEast', 10.1, 0.72, 0, 0.45, 1.44, 34.4, wallMat);
    this.createBox('WallSouth', 0, 0.72, -17.0, 20.6, 1.44, 0.45, wallMat);
    this.createBox('WallSouthTrim', 0, 1.48, -17.0, 20.8, 0.1, 0.52, trimMat);

    const bannerMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createWallBannerTexture(512, 64),
      roughness: 0.82
    });
    this.createBox('BannerNorthL', -5.0, 0.78, 16.72, 7.6, 0.88, 0.06, bannerMat);
    this.createBox('BannerNorthR', 5.0, 0.78, 16.72, 7.6, 0.88, 0.06, bannerMat);
    this.createBox('BannerSouthL', -5.0, 0.78, -16.72, 7.6, 0.88, 0.06, bannerMat);
    this.createBox('BannerSouthR', 5.0, 0.78, -16.72, 7.6, 0.88, 0.06, bannerMat);

    // Slatted player benches, folded towels, sports bottles & coolers
    for (const side of [-1, 1]) {
      const bx = side * 8.2;
      this.createBox('BenchLegF', bx, 0.2, 1.1, 0.68, 0.4, 0.1, metalDark);
      this.createBox('BenchLegB', bx, 0.2, 3.3, 0.68, 0.4, 0.1, metalDark);
      for (let sl = 0; sl < 3; sl++) {
        this.createBox('BenchSlat', bx + (sl - 1) * 0.22, 0.42, 2.2, 0.18, 0.08, 2.75, benchWood);
      }
      this.createBox('BenchBack', bx + side * 0.34, 0.78, 2.2, 0.08, 0.46, 2.75, benchWood);
      this.createBox('PlayerTowel', bx, 0.5, 1.5, 0.42, 0.09, 0.52, whiteMat);

      // Pair of sports water bottles beside the bench
      const b1 = new THREE.Mesh(new THREE.CylinderGeometry(0.065, 0.07, 0.28, 10), bottleTeal);
      setThreePosFromUnityXYZ(b1.position, bx - side * 0.12, 0.6, 2.55);
      b1.castShadow = true;
      this.group.add(b1);
      const b2 = new THREE.Mesh(new THREE.CylinderGeometry(0.065, 0.07, 0.24, 10), bottleGold);
      setThreePosFromUnityXYZ(b2.position, bx + side * 0.06, 0.58, 2.72);
      b2.castShadow = true;
      this.group.add(b2);

      this.createBox('CoolerBody', bx, 0.32, -1.6, 0.72, 0.64, 0.92, coolerRed);
      this.createBox('CoolerLid', bx, 0.67, -1.6, 0.78, 0.1, 0.98, whiteMat);
      this.createBox('CoolerSpout', bx - side * 0.38, 0.22, -1.6, 0.09, 0.09, 0.09, whiteMat);
    }

    // 4 sculpted corner terracotta tub planters (well outside playable court bounds)
    const corners: Array<[number, number]> = [
      [-8.8, 15.4],
      [8.8, 15.4],
      [-8.8, -15.4],
      [8.8, -15.4]
    ];
    for (const [cx, cz] of corners) {
      const pot = new THREE.Mesh(new THREE.CylinderGeometry(0.46, 0.34, 0.62, 12), terraMat);
      setThreePosFromUnityXYZ(pot.position, cx, 0.31, cz);
      pot.castShadow = true;
      pot.receiveShadow = true;
      this.group.add(pot);

      const rim = new THREE.Mesh(new THREE.CylinderGeometry(0.51, 0.49, 0.1, 12), terraMat);
      setThreePosFromUnityXYZ(rim.position, cx, 0.62, cz);
      this.group.add(rim);

      this.createSphere('CornerBushMain', cx, 0.92, cz, 0.85, 0.72, 0.85, boxwoodMat);
      this.createSphere('CornerBushTop', cx + 0.18, 1.12, cz - 0.12, 0.54, 0.52, 0.54, boxwoodLitMat);
    }

    this.buildUmpireChair(-7.6, 0, 0, whiteMat, metalDark, trimMat);
  }

  private buildUmpireChair(
    px: number,
    py: number,
    pz: number,
    whiteMat: THREE.Material,
    metalMat: THREE.Material,
    goldMat: THREE.Material
  ): void {
    for (const lx of [-0.32, 0.32]) {
      for (const lz of [-0.32, 0.32]) {
        this.createBox('UmpLeg', px + lx, py + 0.95, pz + lz, 0.08, 1.9, 0.08, metalMat);
      }
    }
    // Ladder rungs on South side of umpire chair
    for (let r = 0; r < 5; r++) {
      this.createBox(`UmpRung_${r}`, px, py + 0.32 + r * 0.34, pz - 0.33, 0.64, 0.045, 0.045, whiteMat);
    }

    this.createBox('Platform', px, py + 1.85, pz, 0.82, 0.09, 0.82, whiteMat);
    this.createBox('Seat', px - 0.08, py + 2.22, pz, 0.56, 0.1, 0.56, goldMat);
    this.createBox('Back', px - 0.34, py + 2.58, pz, 0.08, 0.68, 0.56, whiteMat);
    // Side armrest writing desk & miniature microphone gooseneck
    this.createBox('UmpDesk', px + 0.16, py + 2.38, pz + 0.34, 0.44, 0.05, 0.24, whiteMat);
    this.createBox('UmpMicStem', px + 0.32, py + 2.58, pz + 0.32, 0.025, 0.4, 0.025, metalMat);
    this.createSphere('UmpMicHead', px + 0.28, py + 2.79, pz + 0.24, 0.07, 0.07, 0.07, metalMat);

    this.createBox('ShadePole', px - 0.32, py + 2.95, pz, 0.06, 1.2, 0.06, metalMat);
    this.createBox('ShadeCanopy', px, py + 3.55, pz, 1.55, 0.08, 1.35, whiteMat);

    this.buildSeatedSpectator(
      { x: px + 0.04, y: py + 2.3, z: pz },
      90,
      0x243d6b,
      0xf2ccad,
      0x2e2933,
      0x1f2433,
      false,
      0.5
    );
  }

  private buildCoveredBleachersAndCrowd(): void {
    const stepMat = this.makeStd(0x0f454a, 0.82);
    const stuccoEndMat = this.makeStd(0xefe3cf, 0.88);
    const woodDeckMat = this.makeStd(0xb88a5c, 0.84);
    const railMat = this.makeStd(0xf5cc47, 0.58, 0.25);
    const postMat = this.makeStd(0x28363e, 0.45, 0.35);
    const soffitLightMat = new THREE.MeshBasicMaterial({ color: 0xffe9b5 });

    // Clean resort awning stripes: horizontal bands with repeat (1, 10) on roof (no UV rotation!)
    const canopyTex = createStripedCanopyTexture(256, 256, true);
    const canopyRoofMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: canopyTex,
      roughness: 0.88,
      side: THREE.DoubleSide
    });
    const canopyDeckMat = this.makeStd(0x133836, 0.82);
    const valanceTex = createStripedCanopyTexture(256, 256, false);
    const valanceMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: valanceTex,
      roughness: 0.88,
      side: THREE.DoubleSide
    });
    const valanceGeo = createScallopedValanceGeometry(26.2, 0.38, 20);
    const canopyTiltDeg = 11;
    const canopyTiltRad = (canopyTiltDeg * Math.PI) / 180;
    const cosTilt = Math.cos(canopyTiltRad);
    const sinTilt = Math.sin(canopyTiltRad);
    const canopyCenterX = 12.08;
    const canopyCenterY = 5.88;
    const canopyHalfW = 2.275; // 4.55 / 2
    const roofYAtX = (absX: number) => canopyCenterY + (absX - canopyCenterX) * Math.tan(canopyTiltRad);

    const shirts = [0x3894eb, 0xf05c47, 0xfacc3d, 0x42c78a, 0xf580ad, 0x9470e6, 0xf5f5fa, 0xf59433];
    const skins = [0xffd9b8, 0xf0c299, 0xd6a37a];
    const hairs = [0x33241f, 0x754729, 0xdbad57, 0x24242e];
    const pants = [0x2e4266, 0xd1c2a3, 0x383842];

    let seed = 0;
    for (const side of [-1, 1]) {
      const yaw = side < 0 ? 90 : -90;

      // Tiered stands + stucco end caps
      this.createBox(`BleacherT1_${side}`, side * 11.45, 0.62, 0, 1.65, 1.24, 25.0, stepMat);
      this.createBox(`BleacherT1W_${side}`, side * 11.45, 1.26, 0, 1.7, 0.08, 25.0, woodDeckMat);
      this.createBox(`BleacherRail_${side}`, side * 10.65, 1.56, 0, 0.08, 0.08, 25.0, railMat);

      this.createBox(`BleacherT2_${side}`, side * 13.05, 1.22, 0, 1.65, 2.44, 25.0, stepMat);
      this.createBox(`BleacherT2W_${side}`, side * 13.05, 2.46, 0, 1.7, 0.08, 25.0, woodDeckMat);
      this.createBox(`BleacherBack_${side}`, side * 13.92, 2.15, 0, 0.18, 4.3, 25.2, stepMat);

      // End walls capping both ends of each stand
      for (const ez of [-12.6, 12.6]) {
        this.createBox(`BleacherEnd_${side}_${ez}`, side * 12.25, 1.28, ez, 3.4, 2.56, 0.24, stuccoEndMat);
        this.createBox(`BleacherEndCap_${side}_${ez}`, side * 12.25, 2.6, ez, 3.5, 0.1, 0.34, railMat);
      }

      // Cantilevered steel support posts + curved roof ribs strictly beneath the roof underside
      const postTopY = roofYAtX(13.85) - 0.12;
      const postBottomY = 2.55;
      const postH = postTopY - postBottomY;
      for (const pz of [-11.5, -3.8, 3.8, 11.5]) {
        this.createBox(
          `CanopyPost_${side}_${pz}`,
          side * 13.85,
          postBottomY + postH * 0.5,
          pz,
          0.18,
          postH,
          0.18,
          postMat
        );
        const ribSpine = [
          new THREE.Vector3(side * 13.85, postTopY - 0.85, -pz),
          new THREE.Vector3(side * 13.55, roofYAtX(13.55) - 0.22, -pz),
          new THREE.Vector3(side * 12.08, roofYAtX(12.08) - 0.2, -pz),
          new THREE.Vector3(side * 10.15, roofYAtX(10.15) - 0.2, -pz)
        ];
        const ribMesh = new THREE.Mesh(
          createCurvedCylinderGeometry(ribSpine, [0.085, 0.075, 0.065, 0.05], 8),
          postMat
        );
        ribMesh.castShadow = true;
        this.group.add(ribMesh);

        // Warm soffit downlight puck tucked cleanly beneath the deck backing
        this.createSphere(
          `SoffitLight_${side}_${pz}`,
          side * 11.8,
          roofYAtX(11.8) - 0.14,
          pz,
          0.24,
          0.08,
          0.24,
          soffitLightMat,
          false
        );
      }

      // Clean awning roof strictly over the bleachers (x from side*9.85 to side*14.30, z from -13.1 to +13.1)
      const roofGroup = new THREE.Group();
      setThreePosFromUnityXYZ(roofGroup.position, side * canopyCenterX, canopyCenterY, 0);
      setUnityEuler(roofGroup, 0, 0, side * canopyTiltDeg);

      const roofDeck = new THREE.Mesh(new THREE.BoxGeometry(4.55, 0.08, 26.2), canopyDeckMat);
      roofDeck.position.set(0, -0.045, 0);
      roofDeck.castShadow = true;
      roofDeck.receiveShadow = true;
      roofGroup.add(roofDeck);

      // PlaneGeometry rotated ONLY around X (NO rotation.y!) so 4.55 spans X and 26.2 spans Z
      const roofPlane = new THREE.Mesh(new THREE.PlaneGeometry(4.55, 26.2), canopyRoofMat);
      roofPlane.rotation.x = -Math.PI / 2;
      roofPlane.position.set(0, 0.002, 0);
      roofPlane.castShadow = true;
      roofPlane.receiveShadow = true;
      roofGroup.add(roofPlane);
      this.group.add(roofGroup);

      // Scalloped front valance mounted OUTSIDE roofGroup so it hangs 100% plumb vertically!
      const eaveX = side * (canopyCenterX - 2.26 * cosTilt);
      const eaveY = canopyCenterY - 2.26 * sinTilt;
      const val = new THREE.Mesh(valanceGeo, valanceMat);
      setThreePosFromUnityXYZ(val.position, eaveX, eaveY, 0);
      this.group.add(val);

      // Seated chibi spectators across Tier 1 & Tier 2
      for (let i = -4; i <= 4; i++) {
        if ((i + seed) % 7 === 0) continue;
        const zPos = i * 2.45 + ((seed % 3) - 1) * 0.18;
        this.buildSeatedSpectator(
          { x: side * 11.35, y: 1.32, z: zPos },
          yaw,
          shirts[(seed * 3) % shirts.length],
          skins[seed % skins.length],
          hairs[(seed * 5) % hairs.length],
          pants[(seed * 2) % pants.length],
          seed % 3 === 0,
          seed * 0.9
        );
        seed++;
      }
      for (let i = -4; i <= 4; i++) {
        if ((i + seed) % 5 === 0) continue;
        const zPos = i * 2.55 + 0.45;
        this.buildSeatedSpectator(
          { x: side * 12.95, y: 2.52, z: zPos },
          yaw,
          shirts[(seed * 3 + 2) % shirts.length],
          skins[(seed + 1) % skins.length],
          hairs[(seed * 7) % hairs.length],
          pants[(seed + 1) % pants.length],
          seed % 2 === 0,
          seed * 1.1
        );
        seed++;
      }
    }
  }

  private buildSeatedSpectator(
    unityPos: Vec3,
    facingYaw: number,
    shirtHex: number,
    skinHex: number,
    hairHex: number,
    pantsHex: number,
    hasSunHat: boolean,
    phaseOffset: number
  ): void {
    const root = new THREE.Group();
    setThreePosFromUnityXYZ(root.position, unityPos.x, unityPos.y, unityPos.z);
    setUnityEuler(root, 0, facingYaw, 0);
    this.group.add(root);

    const shirtMat = this.makeStd(shirtHex, 0.82);
    const skinMat = this.makeStd(skinHex, 0.86);
    const hairMat = this.makeStd(hairHex, 0.78);
    const pantsMat = this.makeStd(pantsHex, 0.86);
    const hatColor = new THREE.Color(shirtHex).lerp(new THREE.Color(0xfaf0cc), 0.72);
    const hatMat = this.makeStd(hatColor.getHex(), 0.84);

    const torso = new THREE.Mesh(new THREE.CapsuleGeometry(0.22, 0.16, 6, 10), shirtMat);
    torso.position.set(0, 0.44, 0);
    torso.scale.set(1, 1, 0.78);
    torso.castShadow = true;
    root.add(torso);

    for (const leg of [-1, 1]) {
      const thigh = new THREE.Mesh(new THREE.CapsuleGeometry(0.085, 0.22, 4, 8), pantsMat);
      thigh.position.set(leg * 0.12, 0.14, -0.22);
      thigh.rotation.x = Math.PI / 2;
      root.add(thigh);

      const shin = new THREE.Mesh(new THREE.CapsuleGeometry(0.075, 0.18, 4, 8), skinMat);
      shin.position.set(leg * 0.12, -0.08, -0.36);
      root.add(shin);
    }

    const head = new THREE.Group();
    head.position.set(0, 0.78, 0);
    root.add(head);

    const skull = new THREE.Mesh(new THREE.SphereGeometry(0.21, 12, 10), skinMat);
    skull.position.set(0, 0.18, 0);
    head.add(skull);

    const hair = new THREE.Mesh(new THREE.SphereGeometry(0.22, 12, 8), hairMat);
    hair.position.set(0, 0.26, 0.03);
    hair.scale.set(1.02, 0.65, 1.0);
    head.add(hair);

    if (hasSunHat) {
      const brim = new THREE.Mesh(new THREE.CylinderGeometry(0.34, 0.34, 0.025, 14), hatMat);
      brim.position.set(0, 0.31, 0);
      head.add(brim);
      const crown = new THREE.Mesh(new THREE.CylinderGeometry(0.18, 0.2, 0.1, 12), hatMat);
      crown.position.set(0, 0.39, 0);
      head.add(crown);
    }

    const lArm = new THREE.Group();
    lArm.position.set(-0.26, 0.56, 0);
    const lMesh = new THREE.Mesh(new THREE.CapsuleGeometry(0.068, 0.22, 4, 8), skinMat);
    lMesh.position.set(0, -0.18, -0.06);
    lArm.add(lMesh);
    root.add(lArm);

    const rArm = new THREE.Group();
    rArm.position.set(0.26, 0.56, 0);
    const rMesh = new THREE.Mesh(new THREE.CapsuleGeometry(0.068, 0.22, 4, 8), skinMat);
    rMesh.position.set(0, -0.18, -0.06);
    rArm.add(rMesh);
    root.add(rArm);

    this.spectators.push({
      root,
      head,
      leftArm: lArm,
      rightArm: rArm,
      baseY: unityPos.y,
      phaseOffset,
      facingYaw,
      unityPos
    });
  }

  private buildSunsetCoastalBackdrop(): void {
    // 1. 360-degree Atmospheric Sunset Sky Dome & Animated Ocean Shader
    this.skyDome = createSunsetSkyDome();
    this.group.add(this.skyDome.mesh);

    this.ocean = createCoastalOcean();
    this.group.add(this.ocean.mesh);

    // 2. Sculpted 3D Coastal Mountain Ranges (two layered misty ridges on North + South hills)
    const mtnFrontGeo = createCoastalMountainRangeGeometry(340, 86, 30, 1, 15.5, 42);
    const mtnFrontMat = new THREE.MeshBasicMaterial({ vertexColors: true, fog: true });
    const mtnFront = new THREE.Mesh(mtnFrontGeo, mtnFrontMat);
    mtnFront.name = 'NorthMtnFront';
    this.group.add(mtnFront);

    const mtnBackGeo = createCoastalMountainRangeGeometry(380, 114, 38, 1, 21.5, 107);
    const mtnBackMat = new THREE.MeshBasicMaterial({ vertexColors: true, fog: true });
    const mtnBack = new THREE.Mesh(mtnBackGeo, mtnBackMat);
    mtnBack.name = 'NorthMtnBack';
    this.group.add(mtnBack);

    const southMtnGeo = createCoastalMountainRangeGeometry(340, -88, 32, -1, 15.0, 211);
    const southMtn = new THREE.Mesh(southMtnGeo, mtnFrontMat);
    southMtn.name = 'SouthMtn';
    this.group.add(southMtn);

    // 3. Coastal headland landmarks: red/white Lighthouse (East bay) & grounded hillside villas
    this.buildCoastalLighthouse(31.5, -1.25, 62);
    this.buildCliffsideVillas(-42, -1.25, 72);
    this.buildCliffsideVillas(46, -1.25, 72);

    // 4. Classical Mediterranean Stone Balustrade, Bougainvillea Planters & Globe Streetlamps
    const lampGlowTex = createSoftParticleTexture(64);
    for (const zDir of [1, -1]) {
      this.buildStoneBalustradeAndLamps(zDir, lampGlowTex);
      this.buildBougainvilleaPlanters(zDir);
    }

    // 5. Grounded Stone-and-Timber Harbour Pier Peninsula + 3D Dual-Rim Ferris Wheel
    this.buildHarbourPierAndFerrisWheel();

    // 6. Animated Bay Sailboats drifting on the shimmering sunset water
    this.buildBaySailboats();

    // 7. Lush 11-Frond Feathered Coastal Palm Trees (North & South)
    const trunkMat = new THREE.MeshStandardMaterial({
      color: 0xffffff,
      map: createPalmTrunkTexture(64, 256),
      roughness: 0.92
    });
    const frondGeo = createPalmFrondGeometry(3.45, 0.92, 0.92, 13);
    const frondMat = new THREE.MeshStandardMaterial({
      vertexColors: true,
      roughness: 0.78,
      side: THREE.DoubleSide
    });
    const curbMat = this.makeStd(0xd8c3a8, 0.88);
    const coconutMat = this.makeStd(0x52341c, 0.86);

    const palms: Array<[number, number, number, number, number]> = [
      [-21.2, -0.25, 22.0, 1.35, 7.2],
      [-9.8, -0.25, 21.8, -0.75, 6.4],
      [10.2, -0.25, 22.0, 0.85, 6.9],
      [16.8, -0.25, 22.8, -1.25, 7.6],
      [-16.4, -0.25, -22.6, 1.25, 7.5],
      [-10.4, -0.25, -21.9, -0.85, 6.7],
      [10.4, -0.25, -22.0, 0.8, 6.9],
      [16.4, -0.25, -22.8, -1.15, 7.7]
    ];
    palms.forEach(([x, y, z, lean, h], idx) => {
      this.buildCurvedPalm(x, y, z, lean, h, trunkMat, frondGeo, frondMat, curbMat, coconutMat, idx * 1.15);
    });

    // 8. Upgraded South Resort Clubhouse landmark for North-side camera view
    this.buildSouthResortClubhouse(0, -0.25, -36);
  }

  private buildStoneBalustradeAndLamps(zDir: number, glowTex: THREE.CanvasTexture): void {
    const stoneMat = this.makeStd(0xe8dac4, 0.84);
    const stoneTrimMat = this.makeStd(0xd4c2a7, 0.86);
    const ironMat = this.makeStd(0x232d33, 0.45, 0.5);
    const bulbMat = new THREE.MeshBasicMaterial({ color: 0xffeeb3 });
    const glowMat = new THREE.SpriteMaterial({
      map: glowTex,
      color: 0xffc864,
      transparent: true,
      opacity: 0.46,
      depthWrite: false,
      blending: THREE.AdditiveBlending
    });

    const z = zDir * 20.4;
    // Lower stone plinth & moulded top coping rail
    this.createBox(`BalPlinth_${zDir}`, 0, 0.05, z, 46, 0.58, 0.36, stoneTrimMat);
    this.createBox(`BalTopRail_${zDir}`, 0, 1.24, z, 46, 0.14, 0.34, stoneMat);

    const balusterGeo = new THREE.CylinderGeometry(0.065, 0.085, 0.86, 8);
    for (let x = -22; x <= 22; x += 1.0) {
      if (Math.abs(x) % 6 === 0) continue; // pier slot
      const b = new THREE.Mesh(balusterGeo, stoneMat);
      setThreePosFromUnityXYZ(b.position, x, 0.76, z);
      b.castShadow = true;
      this.group.add(b);
    }

    // Stone piers every 6m, topped with warm vintage resort globe lamps
    for (let px = -18; px <= 18; px += 6) {
      this.createBox(`BalPier_${zDir}_${px}`, px, 0.58, z, 0.56, 1.56, 0.56, stoneTrimMat);
      this.createBox(`BalPierCap_${zDir}_${px}`, px, 1.4, z, 0.68, 0.12, 0.68, stoneMat);

      if (Math.abs(px) >= 6) {
        const post = new THREE.Mesh(new THREE.CylinderGeometry(0.045, 0.065, 1.35, 8), ironMat);
        setThreePosFromUnityXYZ(post.position, px, 2.1, z);
        post.castShadow = true;
        this.group.add(post);

        const globe = new THREE.Mesh(new THREE.SphereGeometry(0.22, 12, 10), bulbMat);
        setThreePosFromUnityXYZ(globe.position, px, 2.86, z);
        this.group.add(globe);

        const glow = new THREE.Sprite(glowMat);
        setThreePosFromUnityXYZ(glow.position, px, 2.86, z);
        glow.scale.setScalar(1.85);
        this.group.add(glow);
      }
    }
  }

  private buildBougainvilleaPlanters(zDir: number): void {
    const terraMat = this.makeStd(0xb86242, 0.88);
    const stoneRimMat = this.makeStd(0xd9c7ad, 0.84);
    const bushDarkMat = this.makeStd(0x1f612e, 0.88);
    const bushLitMat = this.makeStd(0x31823c, 0.86);
    const flCoral = this.makeStd(0xf2524c, 0.8);
    const flMagenta = this.makeStd(0xd9387a, 0.8);
    const flGold = this.makeStd(0xffc938, 0.8);
    const rng = new SeededRng(zDir > 0 ? 505 : 808);

    const xs = [-15.2, -9.8, -4.6, 0, 4.6, 9.8, 15.2];
    for (const hx of xs) {
      const hz = zDir * 18.85;
      // Stone/terracotta planter box
      this.createBox(`Planter_${zDir}_${hx}`, hx, 0.24, hz, 3.1, 0.6, 1.25, terraMat);
      this.createBox(`PlanterRim_${zDir}_${hx}`, hx, 0.56, hz, 3.24, 0.1, 1.38, stoneRimMat);

      // Multi-lobed lush boxwood bush
      for (let k = -1; k <= 1; k++) {
        const s = 0.95 + rng.range(0, 0.3);
        const bm = k === 0 ? bushLitMat : bushDarkMat;
        this.createSphere(
          `Bush_${zDir}_${hx}_${k}`,
          hx + k * 0.82,
          0.95 + rng.range(-0.08, 0.16),
          hz + rng.range(-0.12, 0.12),
          s * 1.25,
          s * 0.92,
          s * 1.05,
          bm
        );
      }

      // Vibrant bougainvillea blossom clusters
      for (let f = 0; f < 6; f++) {
        const fm = f % 3 === 0 ? flMagenta : f % 3 === 1 ? flCoral : flGold;
        this.createSphere(
          `Flower_${zDir}_${hx}_${f}`,
          hx + rng.range(-1.25, 1.25),
          1.15 + rng.range(-0.15, 0.28),
          hz - zDir * rng.range(0.15, 0.45),
          0.26,
          0.24,
          0.26,
          fm,
          false
        );
      }
    }
  }

  private buildHarbourPierAndFerrisWheel(): void {
    const stoneWallMat = this.makeStd(0xc4ae94, 0.88);
    const pierDeckMat = this.makeStd(0x996d4a, 0.86);
    const pierPostMat = this.makeStd(0x4a3628, 0.88);
    const stonePlinthMat = this.makeStd(0xd8cbb8, 0.85);

    // Solid Harbour Pier Peninsula extending from West promenade (z=24) out to z=45.6
    // Matches CoastalShaders.ts sdBox: center (-15.6, -34.5 Three) -> Unity z=34.5
    this.createBox('HarbourPierBase', -15.6, -0.78, 34.5, 15.0, 1.15, 22.0, stoneWallMat);
    this.createBox('HarbourPierDeck', -15.6, -0.18, 34.5, 14.4, 0.14, 21.4, pierDeckMat);

    // Timber pier edge bollards
    for (const side of [-1, 1]) {
      for (let pz = 26; pz <= 44; pz += 4.5) {
        const bol = new THREE.Mesh(new THREE.CylinderGeometry(0.16, 0.18, 0.65, 8), pierPostMat);
        setThreePosFromUnityXYZ(bol.position, -15.6 + side * 6.85, 0.22, pz);
        bol.castShadow = true;
        this.group.add(bol);
      }
    }

    // Refined 3D Dual-Rim Ferris Wheel grounded firmly on stone pier plinths!
    // Radius = 4.3m, center Y = 5.45m so the entire wheel fits cleanly inside the camera viewport!
    const wc = { x: -15.6, y: 5.45, z: 39.2 };
    const wr = 4.3;
    const frameMat = this.makeStd(0xf2e7d8, 0.45, 0.25);
    const legSteelMat = this.makeStd(0xdcd4c8, 0.5, 0.3);
    const hubMat = this.makeStd(0xffe073, 0.35, 0.4);
    const bulbMat = new THREE.MeshBasicMaterial({ color: 0xffeeb0 });

    const cabColors = [0xff6b52, 0x45c8f5, 0xffd242, 0x4ee088, 0xf786b8];

    // Stone plinth bases & dual front/back A-frame steel legs bolted directly into pier deck
    for (const zOff of [-0.62, 0.62]) {
      for (const leg of [-1, 1]) {
        const plinth = this.createBox(
          `FerrisPlinth_${leg}_${zOff}`,
          wc.x + leg * 2.55,
          0.02,
          wc.z + zOff,
          0.95,
          0.35,
          0.95,
          stonePlinthMat
        );
        plinth.castShadow = true;

        const legSpine = [
          new THREE.Vector3(wc.x + leg * 2.55, 0.15, -(wc.z + zOff)),
          new THREE.Vector3(wc.x, wc.y, -(wc.z + zOff))
        ];
        const legMesh = new THREE.Mesh(
          createCurvedCylinderGeometry(legSpine, [0.16, 0.13], 8),
          legSteelMat
        );
        legMesh.castShadow = true;
        this.group.add(legMesh);
      }
    }

    this.ferrisWheelPivot = new THREE.Group();
    setThreePosFromUnityXYZ(this.ferrisWheelPivot.position, wc.x, wc.y, wc.z);
    this.group.add(this.ferrisWheelPivot);

    // Dual front/back rims
    for (const zOff of [-0.38, 0.38]) {
      const rim = new THREE.Mesh(new THREE.TorusGeometry(wr, 0.11, 10, 44), frameMat);
      rim.position.z = zOff;
      this.ferrisWheelPivot.add(rim);

      const innerRim = new THREE.Mesh(new THREE.TorusGeometry(wr * 0.72, 0.055, 8, 36), frameMat);
      innerRim.position.z = zOff;
      this.ferrisWheelPivot.add(innerRim);
    }

    // Illuminated central hub axle
    const hub = new THREE.Mesh(new THREE.CylinderGeometry(0.46, 0.46, 1.45, 16), hubMat);
    hub.rotation.x = Math.PI / 2;
    this.ferrisWheelPivot.add(hub);

    // 10 radial spoke pairs, warm festival rim bulbs & counter-rotating hanging gondolas
    const gondolaCount = 10;
    this.ferrisCabins = [];
    for (let i = 0; i < gondolaCount; i++) {
      const a = (i / gondolaCount) * Math.PI * 2;
      const cx = Math.cos(a) * wr;
      const cy = Math.sin(a) * wr;

      for (const zOff of [-0.38, 0.38]) {
        const spoke = new THREE.Mesh(new THREE.BoxGeometry(wr, 0.075, 0.075), frameMat);
        spoke.position.set(cx * 0.5, cy * 0.5, zOff);
        spoke.rotation.z = a;
        this.ferrisWheelPivot.add(spoke);

        const bulb = new THREE.Mesh(new THREE.SphereGeometry(0.11, 8, 6), bulbMat);
        bulb.position.set(cx, cy, zOff + (zOff > 0 ? 0.1 : -0.1));
        this.ferrisWheelPivot.add(bulb);
      }

      // Cross-axle bar holding gondola
      const axle = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 0.85, 6), frameMat);
      axle.rotation.x = Math.PI / 2;
      axle.position.set(cx, cy, 0);
      this.ferrisWheelPivot.add(axle);

      // Upright hanging gondola cabin pivot
      const cabin = new THREE.Group();
      cabin.position.set(cx, cy, 0);
      const hanger = new THREE.Mesh(new THREE.BoxGeometry(0.06, 0.42, 0.06), legSteelMat);
      hanger.position.set(0, -0.21, 0);
      cabin.add(hanger);

      const cabMat = this.makeStd(cabColors[i % cabColors.length], 0.42);
      const body = new THREE.Mesh(new THREE.BoxGeometry(0.68, 0.52, 0.62), cabMat);
      body.position.set(0, -0.58, 0);
      cabin.add(body);

      const roof = new THREE.Mesh(new THREE.CylinderGeometry(0.42, 0.48, 0.14, 4), frameMat);
      roof.position.set(0, -0.28, 0);
      roof.rotation.y = Math.PI / 4;
      cabin.add(roof);

      const win = new THREE.Mesh(new THREE.BoxGeometry(0.54, 0.22, 0.65), bulbMat);
      win.position.set(0, -0.48, 0);
      cabin.add(win);

      this.ferrisWheelPivot.add(cabin);
      this.ferrisCabins.push(cabin);
    }
  }

  private buildBaySailboats(): void {
    const hullWhite = this.makeStd(0xfaf5ee, 0.55);
    const hullAccent = this.makeStd(0x1f5b78, 0.55);
    const mastMat = this.makeStd(0x6e553e, 0.78);
    const sailMat = new THREE.MeshStandardMaterial({
      color: 0xfff8eb,
      emissive: 0xffe2ad,
      emissiveIntensity: 0.16,
      roughness: 0.85,
      side: THREE.DoubleSide
    });

    const configs: Array<[number, number, number, number, number, number]> = [
      [-1.5, 44, 0.45, 1, -6, 18],
      [15.0, 56, 0.35, -1, 4, 28],
      [-28.0, 62, 0.3, 1, -38, -22]
    ];

    configs.forEach(([x, zUnity, spd, dir, minX, maxX], idx) => {
      const root = new THREE.Group();
      setThreePosFromUnityXYZ(root.position, x, -1.16, zUnity);

      const hull = new THREE.Mesh(new THREE.BoxGeometry(2.6, 0.55, 0.95), hullWhite);
      hull.position.y = 0.22;
      root.add(hull);
      const stripe = new THREE.Mesh(new THREE.BoxGeometry(2.66, 0.14, 0.99), hullAccent);
      stripe.position.y = 0.32;
      root.add(stripe);

      const mast = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.06, 3.6, 6), mastMat);
      mast.position.set(0.15, 2.0, 0);
      root.add(mast);

      // Triangular main sail & jib
      const mainSailGeo = new THREE.BufferGeometry();
      mainSailGeo.setAttribute(
        'position',
        new THREE.Float32BufferAttribute([0.15, 0.65, 0, -1.15, 0.68, 0, 0.15, 3.65, 0], 3)
      );
      mainSailGeo.computeVertexNormals();
      root.add(new THREE.Mesh(mainSailGeo, sailMat));

      const jibGeo = new THREE.BufferGeometry();
      jibGeo.setAttribute(
        'position',
        new THREE.Float32BufferAttribute([0.22, 0.65, 0, 1.35, 0.68, 0, 0.22, 3.05, 0], 3)
      );
      jibGeo.computeVertexNormals();
      root.add(new THREE.Mesh(jibGeo, sailMat));

      this.group.add(root);
      this.sailboats.push({
        root,
        baseX: x,
        baseZUnity: zUnity,
        speed: spd,
        dir,
        phase: idx * 2.1,
        minX,
        maxX
      });
    });
  }

  private buildCoastalLighthouse(x: number, y: number, zUnity: number): void {
    const whiteMat = this.makeStd(0xfaf4eb, 0.78);
    const redMat = this.makeStd(0xcc3f33, 0.72);
    const rockMat = this.makeStd(0x6e5f66, 0.92);
    const lanternMat = new THREE.MeshBasicMaterial({ color: 0xfff3b5 });
    const glowMat = new THREE.SpriteMaterial({
      map: createSoftParticleTexture(64),
      color: 0xffd270,
      transparent: true,
      opacity: 0.65,
      depthWrite: false,
      blending: THREE.AdditiveBlending
    });

    // Grounded broad rocky headland outcrop extending down below water level
    const rockGeo = new THREE.CylinderGeometry(4.4, 8.2, 4.6, 12);
    const rock = new THREE.Mesh(rockGeo, rockMat);
    setThreePosFromUnityXYZ(rock.position, x, y + 1.1, zUnity);
    this.group.add(rock);

    const grassCap = new THREE.Mesh(new THREE.CylinderGeometry(3.8, 4.6, 0.85, 12), this.makeStd(0x3a6e42, 0.92));
    setThreePosFromUnityXYZ(grassCap.position, x, y + 3.5, zUnity);
    this.group.add(grassCap);

    // Tapered red & white striped lighthouse tower sitting solidly on the headland plateau
    const baseY = y + 3.9;
    const towerParts: Array<[number, number, number, number, THREE.Material]> = [
      [1.2, 1.05, 1.8, 0.9, whiteMat],
      [1.05, 0.92, 1.6, 2.6, redMat],
      [0.92, 0.8, 1.6, 4.2, whiteMat],
      [0.8, 0.7, 1.4, 5.7, redMat]
    ];
    for (const [rb, rt, h, cy, m] of towerParts) {
      const seg = new THREE.Mesh(new THREE.CylinderGeometry(rt, rb, h, 14), m);
      setThreePosFromUnityXYZ(seg.position, x, baseY + cy, zUnity);
      this.group.add(seg);
    }

    const lantern = new THREE.Mesh(new THREE.CylinderGeometry(0.62, 0.62, 0.95, 10), lanternMat);
    setThreePosFromUnityXYZ(lantern.position, x, baseY + 6.85, zUnity);
    this.group.add(lantern);

    const roof = new THREE.Mesh(new THREE.ConeGeometry(0.85, 1.15, 12), redMat);
    setThreePosFromUnityXYZ(roof.position, x, baseY + 7.9, zUnity);
    this.group.add(roof);

    const glow = new THREE.Sprite(glowMat);
    setThreePosFromUnityXYZ(glow.position, x, baseY + 6.85, zUnity);
    glow.scale.setScalar(5.5);
    this.group.add(glow);
  }

  private buildCliffsideVillas(bx: number, by: number, bzUnity: number): void {
    const stucco1 = this.makeStd(0xf5e8d5, 0.88);
    const stucco2 = this.makeStd(0xf0c9a8, 0.88);
    const roofTile = this.makeStd(0xb85234, 0.84);
    const winWarm = new THREE.MeshBasicMaterial({ color: 0xffde8c });
    const cypressMat = this.makeStd(0x1e4a30, 0.9);
    const cliffMat = this.makeStd(0x6c5a63, 0.94);
    const hillsideMat = this.makeStd(0x365e40, 0.92);

    // Solid sculpted rocky headland & grassy terrace grounding the entire villa cluster into the sea!
    const cliffBase = new THREE.Mesh(new THREE.CylinderGeometry(9.2, 13.5, 5.2, 12), cliffMat);
    setThreePosFromUnityXYZ(cliffBase.position, bx + 0.5, by + 1.8, bzUnity + 0.8);
    cliffBase.scale.set(1.18, 1, 0.72);
    this.group.add(cliffBase);

    const terrace = new THREE.Mesh(new THREE.CylinderGeometry(8.4, 9.6, 1.4, 12), hillsideMat);
    setThreePosFromUnityXYZ(terrace.position, bx + 0.5, by + 4.7, bzUnity + 0.8);
    terrace.scale.set(1.16, 1, 0.7);
    this.group.add(terrace);

    const villaFloorY = by + 5.3;
    const offsets: Array<[number, number, number, number]> = [
      [-4.6, 0, 0, 3.8],
      [0.4, 0.5, 1.2, 4.4],
      [5.4, -0.1, 0.4, 3.6]
    ];
    offsets.forEach(([ox, oy, oz, w], idx) => {
      const m = idx % 2 === 0 ? stucco1 : stucco2;
      this.createBox(`Villa_${bx}_${idx}`, bx + ox, villaFloorY + oy + 1.3, bzUnity + oz, w, 2.6, 2.8, m, false);
      this.createBox(`VillaRoof_${bx}_${idx}`, bx + ox, villaFloorY + oy + 2.8, bzUnity + oz, w + 0.5, 0.55, 3.3, roofTile, false);
      this.createBox(`VillaWin_${bx}_${idx}`, bx + ox, villaFloorY + oy + 1.5, bzUnity + oz - 1.44, 0.8, 0.9, 0.1, winWarm, false);

      const cyp = new THREE.Mesh(new THREE.ConeGeometry(0.65, 3.6, 7), cypressMat);
      setThreePosFromUnityXYZ(cyp.position, bx + ox + w * 0.6, villaFloorY + oy + 1.8, bzUnity + oz - 1.1);
      this.group.add(cyp);
    });
  }

  private buildSouthResortClubhouse(bx: number, by: number, bz: number): void {
    const stuccoMat = this.makeStd(0xf2e3c7, 0.88);
    const roofTileMat = this.makeStd(0xc25736, 0.82);
    const archDarkMat = this.makeStd(0x2e2429, 0.8);
    const windowWarmMat = new THREE.MeshBasicMaterial({ color: 0xffdb7a });
    const trimTealMat = this.makeStd(0x145c5e, 0.82);
    const railWhite = this.makeStd(0xf5f0e6, 0.82);
    const cypressMat = this.makeStd(0x1f4f32, 0.9);

    this.createBox('ClubMain', bx, by + 3.6, bz, 15.5, 7.2, 6.2, stuccoMat);
    this.createBox('ClubWingL', bx - 10.5, by + 2.4, bz + 0.8, 6.8, 4.8, 5.2, stuccoMat);
    this.createBox('ClubWingR', bx + 10.5, by + 2.4, bz + 0.8, 6.8, 4.8, 5.2, stuccoMat);
    this.createBox('ClubTrim', bx, by + 7.1, bz + 3.12, 15.8, 0.42, 0.16, trimTealMat);

    const roofMain = this.createBox('ClubRoofM', bx, by + 8.2, bz, 17.6, 1.4, 8.2, roofTileMat);
    setUnityEuler(roofMain, 14, 0, 0);
    const roofL = this.createBox('ClubRoofL', bx - 10.5, by + 5.4, bz + 0.8, 7.8, 0.9, 6.4, roofTileMat);
    setUnityEuler(roofL, 12, 0, 0);
    const roofR = this.createBox('ClubRoofR', bx + 10.5, by + 5.4, bz + 0.8, 7.8, 0.9, 6.4, roofTileMat);
    setUnityEuler(roofR, 12, 0, 0);

    // Arched ground-floor colonnade veranda & second-floor balcony railing facing court (+Z)
    this.createBox('ClubAwning', bx, by + 3.9, bz + 4.15, 14.2, 0.25, 2.2, trimTealMat);
    this.createBox('ClubBalconyRail', bx, by + 4.65, bz + 5.15, 14.0, 0.12, 0.12, railWhite);
    for (let cx = -6; cx <= 6; cx += 3) {
      this.createBox(`ClubCol_${cx}`, bx + cx, by + 1.9, bz + 4.95, 0.36, 3.8, 0.36, railWhite);
    }
    this.createBox('ClubDoor', bx, by + 2.0, bz + 3.16, 3.0, 3.6, 0.18, archDarkMat);

    for (const wx of [-5, 0, 5]) {
      if (wx !== 0) this.createBox(`CWL_${wx}`, bx + wx, by + 2.4, bz + 3.16, 2.0, 1.8, 0.14, windowWarmMat, false);
      this.createBox(`CWH_${wx}`, bx + wx, by + 5.5, bz + 3.16, 1.8, 1.4, 0.14, windowWarmMat, false);
      // Window mullions
      this.createBox(`CWMV_${wx}`, bx + wx, by + 5.5, bz + 3.24, 0.08, 1.45, 0.06, railWhite, false);
      this.createBox(`CWMH_${wx}`, bx + wx, by + 5.5, bz + 3.24, 1.85, 0.08, 0.06, railWhite, false);
    }
    this.createBox('CWWL', bx - 10.5, by + 2.6, bz + 3.46, 2.4, 1.8, 0.14, windowWarmMat, false);
    this.createBox('CWWR', bx + 10.5, by + 2.6, bz + 3.46, 2.4, 1.8, 0.14, windowWarmMat, false);

    // Flanking Mediterranean Italian cypress trees
    for (const side of [-1, 1]) {
      for (const ox of [15.5, 17.8]) {
        const cyp = new THREE.Mesh(new THREE.ConeGeometry(0.95, 6.6 + (ox > 16 ? 1.2 : 0), 8), cypressMat);
        setThreePosFromUnityXYZ(cyp.position, bx + side * ox, by + 3.3, bz + 2.4);
        cyp.castShadow = true;
        this.group.add(cyp);
      }
    }
  }

  private buildCurvedPalm(
    bx: number,
    by: number,
    bz: number,
    leanX: number,
    height: number,
    trunkMat: THREE.Material,
    frondGeo: THREE.BufferGeometry,
    frondMat: THREE.Material,
    curbMat: THREE.Material,
    coconutMat: THREE.Material,
    phase: number
  ): void {
    // Stone tree-ring base curb
    const ring = new THREE.Mesh(new THREE.CylinderGeometry(0.66, 0.72, 0.28, 10), curbMat);
    setThreePosFromUnityXYZ(ring.position, bx, by + 0.14, bz);
    ring.receiveShadow = true;
    this.group.add(ring);

    const segs = 7;
    const spine: THREE.Vector3[] = [];
    const radii: number[] = [];
    for (let i = 0; i <= segs; i++) {
      const t = i / segs;
      spine.push(
        new THREE.Vector3(
          bx + leanX * t * t,
          by + height * t,
          -(bz + Math.sin(t * 2.2) * 0.3)
        )
      );
      radii.push(lerp(0.32, 0.14, t));
    }
    const trunk = new THREE.Mesh(createCurvedCylinderGeometry(spine, radii, 10), trunkMat);
    trunk.castShadow = true;
    this.group.add(trunk);

    const crownGroup = new THREE.Group();
    crownGroup.position.copy(spine[segs]);
    this.group.add(crownGroup);
    this.palmCrowns.push({ pivot: crownGroup, phase, amp: 0.045 });

    // Cluster of 3 coconuts tucked beneath the fronds
    for (let c = 0; c < 3; c++) {
      const ca = (c / 3) * Math.PI * 2;
      const nut = new THREE.Mesh(new THREE.SphereGeometry(0.14, 8, 6), coconutMat);
      nut.position.set(Math.cos(ca) * 0.18, -0.14, Math.sin(ca) * 0.18);
      crownGroup.add(nut);
    }

    // 7 lower wide-arching feathered fronds
    for (let f = 0; f < 7; f++) {
      const yaw = (f / 7) * Math.PI * 2 + phase * 0.3;
      const holder = new THREE.Group();
      holder.rotation.order = 'YXZ';
      holder.rotation.y = yaw;
      holder.rotation.x = 0.24 + (f % 2) * 0.08; // gentle droop
      holder.rotation.z = ((f % 3) - 1) * 0.09;
      const leaf = new THREE.Mesh(frondGeo, frondMat);
      leaf.scale.set(1.0, 1.0, 0.94 + (f % 2) * 0.12);
      leaf.castShadow = true;
      holder.add(leaf);
      crownGroup.add(holder);
    }

    // 4 upper ascending feathered fronds
    for (let f = 0; f < 4; f++) {
      const yaw = (f / 4) * Math.PI * 2 + 0.42 + phase * 0.3;
      const holder = new THREE.Group();
      holder.rotation.order = 'YXZ';
      holder.rotation.y = yaw;
      holder.rotation.x = -0.34; // ascending arch
      const leaf = new THREE.Mesh(frondGeo, frondMat);
      leaf.scale.set(0.84, 0.9, 0.78);
      leaf.castShadow = true;
      holder.add(leaf);
      crownGroup.add(holder);
    }
  }

  private buildServiceBoxHighlight(): void {
    this.serviceBoxHighlight = new THREE.Mesh(
      new THREE.PlaneGeometry(1, 1),
      new THREE.MeshBasicMaterial({
        color: 0xffeb47,
        transparent: true,
        opacity: 0.22,
        depthWrite: false
      })
    );
    this.serviceBoxHighlight.rotation.x = -Math.PI / 2;
    this.serviceBoxHighlight.visible = false;
    this.serviceBoxHighlight.renderOrder = 1;
    this.group.add(this.serviceBoxHighlight);
  }

  private buildAimVisuals(): void {
    this.aimRayMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.35,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    this.aimRayMesh = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), this.aimRayMat);
    this.aimRayMesh.visible = false;
    this.aimRayMesh.renderOrder = 2;
    this.group.add(this.aimRayMesh);

    this.aimCursorGroup = new THREE.Group();
    this.aimCursorMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.6,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.39, 0.49, 32), this.aimCursorMat);
    ring.rotation.x = -Math.PI / 2;
    ring.renderOrder = 2;
    this.aimCursorGroup.add(ring);

    this.aimCenterDotMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.6,
      depthWrite: false
    });
    const dot = new THREE.Mesh(new THREE.CircleGeometry(0.1, 16), this.aimCenterDotMat);
    dot.rotation.x = -Math.PI / 2;
    dot.position.y = 0.005;
    dot.renderOrder = 2;
    this.aimCursorGroup.add(dot);

    this.aimCursorGroup.visible = false;
    this.group.add(this.aimCursorGroup);
  }

  private createBox(
    name: string,
    x: number,
    y: number,
    z: number,
    sx: number,
    sy: number,
    sz: number,
    mat: THREE.Material,
    castShadow = true
  ): THREE.Mesh {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(sx, sy, sz), mat);
    mesh.name = name;
    setThreePosFromUnityXYZ(mesh.position, x, y, z);
    mesh.castShadow = castShadow;
    mesh.receiveShadow = true;
    this.group.add(mesh);
    return mesh;
  }

  private createLine(
    x: number,
    y: number,
    z: number,
    sx: number,
    sz: number,
    mat: THREE.Material
  ): THREE.Mesh {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(sx, 0.006, sz), mat);
    setThreePosFromUnityXYZ(mesh.position, x, y, z);
    mesh.castShadow = false;
    mesh.receiveShadow = true;
    this.group.add(mesh);
    return mesh;
  }

  private createSphere(
    name: string,
    x: number,
    y: number,
    z: number,
    sx: number,
    sy: number,
    sz: number,
    mat: THREE.Material,
    castShadow = true
  ): THREE.Mesh {
    const mesh = new THREE.Mesh(new THREE.SphereGeometry(0.5, 14, 12), mat);
    mesh.name = name;
    setThreePosFromUnityXYZ(mesh.position, x, y, z);
    mesh.scale.set(sx, sy, sz);
    mesh.castShadow = castShadow;
    mesh.receiveShadow = true;
    this.group.add(mesh);
    return mesh;
  }

  private makeStd(colorHex: number, roughness = 0.8, metalness = 0): THREE.MeshStandardMaterial {
    return new THREE.MeshStandardMaterial({ color: colorHex, roughness, metalness });
  }
}
