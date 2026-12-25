import * as THREE from 'three';

export interface AnimatedBackdropPart {
  mesh: THREE.Mesh;
  update(timeSec: number): void;
}

/**
 * Shared sun direction pointing slightly east-of-center above the northern ocean bay saddle
 * (in Three.js world space where Z_three = -z_unity).
 */
export const SUN_DIR_THREE = new THREE.Vector3(7.5, 11.2, -96.0).normalize();

/**
 * 360-degree atmospheric sunset sky dome with smooth Rayleigh vertical gradient,
 * Mie sun glow halo, soft sun disc, and gently drifting pink-gold cloud wisps.
 */
export function createSunsetSkyDome(): AnimatedBackdropPart {
  const geo = new THREE.SphereGeometry(235, 48, 32);

  const uniforms = {
    uTime: { value: 0 },
    uSunDir: { value: SUN_DIR_THREE.clone() }
  };

  const mat = new THREE.ShaderMaterial({
    side: THREE.BackSide,
    depthWrite: false,
    fog: false,
    uniforms,
    vertexShader: /* glsl */ `
      varying vec3 vWorldDir;
      void main() {
        vec4 worldPos = modelMatrix * vec4(position, 1.0);
        vWorldDir = normalize(worldPos.xyz);
        gl_Position = projectionMatrix * viewMatrix * worldPos;
      }
    `,
    fragmentShader: /* glsl */ `
      uniform float uTime;
      uniform vec3 uSunDir;
      varying vec3 vWorldDir;

      float hash21(vec2 p) {
        p = fract(p * vec2(123.34, 456.21));
        p += dot(p, p + 45.32);
        return fract(p.x * p.y);
      }

      float noise2(vec2 p) {
        vec2 i = floor(p);
        vec2 f = fract(p);
        f = f * f * (3.0 - 2.0 * f);
        float a = hash21(i);
        float b = hash21(i + vec2(1.0, 0.0));
        float c = hash21(i + vec2(0.0, 1.0));
        float d = hash21(i + vec2(1.0, 1.0));
        return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
      }

      float fbm(vec2 p) {
        float v = 0.0;
        float a = 0.5;
        mat2 rot = mat2(0.8, 0.6, -0.6, 0.8);
        for (int i = 0; i < 3; i++) {
          v += a * noise2(p);
          p = rot * p * 2.05 + vec2(1.7, 9.2);
          a *= 0.5;
        }
        return v;
      }

      void main() {
        vec3 d = normalize(vWorldDir);
        float h = clamp(d.y, -0.2, 1.0);
        float hPos = max(h, 0.0);

        // Rayleigh vertical sunset gradient
        vec3 cZenith  = vec3(0.141, 0.133, 0.290); // #24224a twilight indigo-violet
        vec3 cRose    = vec3(0.549, 0.263, 0.388); // #8c4363 rose-magenta
        vec3 cCoral   = vec3(0.949, 0.490, 0.322); // #f27d52 warm coral-apricot
        vec3 cHorizon = vec3(1.000, 0.824, 0.502); // #ffd280 golden peach

        vec3 sky = mix(cHorizon, cCoral, smoothstep(0.0, 0.14, hPos));
        sky = mix(sky, cRose, smoothstep(0.12, 0.38, hPos));
        sky = mix(sky, cZenith, smoothstep(0.32, 0.82, hPos));

        // Warm opposite horizon reflection slightly softer below 0
        sky = mix(sky, vec3(0.910, 0.580, 0.431), smoothstep(0.0, -0.14, h) * 0.55);

        // Mie forward scattering + soft multi-layered sunset sun
        float sunDot = max(dot(d, normalize(uSunDir)), 0.0);
        float wideGlow = pow(sunDot, 5.0) * 0.42;
        float midHalo  = pow(sunDot, 28.0) * 0.55;
        float innerHalo = pow(sunDot, 160.0) * 0.85;
        float sunDisc = smoothstep(0.9962, 0.9984, sunDot);

        sky += vec3(1.0, 0.55, 0.30) * wideGlow;
        sky += vec3(1.0, 0.78, 0.45) * midHalo;
        sky += vec3(1.0, 0.92, 0.70) * innerHalo;
        sky = mix(sky, vec3(1.0, 0.98, 0.88), sunDisc);

        // Subtle drifting sunset cloud wisps (north & south skies)
        if (d.y > 0.025) {
          vec2 uv = d.xz / (d.y + 0.18);
          vec2 drift = vec2(uTime * 0.008, uTime * 0.003);
          float n = fbm(uv * 0.85 + drift);
          float detail = fbm(uv * 2.1 - drift * 0.6 + vec2(3.1, 1.4));
          float cloudMask = smoothstep(0.49, 0.76, n * 0.78 + detail * 0.22);
          float bandMask = smoothstep(0.025, 0.12, d.y) * smoothstep(0.72, 0.18, d.y);
          float alpha = cloudMask * bandMask * 0.52;

          vec3 cloudShadow = vec3(0.56, 0.30, 0.44);
          vec3 cloudLit = mix(vec3(1.0, 0.76, 0.56), vec3(1.0, 0.93, 0.72), pow(sunDot, 2.0));
          float rim = smoothstep(0.48, 0.70, detail) * 0.55 + pow(sunDot, 3.0) * 0.45;
          vec3 cloudColor = mix(cloudShadow, cloudLit, clamp(rim, 0.0, 1.0));
          sky = mix(sky, cloudColor, alpha);
        }

        // Gentle warm horizon mist band
        float horizonMist = exp(-abs(hPos) * 14.0) * 0.18;
        sky = mix(sky, vec3(1.0, 0.80, 0.56), horizonMist);

        gl_FragColor = vec4(sky, 1.0);
      }
    `
  });

  const mesh = new THREE.Mesh(geo, mat);
  mesh.name = 'SunsetSkyDome';
  mesh.renderOrder = -10;

  return {
    mesh,
    update(timeSec: number) {
      uniforms.uTime.value = timeSec;
    }
  };
}

/**
 * World-space procedural animated sunset ocean with depth gradient (turquoise shallows
 * -> deep Mediterranean sapphire -> sunset horizon haze), twinkling golden sun glitter path,
 * and animated white surf foam lapping seawalls & the North-West harbour pier peninsula.
 */
export function createCoastalOcean(): AnimatedBackdropPart {
  const geo = new THREE.PlaneGeometry(420, 360, 1, 1);
  geo.rotateX(-Math.PI / 2);

  const uniforms = {
    uTime: { value: 0 },
    uSunDir: { value: SUN_DIR_THREE.clone() }
  };

  const mat = new THREE.ShaderMaterial({
    fog: false,
    uniforms,
    vertexShader: /* glsl */ `
      varying vec3 vWorldPos;
      void main() {
        vec4 worldPos = modelMatrix * vec4(position, 1.0);
        vWorldPos = worldPos.xyz;
        gl_Position = projectionMatrix * viewMatrix * worldPos;
      }
    `,
    fragmentShader: /* glsl */ `
      uniform float uTime;
      uniform vec3 uSunDir;
      varying vec3 vWorldPos;

      float hash21(vec2 p) {
        p = fract(p * vec2(234.34, 435.345));
        p += dot(p, p + 34.23);
        return fract(p.x * p.y);
      }

      float vnoise(vec2 p) {
        vec2 i = floor(p);
        vec2 f = fract(p);
        f = f * f * (3.0 - 2.0 * f);
        float a = hash21(i);
        float b = hash21(i + vec2(1.0, 0.0));
        float c = hash21(i + vec2(0.0, 1.0));
        float d = hash21(i + vec2(1.0, 1.0));
        return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
      }

      // Signed distance to axis-aligned box in XZ
      float sdBox(vec2 p, vec2 c, vec2 b) {
        vec2 d = abs(p - c) - b;
        return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
      }

      void main() {
        vec2 xz = vWorldPos.xz;
        float distZ = abs(xz.y);

        // Animated multi-wave height perturbation (world-space, zero UV barcode stretching!)
        vec2 w1 = xz * 0.16 + vec2(uTime * 0.24, uTime * 0.18);
        vec2 w2 = xz * 0.31 + vec2(-uTime * 0.20, uTime * 0.26);
        vec2 w3 = xz * 0.65 + vec2(uTime * 0.38, -uTime * 0.22);

        float n1 = vnoise(w1);
        float n2 = vnoise(w2);
        float n3 = vnoise(w3);

        // Approximate surface normal from wave derivatives
        float nx = (vnoise(w1 + vec2(0.25, 0.0)) - n1) * 0.26
                 + (vnoise(w2 + vec2(0.25, 0.0)) - n2) * 0.16
                 + (vnoise(w3 + vec2(0.20, 0.0)) - n3) * 0.08;
        float nz = (vnoise(w1 + vec2(0.0, 0.25)) - n1) * 0.26
                 + (vnoise(w2 + vec2(0.0, 0.25)) - n2) * 0.16
                 + (vnoise(w3 + vec2(0.0, 0.20)) - n3) * 0.08;
        vec3 N = normalize(vec3(-nx, 1.0, -nz));

        vec3 V = normalize(cameraPosition - vWorldPos);
        vec3 L = normalize(uSunDir);
        vec3 H = normalize(L + V);

        // Distance to North/South promenade seawalls (|z| ~ 24) and West pier peninsula
        // Harbour pier in Unity: x in [-23.5, -8.5], z in [24, 46] -> Three z_three in [-46, -24]
        float dDeck = max(distZ - 24.4, 0.0);
        float dPier = sdBox(xz, vec2(-15.6, -34.5), vec2(7.6, 11.2));
        float dShore = min(dDeck, max(dPier, 0.0));

        // Coastal water depth gradient: turquoise shallows -> deep sapphire -> sunset horizon
        vec3 cShallow = vec3(0.118, 0.549, 0.561); // #1e8c8f
        vec3 cDeep    = vec3(0.102, 0.278, 0.451); // #1a4773
        vec3 cSkyRefl = vec3(0.910, 0.580, 0.431); // #e8946e warm sunset reflection

        float depthT = smoothstep(0.0, 18.0, dShore);
        vec3 col = mix(cShallow, cDeep, depthT);

        // Subtle organic swell colour shimmer
        float crest = smoothstep(0.54, 0.82, n1 * 0.55 + n2 * 0.45);
        col = mix(col, col * 1.24 + vec3(0.05, 0.09, 0.11), crest * 0.35);

        // Fresnel sky reflection
        float fresnel = pow(1.0 - max(dot(N, V), 0.0), 3.6);
        col = mix(col, mix(vec3(0.60, 0.44, 0.56), cSkyRefl, 0.72), fresnel * 0.58);

        // Crisp golden sun-glitter reflection path across the northern bay
        float specTight = pow(max(dot(N, H), 0.0), 120.0);
        float specBroad = pow(max(dot(N, H), 0.0), 16.0);
        // Add shimmering horizontal sparkle modulation toward the sun
        float glitterMask = smoothstep(0.55, 0.82, n2 * 0.5 + n3 * 0.5);
        col += vec3(1.0, 0.86, 0.52) * (specTight * 2.2 + specBroad * 0.32 * (0.4 + 0.6 * glitterMask));

        // Animated white shoreline surf foam lapping seawalls & pier edges
        float surfWave = sin(dShore * 2.5 - uTime * 2.1 + n2 * 3.8) * 0.5 + 0.5;
        float foamEdge = (1.0 - smoothstep(0.0, 1.85, dShore)) * smoothstep(0.30, 0.75, n3 * 0.6 + surfWave * 0.4);
        float foamLine = (1.0 - smoothstep(0.0, 0.55, dShore)) * 0.75;
        float foam = clamp(foamEdge * 0.65 + foamLine, 0.0, 0.88);
        col = mix(col, vec3(0.96, 0.94, 0.90), foam);

        // Blend seamlessly into sunset horizon haze
        float camDist = length(vWorldPos.xz - cameraPosition.xz);
        float horizonHaze = smoothstep(78.0, 178.0, camDist);
        col = mix(col, vec3(0.955, 0.655, 0.490), horizonHaze);

        gl_FragColor = vec4(col, 1.0);
      }
    `
  });

  const mesh = new THREE.Mesh(geo, mat);
  mesh.name = 'CoastalOceanShader';
  mesh.position.set(0, -1.25, 0);

  return {
    mesh,
    update(timeSec: number) {
      uniforms.uTime.value = timeSec;
    }
  };
}
