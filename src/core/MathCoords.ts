import type { Vec2, Vec3 } from './GameTypes';

export const DEG2RAD = Math.PI / 180;
export const RAD2DEG = 180 / Math.PI;

export function clamp(value: number, min: number, max: number): number {
  return value < min ? min : value > max ? max : value;
}

export function clamp01(value: number): number {
  return value < 0 ? 0 : value > 1 ? 1 : value;
}

export function lerp(a: number, b: number, t: number): number {
  return a + (b - a) * clamp01(t);
}

export function lerpUnclamped(a: number, b: number, t: number): number {
  return a + (b - a) * t;
}

export function inverseLerp(a: number, b: number, value: number): number {
  if (Math.abs(b - a) < 1e-8) return 0;
  return clamp01((value - a) / (b - a));
}

export function smoothStep(edge0: number, edge1: number, x: number): number {
  const t = clamp01((x - edge0) / (edge1 - edge0));
  return t * t * (3 - 2 * t);
}

export function moveTowards(current: number, target: number, maxDelta: number): number {
  if (Math.abs(target - current) <= maxDelta) return target;
  return current + Math.sign(target - current) * maxDelta;
}

export function deltaAngleDeg(current: number, target: number): number {
  let delta = ((target - current) % 360 + 540) % 360 - 180;
  if (delta < -180) delta += 360;
  return delta;
}

export function vec2(x = 0, y = 0): Vec2 {
  return { x, y };
}

export function vec3(x = 0, y = 0, z = 0): Vec3 {
  return { x, y, z };
}

export function cloneVec3(v: Vec3): Vec3 {
  return { x: v.x, y: v.y, z: v.z };
}

export function vec2LenSq(v: Vec2): number {
  return v.x * v.x + v.y * v.y;
}

export function vec2Len(v: Vec2): number {
  return Math.sqrt(v.x * v.x + v.y * v.y);
}

export function vec2Norm(v: Vec2): Vec2 {
  const len = Math.sqrt(v.x * v.x + v.y * v.y);
  if (len < 1e-8) return { x: 0, y: 0 };
  return { x: v.x / len, y: v.y / len };
}

export function vec2Dist(ax: number, ay: number, bx: number, by: number): number {
  const dx = ax - bx;
  const dy = ay - by;
  return Math.sqrt(dx * dx + dy * dy);
}

export function vec3LenSq(v: Vec3): number {
  return v.x * v.x + v.y * v.y + v.z * v.z;
}

export function vec3Len(v: Vec3): number {
  return Math.sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
}

export function vec3Dist(a: Vec3, b: Vec3): number {
  const dx = a.x - b.x;
  const dy = a.y - b.y;
  const dz = a.z - b.z;
  return Math.sqrt(dx * dx + dy * dy + dz * dz);
}

export function lerpVec3(a: Vec3, b: Vec3, t: number): Vec3 {
  const k = clamp01(t);
  return {
    x: a.x + (b.x - a.x) * k,
    y: a.y + (b.y - a.y) * k,
    z: a.z + (b.z - a.z) * k
  };
}

export function moveTowardsVec3(current: Vec3, target: Vec3, maxDistanceDelta: number): Vec3 {
  const dx = target.x - current.x;
  const dy = target.y - current.y;
  const dz = target.z - current.z;
  const sqDist = dx * dx + dy * dy + dz * dz;
  if (sqDist === 0 || (maxDistanceDelta >= 0 && sqDist <= maxDistanceDelta * maxDistanceDelta)) {
    return { x: target.x, y: target.y, z: target.z };
  }
  const dist = Math.sqrt(sqDist);
  return {
    x: current.x + (dx / dist) * maxDistanceDelta,
    y: current.y + (dy / dist) * maxDistanceDelta,
    z: current.z + (dz / dist) * maxDistanceDelta
  };
}

/**
 * Deterministic seeded PRNG (Mulberry32 / XorShift compatible).
 */
export class SeededRng {
  private state: number;

  constructor(seed = 1337) {
    this.state = seed >>> 0 || 1;
  }

  next(): number {
    let x = this.state;
    x ^= x << 13;
    x ^= x >>> 17;
    x ^= x << 5;
    this.state = x >>> 0;
    return (this.state & 0xffffff) / 0x1000000;
  }

  range(min: number, max: number): number {
    return min + (max - min) * this.next();
  }
}

// Fast 2D Perlin noise matching Unity's Mathf.PerlinNoise range [0, 1]
const PERM = new Uint8Array(512);
(() => {
  const p = new Uint8Array(256);
  for (let i = 0; i < 256; i++) p[i] = i;
  let s = 20261225;
  for (let i = 255; i > 0; i--) {
    s = (s * 1664525 + 1013904223) >>> 0;
    const j = s % (i + 1);
    const tmp = p[i];
    p[i] = p[j];
    p[j] = tmp;
  }
  for (let i = 0; i < 512; i++) PERM[i] = p[i & 255];
})();

function fade(t: number): number {
  return t * t * t * (t * (t * 6 - 15) + 10);
}

function grad(hash: number, x: number, y: number): number {
  switch (hash & 7) {
    case 0:
      return x + y;
    case 1:
      return -x + y;
    case 2:
      return x - y;
    case 3:
      return -x - y;
    case 4:
      return x;
    case 5:
      return -x;
    case 6:
      return y;
    default:
      return -y;
  }
}

export function perlinNoise(x: number, y: number): number {
  const X = Math.floor(x) & 255;
  const Y = Math.floor(y) & 255;
  const xf = x - Math.floor(x);
  const yf = y - Math.floor(y);
  const u = fade(xf);
  const v = fade(yf);

  const aa = PERM[PERM[X] + Y];
  const ab = PERM[PERM[X] + Y + 1];
  const ba = PERM[PERM[X + 1] + Y];
  const bb = PERM[PERM[X + 1] + Y + 1];

  const x1 = lerpUnclamped(grad(aa, xf, yf), grad(ba, xf - 1, yf), u);
  const x2 = lerpUnclamped(grad(ab, xf, yf - 1), grad(bb, xf - 1, yf - 1), u);
  return clamp01(lerpUnclamped(x1, x2, v) * 0.5 + 0.5);
}

/**
 * Handedness bridge: Unity (left-handed, +Z North) <-> Three.js (right-handed, -Z North).
 * Keeps all physics/gameplay coordinates identical to Unity while mapping Z_three = -z.
 */
export interface Vector3Like {
  set(x: number, y: number, z: number): unknown;
}

export interface EulerLike {
  set(x: number, y: number, z: number, order?: 'YXZ' | 'XYZ' | 'ZXY' | 'ZYX' | 'YZX' | 'XZY'): unknown;
}

export function setThreePosFromUnity(target: Vector3Like, v: Vec3): void {
  target.set(v.x, v.y, -v.z);
}

export function setThreePosFromUnityXYZ(target: Vector3Like, x: number, y: number, z: number): void {
  target.set(x, y, -z);
}

export function fromThreePos(v: { x: number; y: number; z: number }): Vec3 {
  return { x: v.x, y: v.y, z: -v.z };
}

/**
 * Maps Unity Quaternion.Euler(rxDeg, ryDeg, rzDeg) under diag(1, 1, -1) reflection.
 */
export function setUnityEuler(
  obj: { rotation: EulerLike },
  rxDeg: number,
  ryDeg: number,
  rzDeg: number
): void {
  obj.rotation.set(-rxDeg * DEG2RAD, -ryDeg * DEG2RAD, rzDeg * DEG2RAD, 'YXZ');
}
