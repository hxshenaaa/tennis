import * as THREE from 'three';
import { CourtConstants } from '../core/CourtConstants';
import { HitQuality, ShotType, type Vec3 } from '../core/GameTypes';
import { clamp, clamp01, lerp, setThreePosFromUnityXYZ } from '../core/MathCoords';
import type { BallVisualAdapter } from '../gameplay/TennisMatchManager';
import { RibbonTrail } from './ProceduralGeometry';
import { createSoftParticleTexture } from './ProceduralTextures';

interface TimedObject {
  obj: THREE.Object3D;
  life: number;
  maxLife: number;
  disposeMaterials: THREE.Material[];
}

interface SparkParticle {
  mesh: THREE.Mesh;
  mat: THREE.MeshBasicMaterial;
  vel: THREE.Vector3;
  gravity: number;
  age: number;
  life: number;
}

interface AceFx {
  outerRing: THREE.Mesh;
  outerMat: THREE.MeshBasicMaterial;
  innerRing: THREE.Mesh;
  innerMat: THREE.MeshBasicMaterial;
  pillar: THREE.Mesh;
  pillarMat: THREE.MeshBasicMaterial;
  elapsed: number;
  duration: number;
}

/**
 * High-visibility neon tennis ball visual, shot-colored ribbon trail, ground shadow,
 * bounce depth predictor ring, billboarded serve apex halo, clay scuff & IN/OUT marks,
 * radial hit starburst, and ACE golden shockwave + light pillar celebration.
 */
export class BallVisualController implements BallVisualAdapter {
  private scene: THREE.Scene;
  private camera: THREE.PerspectiveCamera;

  private ballMesh: THREE.Mesh;
  private shadowMesh: THREE.Mesh;
  private trail: RibbonTrail;
  private predictorMesh: THREE.Mesh;
  private predictorMat: THREE.MeshBasicMaterial;
  private apexHaloMesh: THREE.Mesh;
  private apexHaloMat: THREE.MeshBasicMaterial;
  private softTex: THREE.CanvasTexture;

  private hitStopTimer = 0;
  private squashTimer = 0;
  private heldVisualPos = new THREE.Vector3();
  private lastLaunchDirThree = new THREE.Vector3(0, 0, -1);
  private clock = 0;

  private marks: TimedObject[] = [];
  private sparks: SparkParticle[] = [];
  private aceFx: AceFx[] = [];
  private sparkGeo = new THREE.PlaneGeometry(1, 1);
  private unitUp = new THREE.Vector3(0, 1, 0);

  constructor(scene: THREE.Scene, camera: THREE.PerspectiveCamera) {
    this.scene = scene;
    this.camera = camera;
    this.softTex = createSoftParticleTexture(64);

    const ballMat = new THREE.MeshStandardMaterial({
      color: 0xf2ff38,
      emissive: 0x73800d,
      emissiveIntensity: 0.9,
      roughness: 0.55
    });
    this.ballMesh = new THREE.Mesh(
      new THREE.SphereGeometry(CourtConstants.BallRadius, 18, 14),
      ballMat
    );
    this.ballMesh.castShadow = true;
    scene.add(this.ballMesh);

    this.trail = new RibbonTrail(scene, 24, 0.28, 0.22, 0.02, 0.05);

    this.shadowMesh = new THREE.Mesh(
      new THREE.CircleGeometry(0.21, 20),
      new THREE.MeshBasicMaterial({
        color: 0x000000,
        transparent: true,
        opacity: 0.36,
        depthWrite: false
      })
    );
    this.shadowMesh.rotation.x = -Math.PI / 2;
    this.shadowMesh.position.y = 0.025;
    scene.add(this.shadowMesh);

    this.predictorMat = new THREE.MeshBasicMaterial({
      color: 0xffffff,
      transparent: true,
      opacity: 0.5,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    this.predictorMesh = new THREE.Mesh(
      new THREE.RingGeometry(0.38, 0.46, 32),
      this.predictorMat
    );
    this.predictorMesh.rotation.x = -Math.PI / 2;
    this.predictorMesh.visible = false;
    this.predictorMesh.renderOrder = 1;
    scene.add(this.predictorMesh);

    this.apexHaloMat = new THREE.MeshBasicMaterial({
      color: 0xffeb40,
      transparent: true,
      opacity: 0.9,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    this.apexHaloMesh = new THREE.Mesh(
      new THREE.RingGeometry(0.25, 0.31, 32),
      this.apexHaloMat
    );
    this.apexHaloMesh.visible = false;
    this.apexHaloMesh.renderOrder = 4;
    scene.add(this.apexHaloMesh);
  }

  triggerImpactJuice(
    contactPos: Vec3,
    launchVel: Vec3,
    _quality: HitQuality,
    _type: ShotType
  ): void {
    // Visual-only hit-stop & squash/stretch — NEVER pauses simulation clock!
    this.hitStopTimer = CourtConstants.VisualHitStopDuration;
    setThreePosFromUnityXYZ(this.heldVisualPos, contactPos.x, contactPos.y, contactPos.z);
    this.squashTimer = 0.14;
    this.lastLaunchDirThree.set(launchVel.x, launchVel.y, -launchVel.z);
    if (this.lastLaunchDirThree.lengthSq() > 1e-4) this.lastLaunchDirThree.normalize();
    else this.lastLaunchDirThree.set(0, 0, -1);
  }

  setServeApexGlow(visible: boolean, ballPos: Vec3, apexMatch01: number): void {
    this.apexHaloMesh.visible = visible;
    if (!visible) return;
    setThreePosFromUnityXYZ(this.apexHaloMesh.position, ballPos.x, ballPos.y, ballPos.z);
    this.apexHaloMesh.quaternion.copy(this.camera.quaternion);
    const sweet = apexMatch01 > 0.65;
    const pulse = sweet
      ? 1.0 + 0.24 * Math.sin(this.clock * 24)
      : lerp(0.85, 1.05, clamp01(apexMatch01));
    this.apexHaloMesh.scale.setScalar(pulse);
    if (sweet) {
      this.apexHaloMat.color.setHex(0xffe629);
      this.apexHaloMat.opacity = 0.95;
    } else {
      this.apexHaloMat.color.setHex(0xfffad9);
      this.apexHaloMat.opacity = lerp(0.28, 0.62, clamp01(apexMatch01));
    }
  }

  setPredictorVisible(visible: boolean, landPos: Vec3, predictedIn: boolean): void {
    this.predictorMesh.visible = visible;
    if (!visible) return;
    setThreePosFromUnityXYZ(this.predictorMesh.position, landPos.x, 0.022, landPos.z);
    this.predictorMat.color.setHex(predictedIn ? 0xfff273 : 0xff594d);
    this.predictorMat.opacity = predictedIn ? 0.55 : 0.52;
  }

  updateVisual(
    dt: number,
    worldPos: Vec3,
    velocity: Vec3,
    isActive: boolean,
    shotType: ShotType,
    topspin: number
  ): void {
    this.clock += dt;

    if (this.hitStopTimer > 0) {
      this.hitStopTimer -= dt;
      this.ballMesh.position.copy(this.heldVisualPos);
    } else {
      setThreePosFromUnityXYZ(this.ballMesh.position, worldPos.x, worldPos.y, worldPos.z);
    }

    const spd = Math.hypot(velocity.x, velocity.y, velocity.z);
    if (this.squashTimer > 0) {
      this.squashTimer -= dt;
      const u = 1 - clamp01(this.squashTimer / 0.14);
      const spring = 1 - Math.pow(1 - u, 2.5);
      const sx = lerp(1.38, 1.0, spring);
      const sy = lerp(0.68, 1.0, spring);
      this.ballMesh.scale.set(sx, sy, sx);
      this.ballMesh.quaternion.setFromUnitVectors(this.unitUp, this.lastLaunchDirThree);
    } else if (isActive && spd > 20) {
      this.ballMesh.scale.set(0.92, 0.92, 1.22);
      const target = new THREE.Vector3(
        this.ballMesh.position.x + velocity.x,
        this.ballMesh.position.y + velocity.y,
        this.ballMesh.position.z - velocity.z
      );
      this.ballMesh.lookAt(target);
    } else {
      this.ballMesh.scale.set(1, 1, 1);
      this.ballMesh.rotation.x += topspin * Math.PI * 4 * dt;
    }

    // Dynamic shot-colored ball ribbon trail
    this.trail.emitting = isActive;
    if (isActive) {
      if (shotType === ShotType.Smash) this.trail.setColor(0xff611f, 0.9);
      else if (shotType === ShotType.Slice) this.trail.setColor(0x47ebff, 0.8);
      else if (shotType === ShotType.Lob) this.trail.setColor(0xd98cff, 0.8);
      else this.trail.setColor(0xfff238, 0.78);
    }
    this.trail.update(dt, this.ballMesh.position, this.camera.position);

    const heightScale = lerp(1.0, 0.48, clamp01((worldPos.y - 0.13) / 6));
    setThreePosFromUnityXYZ(this.shadowMesh.position, worldPos.x, 0.025, worldPos.z);
    this.shadowMesh.scale.setScalar(heightScale);

    // Timed marks fade/remove
    for (let i = this.marks.length - 1; i >= 0; i--) {
      const m = this.marks[i];
      m.life -= dt;
      if (m.life <= 0) {
        this.scene.remove(m.obj);
        for (const mat of m.disposeMaterials) mat.dispose();
        this.marks.splice(i, 1);
      }
    }

    // Sparks
    for (let i = this.sparks.length - 1; i >= 0; i--) {
      const p = this.sparks[i];
      p.age += dt;
      if (p.age >= p.life) {
        this.scene.remove(p.mesh);
        p.mat.dispose();
        this.sparks.splice(i, 1);
        continue;
      }
      p.vel.y -= p.gravity * dt;
      p.mesh.position.addScaledVector(p.vel, dt);
      p.mesh.quaternion.copy(this.camera.quaternion);
      p.mat.opacity = clamp(1 - p.age / p.life, 0, 1);
    }

    // ACE expanding shockwave rings & light pillar
    for (let i = this.aceFx.length - 1; i >= 0; i--) {
      const fx = this.aceFx[i];
      fx.elapsed += dt;
      const t = clamp01(fx.elapsed / fx.duration);
      if (t >= 1) {
        this.scene.remove(fx.outerRing);
        this.scene.remove(fx.innerRing);
        this.scene.remove(fx.pillar);
        fx.outerMat.dispose();
        fx.innerMat.dispose();
        fx.pillarMat.dispose();
        this.aceFx.splice(i, 1);
        continue;
      }
      const easeOut = 1 - Math.pow(1 - t, 3);
      const sOuter = lerp(0.35, 3.85, easeOut);
      fx.outerRing.scale.set(sOuter, sOuter, 1);
      fx.outerMat.opacity = (1 - t) * 0.95;

      const tIn = clamp01(fx.elapsed / (fx.duration * 0.65));
      const sIn = lerp(0.25, 2.55, 1 - Math.pow(1 - tIn, 2));
      fx.innerRing.scale.set(sIn, sIn, 1);
      fx.innerMat.opacity = (1 - tIn) * 0.95;

      const rad = lerp(0.56, 0.1, easeOut);
      fx.pillar.scale.set(rad, 1, rad);
      fx.pillarMat.opacity = (1 - t) * 0.42;
    }
  }

  spawnBounceMark(pos: Vec3, isIn: boolean): void {
    const group = new THREE.Group();
    setThreePosFromUnityXYZ(group.position, pos.x, 0.03, pos.z);
    const mats: THREE.Material[] = [];

    const r = isIn ? 0.24 : 0.34;
    const w = isIn ? 0.07 : 0.11;
    const ringMat = new THREE.MeshBasicMaterial({
      color: isIn ? 0x33ff59 : 0xff382e,
      transparent: true,
      opacity: isIn ? 0.92 : 0.96,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    mats.push(ringMat);
    const ring = new THREE.Mesh(new THREE.RingGeometry(r - w * 0.5, r + w * 0.5, 28), ringMat);
    ring.rotation.x = -Math.PI / 2;
    group.add(ring);

    if (!isIn) {
      const beamMat = new THREE.MeshBasicMaterial({
        color: 0xff4033,
        transparent: true,
        opacity: 0.42,
        depthWrite: false
      });
      mats.push(beamMat);
      const beam = new THREE.Mesh(new THREE.CylinderGeometry(0.04, 0.04, 1.5, 8), beamMat);
      beam.position.y = 0.75;
      group.add(beam);
    }

    this.scene.add(group);
    const life = isIn ? 1.3 : 2.3;
    this.marks.push({ obj: group, life, maxLife: life, disposeMaterials: mats });

    // Clay ball scuff mark
    const scuffMat = new THREE.MeshBasicMaterial({
      map: this.softTex,
      color: 0x6b2914,
      transparent: true,
      opacity: 0.5,
      depthWrite: false
    });
    const scuff = new THREE.Mesh(this.sparkGeo, scuffMat);
    setThreePosFromUnityXYZ(scuff.position, pos.x, 0.012, pos.z);
    scuff.rotation.x = -Math.PI / 2;
    scuff.scale.set(0.24, 0.38, 1);
    this.scene.add(scuff);
    this.marks.push({ obj: scuff, life: 5.5, maxLife: 5.5, disposeMaterials: [scuffMat] });

    // Terracotta dust puff
    for (let i = 0; i < 6; i++) {
      this.spawnSpark(
        pos.x + (Math.random() - 0.5) * 0.16,
        0.1,
        pos.z + (Math.random() - 0.5) * 0.16,
        (Math.random() - 0.5) * 2.2,
        1.1 + Math.random() * 1.4,
        (Math.random() - 0.5) * 2.2,
        0.28 + Math.random() * 0.14,
        0.35 + Math.random() * 0.15,
        0xe68f5c,
        1.8,
        true
      );
    }
  }

  spawnHitBurst(pos: Vec3, quality: HitQuality, type: ShotType): void {
    const colHex =
      type === ShotType.Slice
        ? 0x52f2ff
        : type === ShotType.Smash
          ? 0xff6b24
          : type === ShotType.Lob
            ? 0xdb8fff
            : 0xffeb38;

    const star = new THREE.Group();
    setThreePosFromUnityXYZ(star.position, pos.x, pos.y, pos.z);
    star.quaternion.copy(this.camera.quaternion);
    const mat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(colHex).lerp(new THREE.Color(0xffffff), 0.35),
      transparent: true,
      opacity: 0.95
    });
    const spikes = quality === HitQuality.Perfect || type === ShotType.Smash ? 8 : 6;
    const baseLen = quality === HitQuality.Perfect || type === ShotType.Smash ? 1.15 : 0.78;
    for (let i = 0; i < spikes; i++) {
      const ang = (i / spikes) * Math.PI * 2;
      const sp = new THREE.Mesh(new THREE.BoxGeometry(baseLen * 0.72, 0.085, 0.04), mat);
      sp.rotation.z = ang;
      sp.position.set(Math.cos(ang) * baseLen * 0.42, Math.sin(ang) * baseLen * 0.42, 0);
      star.add(sp);
    }
    const coreMat = new THREE.MeshBasicMaterial({ color: 0xffffeb });
    const core = new THREE.Mesh(new THREE.SphereGeometry(baseLen * 0.19, 8, 8), coreMat);
    star.add(core);

    this.scene.add(star);
    this.marks.push({ obj: star, life: 0.14, maxLife: 0.14, disposeMaterials: [mat, coreMat] });

    const sparkCount = quality === HitQuality.Perfect ? 12 : 8;
    const spd = quality === HitQuality.Perfect || type === ShotType.Smash ? 6.5 : 4.2;
    for (let i = 0; i < sparkCount; i++) {
      const theta = Math.random() * Math.PI * 2;
      const phi = (Math.random() - 0.5) * Math.PI;
      const rSpd = spd * (0.5 + Math.random() * 0.6);
      this.spawnSpark(
        pos.x,
        pos.y,
        pos.z,
        Math.cos(theta) * Math.cos(phi) * rSpd,
        Math.sin(phi) * rSpd,
        Math.sin(theta) * Math.cos(phi) * rSpd,
        0.16,
        0.24,
        colHex,
        2.0,
        true
      );
    }
  }

  spawnAceCelebration(landingPos: Vec3): void {
    const outerMat = new THREE.MeshBasicMaterial({
      color: 0xffd929,
      transparent: true,
      opacity: 0.95,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    const outerRing = new THREE.Mesh(new THREE.RingGeometry(0.86, 1.0, 36), outerMat);
    setThreePosFromUnityXYZ(outerRing.position, landingPos.x, 0.04, landingPos.z);
    outerRing.rotation.x = -Math.PI / 2;
    this.scene.add(outerRing);

    const innerMat = new THREE.MeshBasicMaterial({
      color: 0xfffab8,
      transparent: true,
      opacity: 0.95,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    const innerRing = new THREE.Mesh(new THREE.RingGeometry(0.9, 1.0, 36), innerMat);
    setThreePosFromUnityXYZ(innerRing.position, landingPos.x, 0.048, landingPos.z);
    innerRing.rotation.x = -Math.PI / 2;
    this.scene.add(innerRing);

    const pillarMat = new THREE.MeshBasicMaterial({
      color: 0xffe040,
      transparent: true,
      opacity: 0.42,
      depthWrite: false
    });
    const pillar = new THREE.Mesh(new THREE.CylinderGeometry(0.5, 0.5, 9.6, 16), pillarMat);
    setThreePosFromUnityXYZ(pillar.position, landingPos.x, 4.8, landingPos.z);
    this.scene.add(pillar);

    this.aceFx.push({
      outerRing,
      outerMat,
      innerRing,
      innerMat,
      pillar,
      pillarMat,
      elapsed: 0,
      duration: 1.25
    });

    for (let i = 0; i < 28; i++) {
      const a = Math.random() * Math.PI * 2;
      const spread = 1.5 + Math.random() * 4.5;
      this.spawnSpark(
        landingPos.x,
        0.18,
        landingPos.z,
        Math.cos(a) * spread,
        5.5 + Math.random() * 5.0,
        Math.sin(a) * spread,
        0.22 + Math.random() * 0.12,
        0.95 + Math.random() * 0.45,
        i % 2 === 0 ? 0xfff57a : 0xffad1f,
        8.0,
        true
      );
    }
  }

  private spawnSpark(
    x: number,
    y: number,
    z: number,
    vx: number,
    vy: number,
    vz: number,
    size: number,
    life: number,
    hex: number,
    gravity: number,
    soft: boolean
  ): void {
    const mat = new THREE.MeshBasicMaterial({
      map: soft ? this.softTex : undefined,
      color: hex,
      transparent: true,
      opacity: 0.9,
      depthWrite: false
    });
    const mesh = new THREE.Mesh(this.sparkGeo, mat);
    setThreePosFromUnityXYZ(mesh.position, x, y, z);
    mesh.scale.setScalar(size);
    this.scene.add(mesh);
    this.sparks.push({
      mesh,
      mat,
      vel: new THREE.Vector3(vx, vy, -vz),
      gravity,
      age: 0,
      life
    });
  }

  clearMarks(): void {
    for (const m of this.marks) {
      this.scene.remove(m.obj);
      for (const mat of m.disposeMaterials) mat.dispose();
    }
    this.marks.length = 0;
  }
}
