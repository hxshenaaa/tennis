import * as THREE from 'three';
import { clamp01, lerp, perlinNoise, smoothStep } from '../core/MathCoords';

/**
 * Procedural smooth-shaded Three.js BufferGeometry factory.
 * Mirrors Unity AceRally.Visuals.ProceduralMeshFactory with Z_three = -z
 * and outward CCW winding in Three.js right-handed space.
 */
function addOutwardTri(
  indices: number[],
  verts: number[],
  a: number,
  b: number,
  c: number,
  nx: number,
  ny: number,
  nz: number
): void {
  const ax = verts[a * 3], ay = verts[a * 3 + 1], az = verts[a * 3 + 2];
  const bx = verts[b * 3] - ax, by = verts[b * 3 + 1] - ay, bz = verts[b * 3 + 2] - az;
  const cx = verts[c * 3] - ax, cy = verts[c * 3 + 1] - ay, cz = verts[c * 3 + 2] - az;
  // Right-handed outward normal = (b - a) x (c - a)
  const crossX = by * cz - bz * cy;
  const crossY = bz * cx - bx * cz;
  const crossZ = bx * cy - by * cx;
  if (crossX * nx + crossY * ny + crossZ * nz >= 0) {
    indices.push(a, b, c);
  } else {
    indices.push(a, c, b);
  }
}

function addOutwardQuad(
  indices: number[],
  verts: number[],
  a: number,
  b: number,
  c: number,
  d: number,
  nx: number,
  ny: number,
  nz: number
): void {
  addOutwardTri(indices, verts, a, b, c, nx, ny, nz);
  addOutwardTri(indices, verts, a, c, d, nx, ny, nz);
}

export function createOvalTorusGeometry(
  radiusX: number,
  radiusY: number,
  tubeRadius: number,
  ringSegs = 36,
  tubeSegs = 10
): THREE.BufferGeometry {
  const verts: number[] = [];
  const norms: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];

  for (let i = 0; i <= ringSegs; i++) {
    const u = i / ringSegs;
    const theta = u * Math.PI * 2;
    const ct = Math.cos(theta);
    const st = Math.sin(theta);

    const cx = ct * radiusX;
    const cy = st * radiusY;
    const tx = -st * radiusX;
    const ty = ct * radiusY;
    const tLen = Math.hypot(tx, ty) || 1;
    // radial outward perpendicular to tangent in XY plane
    let rx = ty / tLen;
    let ry = -tx / tLen;
    if (rx * cx + ry * cy < 0) {
      rx = -rx;
      ry = -ry;
    }

    for (let j = 0; j <= tubeSegs; j++) {
      const v = j / tubeSegs;
      const phi = v * Math.PI * 2;
      const cp = Math.cos(phi);
      const sp = Math.sin(phi);
      const nx = rx * cp;
      const ny = ry * cp;
      const nz = sp;
      verts.push(cx + nx * tubeRadius, cy + ny * tubeRadius, nz * tubeRadius);
      norms.push(nx, ny, nz);
      uvs.push(u, v);
    }
  }

  const stride = tubeSegs + 1;
  for (let i = 0; i < ringSegs; i++) {
    for (let j = 0; j < tubeSegs; j++) {
      const a = i * stride + j;
      const b = (i + 1) * stride + j;
      const c = (i + 1) * stride + j + 1;
      const d = i * stride + j + 1;
      const nx = norms[a * 3] + norms[b * 3] + norms[c * 3] + norms[d * 3];
      const ny = norms[a * 3 + 1] + norms[b * 3 + 1] + norms[c * 3 + 1] + norms[d * 3 + 1];
      const nz = norms[a * 3 + 2] + norms[b * 3 + 2] + norms[c * 3 + 2] + norms[d * 3 + 2];
      addOutwardQuad(indices, verts, a, b, c, d, nx, ny, nz);
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(norms, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setIndex(indices);
  return geo;
}

export function createOvalDiscGeometry(
  radiusX: number,
  radiusY: number,
  segs = 32
): THREE.BufferGeometry {
  const verts: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];

  verts.push(0, 0, 0);
  uvs.push(0.5, 0.5);
  for (let i = 0; i < segs; i++) {
    const a = (i / segs) * Math.PI * 2;
    const cx = Math.cos(a);
    const sy = Math.sin(a);
    verts.push(cx * radiusX, sy * radiusY, 0);
    uvs.push(0.5 + cx * 0.5, 0.5 + sy * 0.5);
  }
  for (let i = 0; i < segs; i++) {
    indices.push(0, 1 + i, 1 + ((i + 1) % segs));
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}


export function createLatheGeometry(
  profileRadiusY: Array<[number, number]>,
  radialSegs = 20,
  capBottom = true,
  capTop = true,
  pleatedAmp = 0,
  pleatCount = 12
): THREE.BufferGeometry {
  const rows = profileRadiusY.length;
  const verts: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];
  const stride = radialSegs + 1;

  for (let r = 0; r < rows; r++) {
    const v = rows > 1 ? r / (rows - 1) : 0;
    const [baseRadius, y] = profileRadiusY[r];
    const pleatFactor = pleatedAmp * (1 - v * 0.85);
    for (let s = 0; s <= radialSegs; s++) {
      const u = s / radialSegs;
      const ang = u * Math.PI * 2;
      const rad = baseRadius + (pleatFactor > 0 ? Math.sin(ang * pleatCount) * pleatFactor : 0);
      verts.push(Math.cos(ang) * rad, y, -Math.sin(ang) * rad);
      uvs.push(u, v);
    }
  }

  for (let r = 0; r < rows - 1; r++) {
    for (let s = 0; s < radialSegs; s++) {
      const a = r * stride + s;
      const b = (r + 1) * stride + s;
      const c = (r + 1) * stride + s + 1;
      const d = r * stride + s + 1;
      const nx = verts[a * 3] + verts[b * 3] + verts[c * 3] + verts[d * 3];
      const nz = verts[a * 3 + 2] + verts[b * 3 + 2] + verts[c * 3 + 2] + verts[d * 3 + 2];
      addOutwardQuad(indices, verts, a, b, c, d, nx, 0, nz);
    }
  }

  if (capBottom && profileRadiusY[0][0] > 0.001) {
    const cIdx = verts.length / 3;
    verts.push(0, profileRadiusY[0][1], 0);
    uvs.push(0.5, 0);
    for (let s = 0; s < radialSegs; s++) {
      addOutwardTri(indices, verts, cIdx, s, s + 1, 0, -1, 0);
    }
  }

  if (capTop && profileRadiusY[rows - 1][0] > 0.001) {
    const topRow = (rows - 1) * stride;
    const cIdx = verts.length / 3;
    verts.push(0, profileRadiusY[rows - 1][1], 0);
    uvs.push(0.5, 1);
    for (let s = 0; s < radialSegs; s++) {
      addOutwardTri(indices, verts, cIdx, topRow + s, topRow + s + 1, 0, 1, 0);
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}


export function createCurvedBrimGeometry(
  width = 0.34,
  length = 0.24,
  curveDrop = 0.045,
  segX = 12,
  segZ = 6
): THREE.BufferGeometry {
  const verts: number[] = [];
  const indices: number[] = [];
  const thickness = 0.018;

  for (let z = 0; z <= segZ; z++) {
    const vz = z / segZ;
    const taper = Math.sqrt(Math.max(0, Math.min(1, 1 - vz * vz * 0.55)));
    for (let x = 0; x <= segX; x++) {
      const ux = (x / segX) * 2 - 1;
      const px = ux * (width * 0.5) * taper;
      const pz = -(vz * length); // Unity +Z forward -> Three -Z forward
      const py = -ux * ux * curveDrop - vz * 0.025;
      verts.push(px, py + thickness * 0.5, pz);
    }
  }
  const botStart = verts.length / 3;
  for (let i = 0; i < botStart; i++) {
    verts.push(verts[i * 3], verts[i * 3 + 1] - thickness, verts[i * 3 + 2]);
  }

  const stride = segX + 1;
  for (let z = 0; z < segZ; z++) {
    for (let x = 0; x < segX; x++) {
      const a = z * stride + x;
      const b = (z + 1) * stride + x;
      const c = (z + 1) * stride + x + 1;
      const d = z * stride + x + 1;
      addOutwardQuad(indices, verts, a, b, c, d, 0, 1, 0);
      addOutwardQuad(indices, verts, botStart + a, botStart + b, botStart + c, botStart + d, 0, -1, 0);
    }
  }

  for (let x = 0; x < segX; x++) {
    const t0 = segZ * stride + x;
    const t1 = t0 + 1;
    const b0 = botStart + t0;
    const b1 = botStart + t1;
    addOutwardQuad(indices, verts, t0, t1, b1, b0, 0, 0, -1);
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

export function createRoundedShoeGeometry(): THREE.BufferGeometry {
  const verts: number[] = [];
  const indices: number[] = [];
  const segsZ = 8;
  const ringSegs = 12;
  const len = 0.3;

  for (let iz = 0; iz <= segsZ; iz++) {
    const t = iz / segsZ;
    const zUnity = -0.08 + len * t;
    const z = -zUnity; // Three.js -Z forward
    let wProfile = Math.sin(Math.min(1, t * 0.92 + 0.08) * Math.PI) * 0.075 + 0.032;
    if (t > 0.7) wProfile *= 1 + (0.55 - 1) * ((t - 0.7) / 0.3);
    const hProfile = t < 0.45 ? 0.115 : 0.115 + (0.055 - 0.115) * ((t - 0.45) / 0.55);

    for (let r = 0; r <= ringSegs; r++) {
      const a = (r / ringSegs) * Math.PI * 2;
      const x = Math.cos(a) * wProfile;
      const sinA = Math.sin(a);
      const y = sinA < 0 ? 0.035 * (1 + sinA) : 0.035 + sinA * (hProfile - 0.035);
      verts.push(x, y, z);
    }
  }

  const stride = ringSegs + 1;
  for (let iz = 0; iz < segsZ; iz++) {
    for (let r = 0; r < ringSegs; r++) {
      const a = iz * stride + r;
      const b = (iz + 1) * stride + r;
      const c = (iz + 1) * stride + r + 1;
      const d = iz * stride + r + 1;
      const nx = verts[a * 3] + verts[b * 3] + verts[c * 3] + verts[d * 3];
      const ny =
        verts[a * 3 + 1] + verts[b * 3 + 1] + verts[c * 3 + 1] + verts[d * 3 + 1] - 0.055 * 4;
      addOutwardQuad(indices, verts, a, b, c, d, nx, ny, 0);
    }
  }

  const heelC = verts.length / 3;
  verts.push(0, 0.055, 0.085);
  for (let r = 0; r < ringSegs; r++) {
    addOutwardTri(indices, verts, heelC, r, r + 1, 0, 0, 1);
  }

  const toeRow = segsZ * stride;
  const toeC = verts.length / 3;
  verts.push(0, 0.042, -(len - 0.072));
  for (let r = 0; r < ringSegs; r++) {
    addOutwardTri(indices, verts, toeC, toeRow + r, toeRow + r + 1, 0, 0, -1);
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

export function createCurvedCylinderGeometry(
  spine: THREE.Vector3[],
  radii: number[],
  radialSegs = 10
): THREE.BufferGeometry {
  const verts: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];
  const stride = radialSegs + 1;

  for (let i = 0; i < spine.length; i++) {
    const fwd = new THREE.Vector3();
    if (i === 0) fwd.subVectors(spine[1], spine[0]);
    else if (i === spine.length - 1) fwd.subVectors(spine[i], spine[i - 1]);
    else fwd.subVectors(spine[i + 1], spine[i - 1]);
    fwd.normalize();

    const refUp =
      Math.abs(fwd.x) > 0.9 ? new THREE.Vector3(0, 0, 1) : new THREE.Vector3(1, 0, 0);
    const side = new THREE.Vector3().crossVectors(fwd, refUp).normalize();
    const binorm = new THREE.Vector3().crossVectors(side, fwd).normalize();

    const v = i / (spine.length - 1);
    for (let s = 0; s <= radialSegs; s++) {
      const u = s / radialSegs;
      const ang = u * Math.PI * 2;
      const dir = new THREE.Vector3()
        .addScaledVector(side, Math.cos(ang))
        .addScaledVector(binorm, Math.sin(ang));
      verts.push(
        spine[i].x + dir.x * radii[i],
        spine[i].y + dir.y * radii[i],
        spine[i].z + dir.z * radii[i]
      );
      uvs.push(u, v);
    }
  }

  for (let i = 0; i < spine.length - 1; i++) {
    for (let s = 0; s < radialSegs; s++) {
      const a = i * stride + s;
      const b = (i + 1) * stride + s;
      const c = (i + 1) * stride + s + 1;
      const d = i * stride + s + 1;
      const mid = new THREE.Vector3().addVectors(spine[i], spine[i + 1]).multiplyScalar(0.5);
      const vx = (verts[a * 3] + verts[b * 3] + verts[c * 3] + verts[d * 3]) * 0.25 - mid.x;
      const vy = (verts[a * 3 + 1] + verts[b * 3 + 1] + verts[c * 3 + 1] + verts[d * 3 + 1]) * 0.25 - mid.y;
      const vz = (verts[a * 3 + 2] + verts[b * 3 + 2] + verts[c * 3 + 2] + verts[d * 3 + 2]) * 0.25 - mid.z;
      addOutwardQuad(indices, verts, a, b, c, d, vx, vy, vz);
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

/**
 * Stylized feathered tropical palm frond extending along +Z from stem (0,0,0)
 * with an arched central midrib and V-folded serrated pinnate leaflets.
 * Uses vertex colors (base emerald -> sunlit tropical green tip).
 */
export function createPalmFrondGeometry(
  length = 3.5,
  maxWidth = 0.94,
  archDrop = 0.95,
  leafletPairs = 13
): THREE.BufferGeometry {
  const verts: number[] = [];
  const colors: number[] = [];
  const indices: number[] = [];

  const pushVert = (x: number, y: number, z: number, r: number, g: number, b: number) => {
    verts.push(x, y, z);
    colors.push(r, g, b);
    return verts.length / 3 - 1;
  };

  // Spine helper along t in [0, 1]
  const spineY = (t: number) => Math.sin(t * Math.PI * 0.85) * 0.36 - t * t * archDrop;
  const spineZ = (t: number) => t * length;

  // Slender central midrib strip
  const ribSegs = leafletPairs + 2;
  for (let i = 0; i < ribSegs; i++) {
    const t0 = i / ribSegs;
    const t1 = (i + 1) / ribSegs;
    const w0 = lerp(0.055, 0.012, t0);
    const w1 = lerp(0.055, 0.012, t1);
    const y0 = spineY(t0);
    const y1 = spineY(t1);
    const z0 = spineZ(t0);
    const z1 = spineZ(t1);

    const a = pushVert(-w0, y0, z0, 0.16, 0.48, 0.18);
    const b = pushVert(w0, y0, z0, 0.16, 0.48, 0.18);
    const c = pushVert(w1, y1, z1, 0.28, 0.64, 0.24);
    const d = pushVert(-w1, y1, z1, 0.28, 0.64, 0.24);
    indices.push(a, b, c, a, c, d);
  }

  // Feathered left/right pinnate leaflet blades
  for (let i = 0; i < leafletPairs; i++) {
    const t = 0.08 + (i / leafletPairs) * 0.88;
    const env = Math.sin(clamp01((t - 0.03) / 0.97) * Math.PI);
    const bladeLen = maxWidth * (0.28 + 0.88 * Math.pow(env, 0.72));
    const bladeHalfW = (length / leafletPairs) * 0.41;

    const sy = spineY(t);
    const sz = spineZ(t);
    const syPrev = spineY(Math.max(0, t - 0.02));
    const szPrev = spineZ(Math.max(0, t - 0.02));

    const rBase = lerp(0.11, 0.2, t);
    const gBase = lerp(0.41, 0.56, t);
    const bBase = lerp(0.17, 0.21, t);

    const rTip = lerp(0.24, 0.4, t);
    const gTip = lerp(0.58, 0.76, t);
    const bTip = lerp(0.22, 0.29, t);

    const tipForwardSweep = bladeLen * 0.42;
    const vDrop = bladeLen * 0.36; // Natural downward V-fold

    for (const side of [-1, 1]) {
      const i0 = pushVert(side * 0.02, syPrev, szPrev - bladeHalfW * 0.2, rBase, gBase, bBase);
      const i1 = pushVert(side * 0.02, sy, sz + bladeHalfW * 0.65, rBase, gBase, bBase);
      const iMid = pushVert(
        side * bladeLen * 0.56,
        sy - vDrop * 0.35 + 0.03,
        sz + tipForwardSweep * 0.42,
        lerp(rBase, rTip, 0.5),
        lerp(gBase, gTip, 0.5),
        lerp(bBase, bTip, 0.5)
      );
      const iTip = pushVert(
        side * bladeLen,
        sy - vDrop,
        sz + tipForwardSweep,
        rTip,
        gTip,
        bTip
      );

      if (side > 0) {
        indices.push(i0, i1, iMid, i1, iTip, iMid);
      } else {
        indices.push(i0, iMid, i1, i1, iMid, iTip);
      }
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(colors, 3));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

/**
 * Continuous sculpted 3D coastal mountain range mesh framing left & right headlands
 * with an open scenic bay saddle near the sun so the sunset shines cleanly across the water.
 */
export function createCoastalMountainRangeGeometry(
  spanX = 340,
  baseZUnity = 92,
  depthZ = 34,
  zSign = 1,
  maxPeak = 18.5,
  seed = 101
): THREE.BufferGeometry {
  const segX = 112;
  const segZ = 12;
  const verts: number[] = [];
  const colors: number[] = [];
  const indices: number[] = [];

  const cBase = { r: 0.275, g: 0.231, b: 0.388 }; // #463b63 twilight plum-indigo
  const cMid = { r: 0.478, g: 0.318, b: 0.459 }; // #7a5175 dusty mauve
  const cCrest = { r: 0.91, g: 0.58, b: 0.431 }; // #e8946e sunlit coral-peach

  const ox = seed * 1.73;
  const oz = seed * 2.91;

  for (let iz = 0; iz <= segZ; iz++) {
    const vz = iz / segZ; // 0 = shoreline facing court, 1 = back slope
    const zUnity = baseZUnity + zSign * (vz - 0.5) * depthZ;
    const zThree = -zUnity;

    // Cross-sectional ridge envelope: rises smoothly from water at shoreline, peaks near vz=0.58
    const frontRamp = smoothStep(0.0, 0.56, vz);
    const backRamp = 1.0 - smoothStep(0.62, 1.0, vz) * 0.42;
    const crossEnv = frontRamp * backRamp;

    for (let ix = 0; ix <= segX; ix++) {
      const ux = ix / segX;
      const x = (ux - 0.5) * spanX;

      // Framing coastal headlands on West & East with open bay saddle near x ~ 4..10
      const distFromBay = Math.abs(x - 5.5);
      const bayCarve = smoothStep(9.0, 36.0, distFromBay);
      const westMass = Math.exp(-Math.pow((x + 38) / 34, 2)) * 0.95;
      const eastMass = Math.exp(-Math.pow((x - 42) / 32, 2)) * 0.9;
      const farWings = smoothStep(30.0, 95.0, Math.abs(x)) * 0.72;
      const headlandEnv = clamp01(0.18 + bayCarve * 0.42 + westMass + eastMass + farWings);

      // Multi-octave ridged noise for organic jagged coastal spurs
      const n1 = 1.0 - Math.abs(perlinNoise(x * 0.032 + ox, vz * 1.8 + oz) * 2 - 1);
      const n2 = 1.0 - Math.abs(perlinNoise(x * 0.075 + ox * 1.9, vz * 3.4 + oz * 0.7) * 2 - 1);
      const n3 = perlinNoise(x * 0.16 + ox * 3.1, vz * 5.0 + oz);
      const ridge = n1 * n1 * 0.58 + n2 * 0.28 + n3 * 0.14;

      const lowFoot = (1.0 - bayCarve) * 2.4;
      let y = -1.95 + (headlandEnv * ridge * maxPeak + lowFoot * ridge) * crossEnv;
      // Keep shoreline edge cleanly submerged below water level
      if (vz < 0.06) y = -1.95;

      verts.push(x, y, zThree);

      const hNorm = clamp01((y + 1.4) / maxPeak);
      // Warm sunlit bias on inner slopes facing the bay sun (x ~ 5.5)
      const sunFace = Math.exp(-Math.pow((x - 5.5) / 55, 2)) * smoothStep(0.18, 0.72, hNorm);
      let r = lerp(cBase.r, cMid.r, smoothStep(0.0, 0.55, hNorm));
      let g = lerp(cBase.g, cMid.g, smoothStep(0.0, 0.55, hNorm));
      let b = lerp(cBase.b, cMid.b, smoothStep(0.0, 0.55, hNorm));

      const crestMix = clamp01(smoothStep(0.45, 0.92, hNorm) * 0.68 + sunFace * 0.42);
      r = lerp(r, cCrest.r, crestMix);
      g = lerp(g, cCrest.g, crestMix);
      b = lerp(b, cCrest.b, crestMix);

      colors.push(r, g, b);
    }
  }

  const stride = segX + 1;
  for (let iz = 0; iz < segZ; iz++) {
    for (let ix = 0; ix < segX; ix++) {
      const a = iz * stride + ix;
      const b = a + 1;
      const c = (iz + 1) * stride + ix + 1;
      const d = (iz + 1) * stride + ix;
      addOutwardQuad(indices, verts, a, b, c, d, 0, 1, -zSign * 0.4);
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(colors, 3));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

/**
 * Resort awning front valance strip along Z axis with rounded scalloped bottom hem.
 */
export function createScallopedValanceGeometry(
  length = 26.2,
  dropHeight = 0.38,
  scallops = 20
): THREE.BufferGeometry {
  const segsPerScallop = 6;
  const totalSegs = scallops * segsPerScallop;
  const verts: number[] = [];
  const uvs: number[] = [];
  const indices: number[] = [];

  for (let i = 0; i <= totalSegs; i++) {
    const u = i / totalSegs;
    const z = (u - 0.5) * length;
    const localU = (i % segsPerScallop) / segsPerScallop;
    const scallopDrop = Math.sin(localU * Math.PI) * dropHeight * 0.52;
    const bottomY = -(dropHeight * 0.48 + scallopDrop);

    verts.push(0, 0, z);
    uvs.push(u * 10, 1);
    verts.push(0, bottomY, z);
    uvs.push(u * 10, 0);
  }

  for (let i = 0; i < totalSegs; i++) {
    const a = i * 2;
    const b = a + 1;
    const c = a + 2;
    const d = a + 3;
    indices.push(a, b, c, b, d, c);
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  return geo;
}

/**
 * Dynamic world-space ribbon trail (replaces Unity TrailRenderer reliably on WebGL/ANGLE).
 */
export class RibbonTrail {
  mesh: THREE.Mesh;
  private material: THREE.MeshBasicMaterial;
  private geometry: THREE.BufferGeometry;
  private positions: Float32Array;
  private alphas: Float32Array;
  private points: Array<{ p: THREE.Vector3; age: number }> = [];
  private maxPoints: number;
  private lifetime: number;
  private startWidth: number;
  private endWidth: number;
  private minDistSq: number;
  private baseColor = new THREE.Color(1, 0.95, 0.25);
  private baseOpacity = 0.8;
  emitting = false;

  constructor(
    scene: THREE.Scene,
    maxPoints = 24,
    lifetime = 0.22,
    startWidth = 0.24,
    endWidth = 0.02,
    minVertexDistance = 0.05
  ) {
    this.maxPoints = maxPoints;
    this.lifetime = lifetime;
    this.startWidth = startWidth;
    this.endWidth = endWidth;
    this.minDistSq = minVertexDistance * minVertexDistance;

    this.geometry = new THREE.BufferGeometry();
    this.positions = new Float32Array(maxPoints * 2 * 3);
    this.alphas = new Float32Array(maxPoints * 2);
    const colors = new Float32Array(maxPoints * 2 * 4);
    const indices: number[] = [];
    for (let i = 0; i < maxPoints - 1; i++) {
      const a = i * 2;
      const b = a + 1;
      const c = a + 2;
      const d = a + 3;
      indices.push(a, b, c, b, d, c);
    }
    this.geometry.setAttribute('position', new THREE.BufferAttribute(this.positions, 3));
    this.geometry.setAttribute('color', new THREE.BufferAttribute(colors, 4));
    this.geometry.setIndex(indices);
    this.geometry.setDrawRange(0, 0);

    this.material = new THREE.MeshBasicMaterial({
      vertexColors: true,
      transparent: true,
      depthWrite: false,
      side: THREE.DoubleSide
    });
    this.mesh = new THREE.Mesh(this.geometry, this.material);
    this.mesh.frustumCulled = false;
    this.mesh.renderOrder = 3;
    scene.add(this.mesh);
  }

  setColor(hexOrColor: THREE.ColorRepresentation, opacity = 0.82): void {
    this.baseColor.set(hexOrColor);
    this.baseOpacity = opacity;
  }

  clear(): void {
    this.points.length = 0;
    this.geometry.setDrawRange(0, 0);
  }

  update(dt: number, tipWorldPos: THREE.Vector3, camPos: THREE.Vector3): void {
    for (let i = this.points.length - 1; i >= 0; i--) {
      this.points[i].age += dt;
      if (this.points[i].age >= this.lifetime) {
        this.points.splice(i, 1);
      }
    }

    if (this.emitting) {
      if (
        this.points.length === 0 ||
        this.points[0].p.distanceToSquared(tipWorldPos) >= this.minDistSq
      ) {
        this.points.unshift({ p: tipWorldPos.clone(), age: 0 });
        if (this.points.length > this.maxPoints) {
          this.points.length = this.maxPoints;
        }
      }
    }

    const n = this.points.length;
    if (n < 2) {
      this.geometry.setDrawRange(0, 0);
      return;
    }

    const colorAttr = this.geometry.getAttribute('color') as THREE.BufferAttribute;
    const colArr = colorAttr.array as Float32Array;
    const dir = new THREE.Vector3();
    const toCam = new THREE.Vector3();
    const side = new THREE.Vector3();

    for (let i = 0; i < n; i++) {
      const pt = this.points[i];
      const u = i / (n - 1);
      const ageAlpha = Math.max(0, 1 - pt.age / this.lifetime);
      const halfW = (this.startWidth + (this.endWidth - this.startWidth) * u) * 0.5;

      if (i < n - 1) dir.subVectors(pt.p, this.points[i + 1].p);
      else dir.subVectors(this.points[i - 1].p, pt.p);
      if (dir.lengthSq() < 1e-6) dir.set(0, 1, 0);
      else dir.normalize();

      toCam.subVectors(camPos, pt.p).normalize();
      side.crossVectors(dir, toCam);
      if (side.lengthSq() < 1e-6) side.set(1, 0, 0);
      else side.normalize();

      const vi = i * 6;
      this.positions[vi] = pt.p.x + side.x * halfW;
      this.positions[vi + 1] = pt.p.y + side.y * halfW;
      this.positions[vi + 2] = pt.p.z + side.z * halfW;
      this.positions[vi + 3] = pt.p.x - side.x * halfW;
      this.positions[vi + 4] = pt.p.y - side.y * halfW;
      this.positions[vi + 5] = pt.p.z - side.z * halfW;

      const a = this.baseOpacity * ageAlpha * (1 - u);
      const ci = i * 8;
      colArr[ci] = this.baseColor.r;
      colArr[ci + 1] = this.baseColor.g;
      colArr[ci + 2] = this.baseColor.b;
      colArr[ci + 3] = a;
      colArr[ci + 4] = this.baseColor.r;
      colArr[ci + 5] = this.baseColor.g;
      colArr[ci + 6] = this.baseColor.b;
      colArr[ci + 7] = a;
      this.alphas[i * 2] = a;
    }

    (this.geometry.getAttribute('position') as THREE.BufferAttribute).needsUpdate = true;
    colorAttr.needsUpdate = true;
    this.geometry.setDrawRange(0, (n - 1) * 6);
  }
}
