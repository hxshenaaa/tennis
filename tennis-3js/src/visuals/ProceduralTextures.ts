import * as THREE from 'three';
import { clamp, clamp01, lerp, perlinNoise, SeededRng, smoothStep } from '../core/MathCoords';

export interface RGB {
  r: number;
  g: number;
  b: number;
  a?: number;
}

function makeCanvas(w: number, h: number): { canvas: HTMLCanvasElement; ctx: CanvasRenderingContext2D } {
  const canvas = document.createElement('canvas');
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext('2d')!;
  return { canvas, ctx };
}

function finalizeTexture(
  canvas: HTMLCanvasElement,
  repeat = false,
  isColor = true
): THREE.CanvasTexture {
  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = repeat ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  tex.wrapT = repeat ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  tex.colorSpace = isColor ? THREE.SRGBColorSpace : THREE.NoColorSpace;
  tex.needsUpdate = true;
  return tex;
}

function px(img: Uint8ClampedArray, w: number, h: number, x: number, y: number, r: number, g: number, b: number, a = 1): void {
  // Flip Y because Canvas2D origin is top-left while Unity Texture2D origin is bottom-left.
  const cy = h - 1 - y;
  const idx = (cy * w + x) * 4;
  img[idx] = Math.round(clamp01(r) * 255);
  img[idx + 1] = Math.round(clamp01(g) * 255);
  img[idx + 2] = Math.round(clamp01(b) * 255);
  img[idx + 3] = Math.round(clamp01(a) * 255);
}

/**
 * Full-court 1:1 UV-mapped realistic crushed-brick clay PBR surface (albedo + Sobel normal map).
 */
export function createRealisticClayPBR(
  albedoW = 1024,
  albedoH = 512,
  normalSize = 512
): { albedo: THREE.CanvasTexture; normalMap: THREE.CanvasTexture } {
  const baseClay = { r: 0.71, g: 0.31, b: 0.17 };
  const deepClay = { r: 0.55, g: 0.23, b: 0.12 };
  const dustyOchre = { r: 0.84, g: 0.45, b: 0.27 };
  const darkFleck = { r: 0.42, g: 0.17, b: 0.09 };
  const quartzFleck = { r: 0.9, g: 0.62, b: 0.42 };

  const aCanvas = makeCanvas(albedoW, albedoH);
  const aImg = aCanvas.ctx.createImageData(albedoW, albedoH);
  const ad = aImg.data;
  let rng = 20261224 >>> 0;

  for (let y = 0; y < albedoH; y++) {
    const v = y / (albedoH - 1); // South (0) -> North (1)
    const distNet = Math.abs(v - 0.5);
    const netShade = Math.exp(-distNet * distNet * 95) * 0.14;
    const edgeV = smoothStep(0, 0.09, v) * smoothStep(0, 0.09, 1 - v);

    const wearS = Math.exp(-Math.pow((v - 0.125) / 0.075, 2));
    const wearN = Math.exp(-Math.pow((v - 0.875) / 0.075, 2));
    const wearT =
      Math.exp(-Math.pow((v - 0.29) / 0.055, 2)) + Math.exp(-Math.pow((v - 0.71) / 0.055, 2));

    for (let x = 0; x < albedoW; x++) {
      const u = x / (albedoW - 1);
      const edgeU = smoothStep(0, 0.1, u) * smoothStep(0, 0.1, 1 - u);
      const apronFactor = 1 - edgeU * edgeV;

      const broomWave = Math.sin(u * Math.PI * 16) * 0.032;
      const fineBrush = (perlinNoise(u * 42, v * 180) - 0.5) * 0.055;
      const macro = (perlinNoise(u * 4.5 + 2.1, v * 6.5 + 0.7) - 0.5) * 0.11;
      const midNoise = (perlinNoise(u * 16 + 7.3, v * 22 + 4.1) - 0.5) * 0.07;

      const centerMaskU = Math.exp(-Math.pow((u - 0.5) / 0.28, 2));
      const serveStanceU =
        Math.exp(-Math.pow((u - 0.36) / 0.08, 2)) + Math.exp(-Math.pow((u - 0.64) / 0.08, 2));
      const scuff = perlinNoise(u * 28 + 1.4, v * 34 + 9.2);
      let wearAmt = clamp01(
        (wearS + wearN) * (centerMaskU * 0.75 + serveStanceU * 0.45) + wearT * centerMaskU * 0.32
      );
      wearAmt *= smoothStep(0.28, 0.78, scuff);

      const skidNoise = perlinNoise(u * 38, v * 12 + 3.7);
      const skid = wearS + wearN > 0.35 && skidNoise > 0.74 ? (skidNoise - 0.74) * 1.4 : 0;

      const tDeep = clamp01(apronFactor * 0.42 + netShade - macro * 0.6);
      let r = lerp(baseClay.r, deepClay.r, tDeep);
      let g = lerp(baseClay.g, deepClay.g, tDeep);
      let b = lerp(baseClay.b, deepClay.b, tDeep);

      const tOchre = clamp01(wearAmt * 0.58 + skid * 0.45 + Math.max(0, broomWave + macro * 0.5));
      r = lerp(r, dustyOchre.r, tOchre);
      g = lerp(g, dustyOchre.g, tOchre);
      b = lerp(b, dustyOchre.b, tOchre);

      const fb = fineBrush + midNoise * 0.5;
      r += fb;
      g += fb * 0.55;
      b += fb * 0.35;

      rng ^= rng << 13;
      rng ^= rng >>> 17;
      rng ^= rng << 5;
      const rn = (rng & 0xffff) / 65535;
      if (rn < 0.045) {
        r = lerp(r, darkFleck.r, 0.45);
        g = lerp(g, darkFleck.g, 0.45);
        b = lerp(b, darkFleck.b, 0.45);
      } else if (rn > 0.965) {
        r = lerp(r, quartzFleck.r, 0.38);
        g = lerp(g, quartzFleck.g, 0.38);
        b = lerp(b, quartzFleck.b, 0.38);
      } else {
        const mult = 0.96 + rn * 0.08;
        r *= mult;
        g *= mult;
        b *= mult;
      }

      px(ad, albedoW, albedoH, x, y, r, g, b, 1);
    }
  }
  aCanvas.ctx.putImageData(aImg, 0, 0);
  const albedo = finalizeTexture(aCanvas.canvas, false, true);
  albedo.anisotropy = 8;

  // Normal map
  const height = new Float32Array(normalSize * normalSize);
  let nRng = 88172645 >>> 0;
  for (let y = 0; y < normalSize; y++) {
    const v = y / (normalSize - 1);
    for (let x = 0; x < normalSize; x++) {
      const u = x / (normalSize - 1);
      nRng ^= nRng << 13;
      nRng ^= nRng >>> 17;
      nRng ^= nRng << 5;
      const micro = ((nRng & 0xffff) / 65535 - 0.5) * 0.42;
      const brush =
        Math.sin(u * Math.PI * 16) * 0.09 + (perlinNoise(u * 40, v * 150) - 0.5) * 0.25;
      const grit = (perlinNoise(u * 90, v * 90) - 0.5) * 0.32;
      height[y * normalSize + x] = micro + brush + grit;
    }
  }

  const nCanvas = makeCanvas(normalSize, normalSize);
  const nImg = nCanvas.ctx.createImageData(normalSize, normalSize);
  const nd = nImg.data;
  const strength = 1.35;
  for (let y = 0; y < normalSize; y++) {
    const ym = Math.max(0, y - 1);
    const yp = Math.min(normalSize - 1, y + 1);
    for (let x = 0; x < normalSize; x++) {
      const xm = Math.max(0, x - 1);
      const xp = Math.min(normalSize - 1, x + 1);
      const dx = (height[y * normalSize + xp] - height[y * normalSize + xm]) * strength;
      const dy = (height[yp * normalSize + x] - height[ym * normalSize + x]) * strength;
      const invLen = 1 / Math.sqrt(dx * dx + dy * dy + 1);
      px(
        nd,
        normalSize,
        normalSize,
        x,
        y,
        -dx * invLen * 0.5 + 0.5,
        -dy * invLen * 0.5 + 0.5,
        invLen * 0.5 + 0.5,
        1
      );
    }
  }
  nCanvas.ctx.putImageData(nImg, 0, 0);
  const normalMap = finalizeTexture(nCanvas.canvas, false, false);
  normalMap.anisotropy = 8;

  return { albedo, normalMap };
}

export function createDustyLineTexture(size = 128): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const rng = new SeededRng(551);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const u = x / (size - 1);
      const edge = clamp01(Math.min(u, 1 - u) / 0.16);
      const speck = rng.next();
      const dustAmt = clamp01((1 - edge) * 0.45 + (speck > 0.92 ? 0.28 : speck * 0.08));
      px(
        d,
        size,
        size,
        x,
        y,
        lerp(0.95, 0.76, dustAmt),
        lerp(0.93, 0.39, dustAmt),
        lerp(0.89, 0.23, dustAmt),
        1
      );
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, true, true);
}

export function createNetTexture(size = 64): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const wire = x % 16 <= 1 || y % 16 <= 1;
      if (wire) px(d, size, size, x, y, 0.96, 0.96, 0.96, 0.65);
      else px(d, size, size, x, y, 0, 0, 0, 0.04);
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = finalizeTexture(canvas, true, true);
  tex.repeat.set(18, 3);
  return tex;
}

export function createStringGridTexture(
  size: number,
  stringColor: RGB,
  stencilColor: RGB
): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const mainStep = size / 14;
  const crossStep = size / 16;

  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const dx = Math.abs(((x + mainStep * 0.5) % mainStep) - mainStep * 0.5);
      const dy = Math.abs(((y + crossStep * 0.5) % crossStep) - crossStep * 0.5);
      const isStr = dx < 1.35 || dy < 1.35;
      if (!isStr) {
        px(d, size, size, x, y, 0, 0, 0, 0);
        continue;
      }
      const nx = (x / size) * 2 - 1;
      const ny = (y / size) * 2 - 1;
      const dist = Math.sqrt(nx * nx + ny * ny);
      const inStencil =
        Math.abs(dist - 0.34) < 0.08 ||
        (Math.abs(nx) < 0.22 && Math.abs(ny + Math.abs(nx) * 0.8 - 0.05) < 0.09);
      const c = inStencil ? stencilColor : stringColor;
      px(d, size, size, x, y, c.r, c.g, c.b, c.a ?? 0.9);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, false, true);
}

export function createGripTexture(size: number, baseColor: RGB, wrapLineColor: RGB): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const band = (x + y * 2) % 24;
      const c = band < 3 ? wrapLineColor : baseColor;
      px(d, size, size, x, y, c.r, c.g, c.b, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, true, true);
}

export function createJerseyTexture(primary: RGB, trim: RGB, accent: RGB): THREE.CanvasTexture {
  const w = 128;
  const h = 128;
  const { canvas, ctx } = makeCanvas(w, h);
  const img = ctx.createImageData(w, h);
  const d = img.data;
  for (let y = 0; y < h; y++) {
    const ny = y / h;
    for (let x = 0; x < w; x++) {
      const nx = (x / w) * 2 - 1;
      let col = primary;
      if (ny > 0.86 || ny < 0.12) {
        col = trim;
      } else {
        const chev = Math.abs(ny - 0.42 - Math.abs(Math.abs(nx) - 0.5) * 0.55);
        if (chev < 0.06 && ny > 0.35 && ny < 0.72) col = trim;
        else if (Math.abs(chev - 0.07) < 0.025 && ny > 0.35 && ny < 0.72) col = accent;
      }
      px(d, w, h, x, y, col.r, col.g, col.b, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, false, true);
}

export function createStripedCanopyTexture(
  width = 256,
  height = 256,
  horizontalBands = false
): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(width, height);
  const img = ctx.createImageData(width, height);
  const d = img.data;
  const cream = { r: 0.957, g: 0.925, b: 0.863 }; // #f4ecdc warm resort cream
  const teal = { r: 0.09, g: 0.322, b: 0.31 }; // #17524f Monte-Carlo emerald-teal
  const pin = { r: 0.835, g: 0.695, b: 0.37 }; // subtle woven gold pinstripe
  const rng = new SeededRng(7331);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const bandPos = (horizontalBands ? y : x) % 128;
      let c = bandPos < 64 ? cream : teal;
      if (bandPos === 62 || bandPos === 63 || bandPos === 126 || bandPos === 127) {
        c = pin;
      }
      // Subtle woven canvas fabric grain (no horizontal border seams!)
      const weave = ((x + y) % 2 === 0 ? 0.012 : -0.012) + (rng.next() - 0.5) * 0.025;
      px(d, width, height, x, y, c.r + weave, c.g + weave, c.b + weave, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = finalizeTexture(canvas, true, true);
  if (horizontalBands) {
    tex.repeat.set(1, 10);
  } else {
    tex.repeat.set(1, 1);
  }
  tex.anisotropy = 4;
  return tex;
}

export function createPalmTrunkTexture(width = 64, height = 256): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(width, height);
  const img = ctx.createImageData(width, height);
  const d = img.data;
  const lightBark = { r: 0.52, g: 0.35, b: 0.24 };
  const darkBark = { r: 0.35, g: 0.22, b: 0.14 };
  const scarRing = { r: 0.24, g: 0.15, b: 0.09 };
  const rng = new SeededRng(411);

  for (let y = 0; y < height; y++) {
    const v = y / height;
    const ringWave = Math.sin(v * Math.PI * 26);
    const isScar = ringWave > 0.72;
    for (let x = 0; x < width; x++) {
      const u = x / width;
      const fiber = (perlinNoise(u * 14, v * 5) - 0.5) * 0.16;
      const grain = (rng.next() - 0.5) * 0.05;
      const blend = clamp01(0.45 + ringWave * 0.3 + fiber);
      let r = lerp(darkBark.r, lightBark.r, blend) + grain;
      let g = lerp(darkBark.g, lightBark.g, blend) + grain * 0.8;
      let b = lerp(darkBark.b, lightBark.b, blend) + grain * 0.6;
      if (isScar) {
        r = lerp(r, scarRing.r, 0.58);
        g = lerp(g, scarRing.g, 0.58);
        b = lerp(b, scarRing.b, 0.58);
      }
      px(d, width, height, x, y, r, g, b, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = finalizeTexture(canvas, true, true);
  tex.repeat.set(1, 2);
  return tex;
}

export function createTravertinePaverTexture(size = 256): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const rng = new SeededRng(998);
  const rows = 4;
  const cols = 2;
  const rowH = size / rows;
  const colW = size / cols;

  for (let y = 0; y < size; y++) {
    const rIdx = Math.floor(y / rowH);
    const localY = y - rIdx * rowH;
    const offset = rIdx % 2 === 0 ? 0 : colW * 0.5;
    for (let x = 0; x < size; x++) {
      const sx = (x + offset) % size;
      const cIdx = Math.floor(sx / colW);
      const localX = sx - cIdx * colW;

      const grout = localY < 2 || localX < 2 || localY >= rowH - 1 || localX >= colW - 1;
      if (grout) {
        px(d, size, size, x, y, 0.68, 0.56, 0.44, 1);
        continue;
      }

      const tileSeed = ((rIdx * 31 + cIdx * 17) % 11) / 11;
      const tone = (tileSeed - 0.5) * 0.06;
      const wave = (perlinNoise(x * 0.05 + tileSeed * 5, y * 0.08) - 0.5) * 0.07;
      const speck = (rng.next() - 0.5) * 0.035;
      const shade = 1.0 + tone + wave + speck;
      px(
        d,
        size,
        size,
        x,
        y,
        0.865 * shade,
        0.755 * shade,
        0.618 * shade,
        1
      );
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = finalizeTexture(canvas, true, true);
  tex.repeat.set(28, 12);
  tex.anisotropy = 4;
  return tex;
}

export function createAcrylicSurroundTexture(size = 256): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const rng = new SeededRng(332);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const u = x / size;
      const v = y / size;
      const macro = (perlinNoise(u * 6, v * 6) - 0.5) * 0.05;
      const grit = (rng.next() - 0.5) * 0.035;
      const s = 1 + macro + grit;
      px(d, size, size, x, y, 0.068 * s, 0.335 * s, 0.342 * s, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = finalizeTexture(canvas, true, true);
  tex.repeat.set(6, 9);
  tex.anisotropy = 4;
  return tex;
}

export function createSunsetSkyTexture(width = 512, height = 256): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(width, height);
  const img = ctx.createImageData(width, height);
  const d = img.data;

  const cTop = { r: 0.32, g: 0.24, b: 0.48 };
  const cMidHigh = { r: 0.76, g: 0.42, b: 0.52 };
  const cMidLow = { r: 0.98, g: 0.62, b: 0.42 };
  const cHorizon = { r: 1.0, g: 0.87, b: 0.56 };

  for (let y = 0; y < height; y++) {
    const t = y / (height - 1);
    let gr: number;
    let gg: number;
    let gb: number;
    if (t < 0.3) {
      const u = t / 0.3;
      gr = lerp(cHorizon.r, cMidLow.r, u);
      gg = lerp(cHorizon.g, cMidLow.g, u);
      gb = lerp(cHorizon.b, cMidLow.b, u);
    } else if (t < 0.65) {
      const u = (t - 0.3) / 0.35;
      gr = lerp(cMidLow.r, cMidHigh.r, u);
      gg = lerp(cMidLow.g, cMidHigh.g, u);
      gb = lerp(cMidLow.b, cMidHigh.b, u);
    } else {
      const u = (t - 0.65) / 0.35;
      gr = lerp(cMidHigh.r, cTop.r, u);
      gg = lerp(cMidHigh.g, cTop.g, u);
      gb = lerp(cMidHigh.b, cTop.b, u);
    }

    for (let x = 0; x < width; x++) {
      const u = x / (width - 1);
      const n1 = perlinNoise(u * 6.5 + 1.2, t * 8.0 + 0.4);
      const n2 = perlinNoise(u * 13 + 4.1, t * 14 + 2.3);
      const cloudMask = clamp01((n1 * 0.7 + n2 * 0.3 - 0.56) * 5.0);
      const bandFade = Math.sin(clamp01((t - 0.14) / 0.68) * Math.PI);
      const blend = cloudMask * bandFade * 0.62;
      const cr = 1.0;
      const cg = lerp(0.88, 0.68, t);
      const cb = lerp(0.72, 0.68, t);
      px(d, width, height, x, y, lerp(gr, cr, blend), lerp(gg, cg, blend), lerp(gb, cb, blend), 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, false, true);
}

export function createOceanSunsetTexture(size = 256): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;

  const deepSea = { r: 0.14, g: 0.36, b: 0.56 };
  const warmSea = { r: 0.32, g: 0.46, b: 0.64 };
  const glitter = { r: 1.0, g: 0.86, b: 0.52 };

  for (let y = 0; y < size; y++) {
    const ty = y / (size - 1);
    const br = lerp(deepSea.r, warmSea.r, ty);
    const bg = lerp(deepSea.g, warmSea.g, ty);
    const bb = lerp(deepSea.b, warmSea.b, ty);
    for (let x = 0; x < size; x++) {
      const tx = x / (size - 1);
      const ripple = Math.sin(ty * 90 + perlinNoise(tx * 12, ty * 12) * 4);
      const sunDist = Math.abs(tx - 0.52);
      const sunColMask = Math.exp(-sunDist * sunDist * 65) * smoothStep(0.05, 0.95, ty);
      const sparkle = ripple > 0.35 ? (ripple - 0.35) * 1.6 : 0;
      let r = lerp(br, 0.45, sparkle * 0.22);
      let g = lerp(bg, 0.62, sparkle * 0.22);
      let b = lerp(bb, 0.78, sparkle * 0.22);
      const gl = sunColMask * (0.35 + sparkle * 0.65);
      r = lerp(r, glitter.r, gl);
      g = lerp(g, glitter.g, gl);
      b = lerp(b, glitter.b, gl);
      px(d, size, size, x, y, r, g, b, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, false, true);
}

export function createWallBannerTexture(width = 512, height = 64): THREE.CanvasTexture {
  const { canvas, ctx } = makeCanvas(width, height);
  const img = ctx.createImageData(width, height);
  const d = img.data;
  const bg = { r: 0.05, g: 0.26, b: 0.28 };
  const bgLight = { r: 0.08, g: 0.34, b: 0.36 };
  const gold = { r: 0.98, g: 0.82, b: 0.3 };
  const white = { r: 0.95, g: 0.97, b: 0.96 };

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      if (y < 4 || y >= height - 4) {
        px(d, width, height, x, y, gold.r, gold.g, gold.b, 1);
        continue;
      }
      const sheen = (x + y * 2) % 96 < 16;
      let c = sheen ? bgLight : bg;

      const lx = (x - width * 0.16) / 18;
      const rx = (x - width * 0.84) / 18;
      const cy = (y - height * 0.5) / 18;
      const dl = Math.sqrt(lx * lx + cy * cy);
      const dr = Math.sqrt(rx * rx + cy * cy);
      if (Math.abs(dl - 0.82) < 0.18 || Math.abs(dr - 0.82) < 0.18) {
        c = gold;
      } else if (x > width * 0.3 && x < width * 0.7 && y > 22 && y < 42) {
        const bar = (x - Math.floor(width * 0.3)) % 22;
        if (bar < 14 && Math.abs(y - 32) < (x < width * 0.5 ? 8 : 5)) c = white;
      }
      px(d, width, height, x, y, c.r, c.g, c.b, 1);
    }
  }
  ctx.putImageData(img, 0, 0);
  return finalizeTexture(canvas, false, true);
}

let cachedSoftParticleTex: THREE.CanvasTexture | null = null;
let cachedSoftSkidTex: THREE.CanvasTexture | null = null;

export function createSoftParticleTexture(size = 64): THREE.CanvasTexture {
  if (cachedSoftParticleTex) return cachedSoftParticleTex;
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const half = (size - 1) * 0.5;
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const dx = (x - half) / half;
      const dy = (y - half) / half;
      const r2 = dx * dx + dy * dy;
      let a = clamp01(1 - r2);
      a = a * a;
      px(d, size, size, x, y, 1, 1, 1, a);
    }
  }
  ctx.putImageData(img, 0, 0);
  cachedSoftParticleTex = finalizeTexture(canvas, false, true);
  return cachedSoftParticleTex;
}

export function createSoftSkidTexture(width = 32, height = 64): THREE.CanvasTexture {
  if (cachedSoftSkidTex) return cachedSoftSkidTex;
  const { canvas, ctx } = makeCanvas(width, height);
  const img = ctx.createImageData(width, height);
  const d = img.data;
  for (let y = 0; y < height; y++) {
    const v = y / (height - 1);
    const vyFade = Math.sin(v * Math.PI);
    for (let x = 0; x < width; x++) {
      const u = x / (width - 1);
      const edge = Math.sin(u * Math.PI);
      const streak = 0.72 + 0.28 * perlinNoise(u * 6 + 1.2, v * 3 + 0.5);
      const a = clamp01(vyFade * edge * edge * streak);
      px(d, width, height, x, y, 1, 1, 1, a);
    }
  }
  ctx.putImageData(img, 0, 0);
  cachedSoftSkidTex = finalizeTexture(canvas, false, true);
  return cachedSoftSkidTex;
}

export function createTitleEmblemDataUrl(size = 128): string {
  const { canvas, ctx } = makeCanvas(size, size);
  const img = ctx.createImageData(size, size);
  const d = img.data;
  const half = (size - 1) * 0.5;
  const ballTop = { r: 0.98, g: 1.0, b: 0.34 };
  const ballBot = { r: 0.76, g: 0.88, b: 0.12 };
  const seamCol = { r: 0.98, g: 0.99, b: 0.96 };
  const ringGold = { r: 1.0, g: 0.84, b: 0.24 };
  const darkRim = { r: 0.06, g: 0.16, b: 0.18 };

  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const nx = (x - half) / half;
      const ny = (y - half) / half;
      const r = Math.sqrt(nx * nx + ny * ny);
      let outR = 0;
      let outG = 0;
      let outB = 0;
      let outA = 0;

      const arcAngle = (Math.atan2(ny, nx) * 180) / Math.PI;
      const ringMask = clamp01(1 - Math.abs(r - 0.91) / 0.06);
      if (
        ringMask > 0 &&
        ((arcAngle > -35 && arcAngle < 145) || arcAngle < -125 || arcAngle > 165)
      ) {
        outR = ringGold.r;
        outG = ringGold.g;
        outB = ringGold.b;
        outA = ringMask * 0.92;
      }

      if (r < 0.78) {
        const rimAlpha = clamp01((0.78 - r) / 0.04) * 0.85;
        outR = lerp(outR, darkRim.r, rimAlpha);
        outG = lerp(outG, darkRim.g, rimAlpha);
        outB = lerp(outB, darkRim.b, rimAlpha);
        outA = Math.max(outA, rimAlpha);
      }

      if (r < 0.71) {
        const bAlpha = clamp01((0.71 - r) / 0.03);
        const sheen = clamp01(
          1 - Math.sqrt((nx + 0.24) ** 2 + (ny - 0.26) ** 2) * 1.15
        );
        const mix = clamp01(0.35 + ny * 0.45 + sheen * 0.55);
        let br = lerp(ballBot.r, ballTop.r, mix);
        let bg = lerp(ballBot.g, ballTop.g, mix);
        let bb = lerp(ballBot.b, ballTop.b, mix);
        br = lerp(br, 1, sheen * sheen * 0.35);
        bg = lerp(bg, 1, sheen * sheen * 0.35);
        bb = lerp(bb, 1, sheen * sheen * 0.35);

        const dSeamL = Math.abs(Math.sqrt((nx + 0.88) ** 2 + ny * ny) - 0.62);
        const dSeamR = Math.abs(Math.sqrt((nx - 0.88) ** 2 + ny * ny) - 0.62);
        const seam = clamp01(1 - Math.min(dSeamL, dSeamR) / 0.065) * 0.92;
        br = lerp(br, seamCol.r, seam);
        bg = lerp(bg, seamCol.g, seam);
        bb = lerp(bb, seamCol.b, seam);

        const shadow = clamp01((nx - ny) * 0.28);
        const sMul = 1 - shadow * 0.22;
        br *= sMul;
        bg *= sMul;
        bb *= sMul;

        outR = lerp(outR, br, bAlpha);
        outG = lerp(outG, bg, bAlpha);
        outB = lerp(outB, bb, bAlpha);
        outA = lerp(outA, 1, bAlpha);
      }

      px(d, size, size, x, y, outR, outG, outB, outA);
    }
  }
  ctx.putImageData(img, 0, 0);
  return canvas.toDataURL('image/png');
}
