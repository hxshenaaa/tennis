using System;
using System.Collections.Generic;
using UnityEngine;

namespace AceRally.Visuals
{
    /// <summary>
    /// Smooth-shaded procedural mesh, texture, and 9-slice UI sprite factory.
    /// Zero external asset dependencies; safe across Unity/Tuanjie & Win64 builds.
    /// Every closed mesh enforces outward triangle winding in Unity's left-handed space.
    /// </summary>
    public static class ProceduralMeshFactory
    {
        public static Mesh CreateOvalTorusMesh(float radiusX, float radiusY, float tubeRadius, int ringSegs = 36, int tubeSegs = 12)
        {
            var verts = new List<Vector3>((ringSegs + 1) * (tubeSegs + 1));
            var norms = new List<Vector3>((ringSegs + 1) * (tubeSegs + 1));
            var uvs = new List<Vector2>((ringSegs + 1) * (tubeSegs + 1));
            var tris = new List<int>(ringSegs * tubeSegs * 6);

            for (int i = 0; i <= ringSegs; i++)
            {
                float u = i / (float)ringSegs;
                float theta = u * Mathf.PI * 2f;
                float ct = Mathf.Cos(theta);
                float st = Mathf.Sin(theta);

                Vector3 center = new Vector3(ct * radiusX, st * radiusY, 0f);
                // Normal outward in XY plane perpendicular to ellipse tangent.
                Vector3 tangent = new Vector3(-st * radiusX, ct * radiusY, 0f).normalized;
                Vector3 radialOut = Vector3.Cross(tangent, Vector3.forward).normalized;
                if (Vector3.Dot(radialOut, center) < 0f) radialOut = -radialOut;

                for (int j = 0; j <= tubeSegs; j++)
                {
                    float v = j / (float)tubeSegs;
                    float phi = v * Mathf.PI * 2f;
                    Vector3 n = (radialOut * Mathf.Cos(phi) + Vector3.forward * Mathf.Sin(phi)).normalized;
                    verts.Add(center + n * tubeRadius);
                    norms.Add(n);
                    uvs.Add(new Vector2(u, v));
                }
            }

            int stride = tubeSegs + 1;
            for (int i = 0; i < ringSegs; i++)
            {
                for (int j = 0; j < tubeSegs; j++)
                {
                    int a = i * stride + j;
                    int b = (i + 1) * stride + j;
                    int c = (i + 1) * stride + (j + 1);
                    int d = i * stride + (j + 1);
                    Vector3 avgN = (norms[a] + norms[b] + norms[c] + norms[d]).normalized;
                    AddOutwardQuad(tris, verts, a, b, c, d, avgN);
                }
            }

            var mesh = new Mesh { name = "OvalTorus" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateOvalDiscMesh(float radiusX, float radiusY, int segs = 32)
        {
            // Double-sided elliptical UV-mapped disc for transparent tennis strings.
            var verts = new List<Vector3>((segs + 1) * 2);
            var norms = new List<Vector3>((segs + 1) * 2);
            var uvs = new List<Vector2>((segs + 1) * 2);
            var tris = new List<int>(segs * 6);

            // Front face (+Z)
            verts.Add(Vector3.zero);
            norms.Add(Vector3.forward);
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float cx = Mathf.Cos(a);
                float sy = Mathf.Sin(a);
                verts.Add(new Vector3(cx * radiusX, sy * radiusY, 0f));
                norms.Add(Vector3.forward);
                uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + sy * 0.5f));
            }
            for (int i = 0; i < segs; i++)
            {
                int i1 = 1 + i;
                int i2 = 1 + ((i + 1) % segs);
                AddOutwardTri(tris, verts, 0, i1, i2, Vector3.forward);
            }

            // Back face (-Z)
            int backStart = verts.Count;
            verts.Add(Vector3.zero);
            norms.Add(Vector3.back);
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float cx = Mathf.Cos(a);
                float sy = Mathf.Sin(a);
                verts.Add(new Vector3(cx * radiusX, sy * radiusY, 0f));
                norms.Add(Vector3.back);
                uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + sy * 0.5f));
            }
            for (int i = 0; i < segs; i++)
            {
                int i1 = backStart + 1 + i;
                int i2 = backStart + 1 + ((i + 1) % segs);
                AddOutwardTri(tris, verts, backStart, i1, i2, Vector3.back);
            }

            var mesh = new Mesh { name = "OvalDiscDoubleSided" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateLatheMesh(Vector2[] profileRadiusY, int radialSegs = 20, bool capBottom = true, bool capTop = true, float pleatedAmp = 0f, int pleatCount = 12)
        {
            int rows = profileRadiusY.Length;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int stride = radialSegs + 1;

            for (int r = 0; r < rows; r++)
            {
                float v = rows > 1 ? r / (float)(rows - 1) : 0f;
                float baseRadius = profileRadiusY[r].x;
                float y = profileRadiusY[r].y;
                float pleatFactor = pleatedAmp * (1f - v * 0.85f); // Stronger pleats near skirt hem.

                for (int s = 0; s <= radialSegs; s++)
                {
                    float u = s / (float)radialSegs;
                    float ang = u * Mathf.PI * 2f;
                    float rad = baseRadius + (pleatFactor > 0f ? Mathf.Sin(ang * pleatCount) * pleatFactor : 0f);
                    verts.Add(new Vector3(Mathf.Cos(ang) * rad, y, Mathf.Sin(ang) * rad));
                    uvs.Add(new Vector2(u, v));
                }
            }

            for (int r = 0; r < rows - 1; r++)
            {
                for (int s = 0; s < radialSegs; s++)
                {
                    int a = r * stride + s;
                    int b = (r + 1) * stride + s;
                    int c = (r + 1) * stride + s + 1;
                    int d = r * stride + s + 1;
                    Vector3 center = (verts[a] + verts[b] + verts[c] + verts[d]) * 0.25f;
                    Vector3 outward = new Vector3(center.x, 0f, center.z);
                    if (outward.sqrMagnitude < 1e-6f) outward = Vector3.forward;
                    AddOutwardQuad(tris, verts, a, b, c, d, outward.normalized);
                }
            }

            if (capBottom && profileRadiusY[0].x > 0.001f)
            {
                int centerIdx = verts.Count;
                verts.Add(new Vector3(0f, profileRadiusY[0].y, 0f));
                uvs.Add(new Vector2(0.5f, 0f));
                for (int s = 0; s < radialSegs; s++)
                {
                    AddOutwardTri(tris, verts, centerIdx, s, s + 1, Vector3.down);
                }
            }

            if (capTop && profileRadiusY[rows - 1].x > 0.001f)
            {
                int topRow = (rows - 1) * stride;
                int centerIdx = verts.Count;
                verts.Add(new Vector3(0f, profileRadiusY[rows - 1].y, 0f));
                uvs.Add(new Vector2(0.5f, 1f));
                for (int s = 0; s < radialSegs; s++)
                {
                    AddOutwardTri(tris, verts, centerIdx, topRow + s, topRow + s + 1, Vector3.up);
                }
            }

            var mesh = new Mesh { name = "LatheMesh" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateCurvedBrimMesh(float width = 0.34f, float length = 0.24f, float curveDrop = 0.045f, int segX = 12, int segZ = 6)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();

            float thickness = 0.018f;
            int topStart = 0;
            for (int z = 0; z <= segZ; z++)
            {
                float vz = z / (float)segZ;
                float taper = Mathf.Sqrt(Mathf.Clamp01(1f - vz * vz * 0.55f));
                for (int x = 0; x <= segX; x++)
                {
                    float ux = (x / (float)segX) * 2f - 1f;
                    float px = ux * (width * 0.5f) * taper;
                    float pz = vz * length;
                    float py = -ux * ux * curveDrop - vz * 0.025f;
                    verts.Add(new Vector3(px, py + thickness * 0.5f, pz));
                }
            }
            int botStart = verts.Count;
            for (int i = 0; i < botStart; i++)
            {
                verts.Add(verts[i] - new Vector3(0f, thickness, 0f));
            }

            int stride = segX + 1;
            for (int z = 0; z < segZ; z++)
            {
                for (int x = 0; x < segX; x++)
                {
                    int a = topStart + z * stride + x;
                    int b = topStart + (z + 1) * stride + x;
                    int c = topStart + (z + 1) * stride + x + 1;
                    int d = topStart + z * stride + x + 1;
                    AddOutwardQuad(tris, verts, a, b, c, d, Vector3.up);

                    int ba = botStart + z * stride + x;
                    int bb = botStart + (z + 1) * stride + x;
                    int bc = botStart + (z + 1) * stride + x + 1;
                    int bd = botStart + z * stride + x + 1;
                    AddOutwardQuad(tris, verts, ba, bb, bc, bd, Vector3.down);
                }
            }

            // Front edge stitch
            for (int x = 0; x < segX; x++)
            {
                int t0 = topStart + segZ * stride + x;
                int t1 = t0 + 1;
                int b0 = botStart + segZ * stride + x;
                int b1 = b0 + 1;
                AddOutwardQuad(tris, verts, t0, t1, b1, b0, Vector3.forward);
            }

            var mesh = new Mesh { name = "CurvedBrim" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateRoundedShoeMesh()
        {
            // Sculpted rounded sneaker oriented forward along +Z, resting with sole at y = 0.
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int segsZ = 8;
            int ringSegs = 12;
            float len = 0.30f;

            for (int iz = 0; iz <= segsZ; iz++)
            {
                float t = iz / (float)segsZ;
                float z = Mathf.Lerp(-0.08f, len - 0.08f, t);
                float wProfile = Mathf.Sin(Mathf.Clamp01(t * 0.92f + 0.08f) * Mathf.PI) * 0.075f + 0.032f;
                if (t > 0.7f) wProfile *= Mathf.Lerp(1f, 0.55f, (t - 0.7f) / 0.3f);
                float hProfile = t < 0.45f ? 0.115f : Mathf.Lerp(0.115f, 0.055f, (t - 0.45f) / 0.55f);

                for (int r = 0; r <= ringSegs; r++)
                {
                    float a = (r / (float)ringSegs) * Mathf.PI * 2f;
                    float x = Mathf.Cos(a) * wProfile;
                    float sinA = Mathf.Sin(a);
                    float y = sinA < 0f ? Mathf.Lerp(0.0f, 0.035f, 1f + sinA) : 0.035f + sinA * (hProfile - 0.035f);
                    verts.Add(new Vector3(x, y, z));
                }
            }

            int stride = ringSegs + 1;
            for (int iz = 0; iz < segsZ; iz++)
            {
                for (int r = 0; r < ringSegs; r++)
                {
                    int a = iz * stride + r;
                    int b = (iz + 1) * stride + r;
                    int c = (iz + 1) * stride + r + 1;
                    int d = iz * stride + r + 1;
                    Vector3 center = (verts[a] + verts[b] + verts[c] + verts[d]) * 0.25f;
                    Vector3 outward = new Vector3(center.x, center.y - 0.055f, 0f).normalized;
                    AddOutwardQuad(tris, verts, a, b, c, d, outward);
                }
            }

            // Heel cap
            int heelC = verts.Count;
            verts.Add(new Vector3(0f, 0.055f, -0.085f));
            for (int r = 0; r < ringSegs; r++) AddOutwardTri(tris, verts, heelC, r, r + 1, Vector3.back);

            // Toe cap
            int toeRow = segsZ * stride;
            int toeC = verts.Count;
            verts.Add(new Vector3(0f, 0.042f, len - 0.072f));
            for (int r = 0; r < ringSegs; r++) AddOutwardTri(tris, verts, toeC, toeRow + r, toeRow + r + 1, Vector3.forward);

            var mesh = new Mesh { name = "RoundedShoe" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateCurvedCylinderMesh(Vector3[] spine, float[] radii, int radialSegs = 10)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int stride = radialSegs + 1;

            for (int i = 0; i < spine.Length; i++)
            {
                Vector3 fwd;
                if (i == 0) fwd = (spine[1] - spine[0]).normalized;
                else if (i == spine.Length - 1) fwd = (spine[i] - spine[i - 1]).normalized;
                else fwd = (spine[i + 1] - spine[i - 1]).normalized;

                Vector3 refUp = Mathf.Abs(Vector3.Dot(fwd, Vector3.right)) > 0.9f ? Vector3.forward : Vector3.right;
                Vector3 side = Vector3.Cross(fwd, refUp).normalized;
                Vector3 binorm = Vector3.Cross(side, fwd).normalized;

                float v = i / (float)(spine.Length - 1);
                for (int s = 0; s <= radialSegs; s++)
                {
                    float u = s / (float)radialSegs;
                    float ang = u * Mathf.PI * 2f;
                    Vector3 dir = side * Mathf.Cos(ang) + binorm * Mathf.Sin(ang);
                    verts.Add(spine[i] + dir * radii[i]);
                    uvs.Add(new Vector2(u, v));
                }
            }

            for (int i = 0; i < spine.Length - 1; i++)
            {
                for (int s = 0; s < radialSegs; s++)
                {
                    int a = i * stride + s;
                    int b = (i + 1) * stride + s;
                    int c = (i + 1) * stride + s + 1;
                    int d = i * stride + s + 1;
                    Vector3 cMid = (spine[i] + spine[i + 1]) * 0.5f;
                    Vector3 vMid = (verts[a] + verts[b] + verts[c] + verts[d]) * 0.25f;
                    AddOutwardQuad(tris, verts, a, b, c, d, (vMid - cMid).normalized);
                }
            }

            var mesh = new Mesh { name = "CurvedCylinder" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---- Procedural High-Res Textures & Sprites ----

        public static Texture2D CreateStringGridTexture(int size, Color stringColor, Color stencilColor)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float mainStep = size / 14f;
            float crossStep = size / 16f;
            Color clear = new Color(0f, 0f, 0f, 0f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(((x + mainStep * 0.5f) % mainStep) - mainStep * 0.5f);
                    float dy = Mathf.Abs(((y + crossStep * 0.5f) % crossStep) - crossStep * 0.5f);
                    bool isStr = dx < 1.35f || dy < 1.35f;

                    if (!isStr)
                    {
                        tex.SetPixel(x, y, clear);
                        continue;
                    }

                    // Painted central stencil emblem (circle + diagonal V)
                    float nx = (x / (float)size) * 2f - 1f;
                    float ny = (y / (float)size) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    bool inStencil = Mathf.Abs(dist - 0.34f) < 0.08f || (Mathf.Abs(nx) < 0.22f && Mathf.Abs(ny + Mathf.Abs(nx) * 0.8f - 0.05f) < 0.09f);
                    tex.SetPixel(x, y, inStencil ? stencilColor : stringColor);
                }
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateGripTexture(int size, Color baseColor, Color wrapLineColor)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int band = (x + y * 2) % 24;
                    tex.SetPixel(x, y, band < 3 ? wrapLineColor : baseColor);
                }
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateJerseyTexture(Color primary, Color trim, Color accent)
        {
            const int w = 128;
            const int h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = y / (float)h;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x / (float)w) * 2f - 1f; // wraps around torso
                    Color col = primary;
                    // Collar trim
                    if (ny > 0.86f) col = trim;
                    // Crisp sporty waist band
                    else if (ny < 0.12f) col = trim;
                    // V-chevron back/front stripe
                    float chev = Mathf.Abs((ny - 0.42f) - Mathf.Abs(Mathf.Abs(nx) - 0.5f) * 0.55f);
                    if (chev < 0.06f && ny > 0.35f && ny < 0.72f) col = trim;
                    else if (Mathf.Abs(chev - 0.07f) < 0.025f && ny > 0.35f && ny < 0.72f) col = accent;
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return tex;
        }

        public static void CreateRealisticClayPBR(out Texture2D albedo, out Texture2D normalMap, int albedoSize = 1024, int normalSize = 512)
        {
            albedo = new Texture2D(albedoSize, albedoSize, TextureFormat.RGBA32, true, false)
            {
                name = "RealisticClayAlbedo",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };

            normalMap = new Texture2D(normalSize, normalSize, TextureFormat.RGBA32, true, true)
            {
                name = "RealisticClayNormal",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };

            // Authentic Roland-Garros earthy crushed-brick terracotta tones.
            Color baseClay = new Color(0.71f, 0.31f, 0.17f, 1f);
            Color deepClay = new Color(0.55f, 0.23f, 0.12f, 1f);
            Color dustyOchre = new Color(0.84f, 0.45f, 0.27f, 1f);
            Color darkFleck = new Color(0.42f, 0.17f, 0.09f, 1f);
            Color quartzFleck = new Color(0.90f, 0.62f, 0.42f, 1f);

            var albedoPx = new Color[albedoSize * albedoSize];
            uint rngState = 20261224u;
            for (int y = 0; y < albedoSize; y++)
            {
                float v = y / (float)(albedoSize - 1); // South (0) -> North (1)
                // Edge darkening along back baselines & subtle damp shade right beneath the net.
                float distNet = Mathf.Abs(v - 0.50f);
                float netShade = Mathf.Exp(-distNet * distNet * 95f) * 0.14f;
                float edgeV = Mathf.SmoothStep(0.0f, 0.09f, v) * Mathf.SmoothStep(0.0f, 0.09f, 1f - v);

                // Baseline heavy play wear bands (South ~0.13, North ~0.87).
                float wearS = Mathf.Exp(-Mathf.Pow((v - 0.125f) / 0.075f, 2f));
                float wearN = Mathf.Exp(-Mathf.Pow((v - 0.875f) / 0.075f, 2f));
                float wearT = Mathf.Exp(-Mathf.Pow((v - 0.29f) / 0.055f, 2f)) + Mathf.Exp(-Mathf.Pow((v - 0.71f) / 0.055f, 2f));

                for (int x = 0; x < albedoSize; x++)
                {
                    float u = x / (float)(albedoSize - 1); // West (0) -> East (1)
                    float edgeU = Mathf.SmoothStep(0.0f, 0.10f, u) * Mathf.SmoothStep(0.0f, 0.10f, 1f - u);
                    float apronFactor = 1f - edgeU * edgeV;

                    // Subtle drag-mat broom lanes running lengthwise (~16 passes).
                    float broomWave = Mathf.Sin(u * Mathf.PI * 16f) * 0.032f;
                    float fineBrush = (Mathf.PerlinNoise(u * 42f, v * 180f) - 0.5f) * 0.055f;

                    // Macro organic moisture/compaction variation.
                    float macro = (Mathf.PerlinNoise(u * 4.5f + 2.1f, v * 6.5f + 0.7f) - 0.5f) * 0.11f;
                    float midNoise = (Mathf.PerlinNoise(u * 16f + 7.3f, v * 22f + 4.1f) - 0.5f) * 0.07f;

                    // Dusty worn player zones around baselines & service-box T.
                    float centerMaskU = Mathf.Exp(-Mathf.Pow((u - 0.5f) / 0.28f, 2f));
                    float serveStanceU = Mathf.Exp(-Mathf.Pow((u - 0.36f) / 0.08f, 2f)) + Mathf.Exp(-Mathf.Pow((u - 0.64f) / 0.08f, 2f));
                    float scuff = Mathf.PerlinNoise(u * 28f + 1.4f, v * 34f + 9.2f);
                    float wearAmt = Mathf.Clamp01((wearS + wearN) * (centerMaskU * 0.75f + serveStanceU * 0.45f) + wearT * centerMaskU * 0.32f);
                    wearAmt *= Mathf.SmoothStep(0.28f, 0.78f, scuff);

                    // Occasional slide skid streaks near baselines.
                    float skidNoise = Mathf.PerlinNoise(u * 38f, v * 12f + 3.7f);
                    float skid = (wearS + wearN) > 0.35f && skidNoise > 0.74f ? (skidNoise - 0.74f) * 1.4f : 0f;

                    Color c = Color.Lerp(baseClay, deepClay, Mathf.Clamp01(apronFactor * 0.42f + netShade - macro * 0.6f));
                    c = Color.Lerp(c, dustyOchre, Mathf.Clamp01(wearAmt * 0.58f + skid * 0.45f + Mathf.Max(0f, broomWave + macro * 0.5f)));
                    c.r += fineBrush + midNoise * 0.5f;
                    c.g += (fineBrush + midNoise * 0.5f) * 0.55f;
                    c.b += (fineBrush + midNoise * 0.5f) * 0.35f;

                    // Crushed-brick micro grit flecks (fast deterministic xorshift).
                    rngState ^= rngState << 13; rngState ^= rngState >> 17; rngState ^= rngState << 5;
                    float rn = (rngState & 0xFFFF) / 65535f;
                    if (rn < 0.045f) c = Color.Lerp(c, darkFleck, 0.45f);
                    else if (rn > 0.965f) c = Color.Lerp(c, quartzFleck, 0.38f);
                    else c *= (0.96f + rn * 0.08f);

                    c.a = 1f;
                    albedoPx[y * albedoSize + x] = c;
                }
            }
            albedo.SetPixels(albedoPx);
            albedo.Apply(true, false);

            // Height field -> Sobel tangent-space normal map (linear, A = 1.0f for D3D11 RG/AG compatibility).
            var height = new float[normalSize * normalSize];
            uint nRng = 88172645u;
            for (int y = 0; y < normalSize; y++)
            {
                float v = y / (float)(normalSize - 1);
                for (int x = 0; x < normalSize; x++)
                {
                    float u = x / (float)(normalSize - 1);
                    nRng ^= nRng << 13; nRng ^= nRng >> 17; nRng ^= nRng << 5;
                    float micro = ((nRng & 0xFFFF) / 65535f - 0.5f) * 0.42f;
                    float brush = Mathf.Sin(u * Mathf.PI * 16f) * 0.09f + (Mathf.PerlinNoise(u * 40f, v * 150f) - 0.5f) * 0.25f;
                    float grit = (Mathf.PerlinNoise(u * 90f, v * 90f) - 0.5f) * 0.32f;
                    height[y * normalSize + x] = micro + brush + grit;
                }
            }

            var normPx = new Color[normalSize * normalSize];
            const float strength = 1.35f;
            for (int y = 0; y < normalSize; y++)
            {
                int ym = Mathf.Max(0, y - 1);
                int yp = Mathf.Min(normalSize - 1, y + 1);
                for (int x = 0; x < normalSize; x++)
                {
                    int xm = Mathf.Max(0, x - 1);
                    int xp = Mathf.Min(normalSize - 1, x + 1);

                    float hL = height[y * normalSize + xm];
                    float hR = height[y * normalSize + xp];
                    float hD = height[ym * normalSize + x];
                    float hU = height[yp * normalSize + x];

                    float dx = (hR - hL) * strength;
                    float dy = (hU - hD) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1.0f).normalized;
                    // Strictly A = 1.0f so UnpackNormalmapRGorAG decodes accurately without skew.
                    normPx[y * normalSize + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, 1.0f, 1.0f);
                }
            }
            normalMap.SetPixels(normPx);
            normalMap.Apply(true, false);
        }

        public static Texture2D CreateDustyLineTexture(int size = 128)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            Color chalk = new Color(0.95f, 0.93f, 0.89f, 1f);
            Color dust = new Color(0.76f, 0.39f, 0.23f, 1f);
            var px = new Color[size * size];
            var rng = new System.Random(551);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    float edge = Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.16f);
                    float speck = (float)rng.NextDouble();
                    float dustAmt = (1f - edge) * 0.45f + (speck > 0.92f ? 0.28f : speck * 0.08f);
                    px[y * size + x] = Color.Lerp(chalk, dust, Mathf.Clamp01(dustAmt));
                }
            }
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        public static Texture2D CreateStripedCanopyTexture(int width = 256, int height = 64)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            Color cream = new Color(0.91f, 0.85f, 0.75f, 1f);
            Color teal = new Color(0.16f, 0.42f, 0.43f, 1f);
            Color trim = new Color(0.84f, 0.68f, 0.36f, 1f);
            var px = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                bool edgeTrim = y < 5 || y >= height - 5;
                for (int x = 0; x < width; x++)
                {
                    if (edgeTrim) { px[y * width + x] = trim; continue; }
                    bool isStripe = (x / 32) % 2 == 0;
                    px[y * width + x] = isStripe ? cream : teal;
                }
            }
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        public static Texture2D CreateClayCourtTexture(int size = 512)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            var rng = new System.Random(2026);
            for (int y = 0; y < size; y++)
            {
                float brush = Mathf.Sin(y * 0.18f) * 0.025f + Mathf.Sin(y * 0.043f) * 0.02f;
                for (int x = 0; x < size; x++)
                {
                    float grain = ((float)rng.NextDouble() - 0.5f) * 0.07f;
                    float wave = Mathf.PerlinNoise(x * 0.025f, y * 0.025f) * 0.08f - 0.04f;
                    float shade = 1.0f + brush + grain + wave;
                    tex.SetPixel(x, y, new Color(
                        Mathf.Clamp01(0.84f * shade),
                        Mathf.Clamp01(0.41f * shade),
                        Mathf.Clamp01(0.24f * shade),
                        1f));
                }
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateSunsetSkyTexture(int width = 512, int height = 256)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            Color cTop = new Color(0.32f, 0.24f, 0.48f);      // Twilight lavender
            Color cMidHigh = new Color(0.76f, 0.42f, 0.52f);  // Coral rose
            Color cMidLow = new Color(0.98f, 0.62f, 0.42f);   // Sunset peach
            Color cHorizon = new Color(1.00f, 0.87f, 0.56f);  // Golden glow

            for (int y = 0; y < height; y++)
            {
                float t = y / (float)(height - 1);
                Color grad;
                if (t < 0.30f) grad = Color.Lerp(cHorizon, cMidLow, t / 0.30f);
                else if (t < 0.65f) grad = Color.Lerp(cMidLow, cMidHigh, (t - 0.30f) / 0.35f);
                else grad = Color.Lerp(cMidHigh, cTop, (t - 0.65f) / 0.35f);

                for (int x = 0; x < width; x++)
                {
                    float u = x / (float)(width - 1);
                    // Stylized layered pink-gold clouds
                    float n1 = Mathf.PerlinNoise(u * 6.5f + 1.2f, t * 8.0f + 0.4f);
                    float n2 = Mathf.PerlinNoise(u * 13f + 4.1f, t * 14f + 2.3f);
                    float cloudMask = Mathf.Clamp01((n1 * 0.7f + n2 * 0.3f - 0.56f) * 5.0f);
                    float bandFade = Mathf.Sin(Mathf.Clamp01((t - 0.14f) / 0.68f) * Mathf.PI);
                    Color cloudCol = Color.Lerp(new Color(1f, 0.88f, 0.72f), new Color(1f, 0.68f, 0.68f), t);
                    tex.SetPixel(x, y, Color.Lerp(grad, cloudCol, cloudMask * bandFade * 0.62f));
                }
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateOceanSunsetTexture(int size = 256)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            Color deepSea = new Color(0.14f, 0.36f, 0.56f);
            Color warmSea = new Color(0.32f, 0.46f, 0.64f);
            Color glitter = new Color(1.0f, 0.86f, 0.52f);

            for (int y = 0; y < size; y++)
            {
                float ty = y / (float)(size - 1);
                Color baseC = Color.Lerp(deepSea, warmSea, ty);
                for (int x = 0; x < size; x++)
                {
                    float tx = x / (float)(size - 1);
                    float ripple = Mathf.Sin(ty * 90f + Mathf.PerlinNoise(tx * 12f, ty * 12f) * 4f);
                    float sunDist = Mathf.Abs(tx - 0.52f);
                    float sunColMask = Mathf.Exp(-sunDist * sunDist * 65f) * Mathf.SmoothStep(0.05f, 0.95f, ty);
                    float sparkle = ripple > 0.35f ? (ripple - 0.35f) * 1.6f : 0f;
                    Color c = Color.Lerp(baseC, new Color(0.45f, 0.62f, 0.78f), sparkle * 0.22f);
                    c = Color.Lerp(c, glitter, sunColMask * (0.35f + sparkle * 0.65f));
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateWallBannerTexture(int width = 512, int height = 64)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color bg = new Color(0.05f, 0.26f, 0.28f, 1f);
            Color bgLight = new Color(0.08f, 0.34f, 0.36f, 1f);
            Color gold = new Color(0.98f, 0.82f, 0.30f, 1f);
            Color white = new Color(0.95f, 0.97f, 0.96f, 1f);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool border = y < 4 || y >= height - 4;
                    if (border) { tex.SetPixel(x, y, gold); continue; }

                    // Subtle diagonal sport sheen
                    bool sheen = ((x + y * 2) % 96) < 16;
                    Color c = sheen ? bgLight : bg;

                    // Crisp tennis-ball emblems on left & right thirds
                    float lx = (x - width * 0.16f) / 18f;
                    float rx = (x - width * 0.84f) / 18f;
                    float cy = (y - height * 0.5f) / 18f;
                    float dl = Mathf.Sqrt(lx * lx + cy * cy);
                    float dr = Mathf.Sqrt(rx * rx + cy * cy);
                    if (Mathf.Abs(dl - 0.82f) < 0.18f || Mathf.Abs(dr - 0.82f) < 0.18f)
                    {
                        c = gold;
                    }
                    else if (x > width * 0.30f && x < width * 0.70f && y > 22 && y < 42)
                    {
                        // Minimal sporty segmented speed bars
                        int bar = (x - (int)(width * 0.30f)) % 22;
                        if (bar < 14 && Mathf.Abs(y - 32) < (x < width * 0.5f ? 8 : 5)) c = white;
                    }

                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        public static Sprite CreateRoundedRectSprite(int size = 64, int radius = 14)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(radius - x, x - (size - 1 - radius)));
                    float dy = Mathf.Max(0f, Mathf.Max(radius - y, y - (size - 1 - radius)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius + 0.5f - dist);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            return Sprite.Create(
                tex,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
        }

        private static Texture2D _cachedSoftParticleTex;
        private static Texture2D _cachedSoftSkidTex;

        public static Texture2D CreateSoftParticleTexture(int size = 64)
        {
            if (_cachedSoftParticleTex != null) return _cachedSoftParticleTex;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r2 = dx * dx + dy * dy;
                    float a = Mathf.Clamp01(1f - r2);
                    a = a * a;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _cachedSoftParticleTex = tex;
            return tex;
        }

        public static Texture2D CreateSoftSkidTexture(int width = 32, int height = 64)
        {
            if (_cachedSoftSkidTex != null) return _cachedSoftSkidTex;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < height; y++)
            {
                float v = y / (float)(height - 1);
                float vyFade = Mathf.Sin(v * Mathf.PI);
                for (int x = 0; x < width; x++)
                {
                    float u = x / (float)(width - 1);
                    float edge = Mathf.Sin(u * Mathf.PI);
                    float streak = 0.72f + 0.28f * Mathf.PerlinNoise(u * 6f + 1.2f, v * 3f + 0.5f);
                    float a = Mathf.Clamp01(vyFade * edge * edge * streak);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _cachedSoftSkidTex = tex;
            return tex;
        }

        public static Texture2D CreateLinearGradientTexture(int height, Color topColor, Color bottomColor)
        {
            height = Mathf.Max(2, height);
            var tex = new Texture2D(2, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < height; y++)
            {
                float t = y / (float)(height - 1);
                Color c = Color.Lerp(bottomColor, topColor, t);
                tex.SetPixel(0, y, c);
                tex.SetPixel(1, y, c);
            }
            tex.Apply();
            return tex;
        }

        public static Texture2D CreateTitleEmblemTexture(int size = 128)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            Color ballTop = new Color(0.98f, 1.0f, 0.34f, 1f);
            Color ballBot = new Color(0.76f, 0.88f, 0.12f, 1f);
            Color seamCol = new Color(0.98f, 0.99f, 0.96f, 1f);
            Color ringGold = new Color(1.0f, 0.84f, 0.24f, 1f);
            Color darkRim = new Color(0.06f, 0.16f, 0.18f, 0.85f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    Color outCol = new Color(0f, 0f, 0f, 0f);

                    // Outer golden speed-arc ring
                    float arcAngle = Mathf.Atan2(ny, nx) * Mathf.Rad2Deg;
                    float ringMask = Mathf.Clamp01(1f - Mathf.Abs(r - 0.91f) / 0.06f);
                    if (ringMask > 0f && (arcAngle > -35f && arcAngle < 145f || arcAngle < -125f || arcAngle > 165f))
                    {
                        outCol = new Color(ringGold.r, ringGold.g, ringGold.b, ringMask * 0.92f);
                    }

                    // Crisp dark backing rim around ball
                    if (r < 0.78f)
                    {
                        float rimAlpha = Mathf.Clamp01((0.78f - r) / 0.04f);
                        outCol = Color.Lerp(outCol, darkRim, rimAlpha);
                    }

                    // Neon tennis ball core with warm sunset highlight
                    if (r < 0.71f)
                    {
                        float bAlpha = Mathf.Clamp01((0.71f - r) / 0.03f);
                        float sheen = Mathf.Clamp01(1f - Mathf.Sqrt((nx + 0.24f) * (nx + 0.24f) + (ny - 0.26f) * (ny - 0.26f)) * 1.15f);
                        Color ballCol = Color.Lerp(ballBot, ballTop, Mathf.Clamp01(0.35f + ny * 0.45f + sheen * 0.55f));
                        ballCol = Color.Lerp(ballCol, Color.white, sheen * sheen * 0.35f);

                        // Curved white tennis seams (two symmetric hyperbolic arcs)
                        float dSeamL = Mathf.Abs(Mathf.Sqrt((nx + 0.88f) * (nx + 0.88f) + ny * ny) - 0.62f);
                        float dSeamR = Mathf.Abs(Mathf.Sqrt((nx - 0.88f) * (nx - 0.88f) + ny * ny) - 0.62f);
                        float seam = Mathf.Clamp01(1f - Mathf.Min(dSeamL, dSeamR) / 0.065f);
                        ballCol = Color.Lerp(ballCol, seamCol, seam * 0.92f);

                        // Slight lower-right shading for 3D spherical volume
                        float shadow = Mathf.Clamp01((nx - ny) * 0.28f);
                        ballCol *= (1f - shadow * 0.22f);
                        ballCol.a = 1f;
                        outCol = Color.Lerp(outCol, ballCol, bAlpha);
                    }

                    tex.SetPixel(x, y, outCol);
                }
            }
            tex.Apply();
            return tex;
        }

        private static void AddOutwardQuad(List<int> tris, List<Vector3> verts, int a, int b, int c, int d, Vector3 expectedNormal)
        {
            AddOutwardTri(tris, verts, a, b, c, expectedNormal);
            AddOutwardTri(tris, verts, a, c, d, expectedNormal);
        }

        private static void AddOutwardTri(List<int> tris, List<Vector3> verts, int a, int b, int c, Vector3 expectedNormal)
        {
            Vector3 cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (Vector3.Dot(cross, expectedNormal) >= 0f)
            {
                tris.Add(a);
                tris.Add(b);
                tris.Add(c);
            }
            else
            {
                tris.Add(a);
                tris.Add(c);
                tris.Add(b);
            }
        }
    }
}
