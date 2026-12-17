using System.Collections.Generic;
using UnityEngine;

namespace LogisticCaptain.Graphics
{
    /// <summary>
    /// Builds the custom helicopter meshes at runtime: a lathed fuselage and
    /// canopy, a tapered tail boom, a swept fin and an airfoil-section rotor
    /// blade with span-wise UVs and a slight twist.
    /// </summary>
    public static class HeliMeshes
    {
        /// <summary>Surface of revolution around the Z axis (nose points +Z).</summary>
        private static Mesh Lathe(Vector2[] profile, Vector3[] centres, int segments)
        {
            // profile: (radius, z) pairs from tail to nose; centres: matching axis points.
            int rings = profile.Length;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            float vMax = Mathf.Max(0.001f, profile[rings - 1].y - profile[0].y);
            for (int r = 0; r < rings; r++)
            {
                float radius = profile[r].x;
                float z = profile[r].y;
                float v = (z - profile[0].y) / vMax;
                for (int s = 0; s <= segments; s++)
                {
                    float a = s / (float)segments * Mathf.PI * 2f;
                    verts.Add(new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, z));
                    uvs.Add(new Vector2(s / (float)segments * 4f, v * 4f)); // tile the paint skin
                }
            }
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int i0 = r * (segments + 1) + s;
                    int i1 = i0 + 1;
                    int i2 = i0 + segments + 1;
                    int i3 = i2 + 1;
                    tris.Add(i0); tris.Add(i1); tris.Add(i2); // clockwise from outside
                    tris.Add(i1); tris.Add(i3); tris.Add(i2);
                }
            }

            var mesh = new Mesh { name = "Lathe" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // Fuselage outline, (radius, z) from tail to nose.
        private static readonly Vector2[] FuselageProfile =
        {
            new Vector2(0.16f, -2.1f),
            new Vector2(0.5f, -1.5f),
            new Vector2(0.78f, -0.8f),
            new Vector2(0.88f, 0.0f),
            new Vector2(0.86f, 0.7f),
            new Vector2(0.72f, 1.5f),
            new Vector2(0.45f, 2.2f),
            new Vector2(0.12f, 2.6f),
            new Vector2(0.0f, 2.7f),
        };

        /// <summary>Rounded cabin fuselage, nose +Z, widest at the doors.</summary>
        public static Mesh Fuselage() => Lathe(FuselageProfile, new Vector3[FuselageProfile.Length], 48);

        /// <summary>Radius of the fuselage skin at a station along its axis.</summary>
        public static float FuselageRadius(float z)
        {
            for (int i = 1; i < FuselageProfile.Length; i++)
                if (z <= FuselageProfile[i].y)
                    return Mathf.Lerp(FuselageProfile[i - 1].x, FuselageProfile[i].x,
                        Mathf.InverseLerp(FuselageProfile[i - 1].y, FuselageProfile[i].y, z));
            return 0f;
        }

        /// <summary>Bubble canopy shell over the nose; slightly larger than the fuselage skin.</summary>
        public static Mesh Canopy()
        {
            var profile = new Vector2[]
            {
                new Vector2(0.62f, -0.5f),
                new Vector2(0.78f, 0.1f),
                new Vector2(0.8f, 0.7f),
                new Vector2(0.68f, 1.4f),
                new Vector2(0.42f, 2.0f),
                new Vector2(0.1f, 2.42f),
                new Vector2(0.0f, 2.5f),
            };
            var centres = new Vector3[profile.Length];
            for (int i = 0; i < profile.Length; i++) centres[i] = Vector3.zero;
            return Lathe(profile, centres, 48);
        }

        /// <summary>Tube tapering along +Z from radius r0 (root) to r1 (tip), open at both ends.</summary>
        public static Mesh TaperedTube(float r0, float r1, float length, int segments)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int s = 0; s <= segments; s++)
            {
                float a = s / (float)segments * Mathf.PI * 2f;
                float cx = Mathf.Cos(a), sy = Mathf.Sin(a);
                verts.Add(new Vector3(cx * r0, sy * r0, 0f));
                uvs.Add(new Vector2(s / (float)segments * 3f, 0f));
                verts.Add(new Vector3(cx * r1, sy * r1, length));
                uvs.Add(new Vector2(s / (float)segments * 3f, 1f));
            }
            for (int s = 0; s < segments; s++)
            {
                int i0 = s * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
            var mesh = new Mesh { name = "TaperedTube" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Swept vertical fin with a rounded leading edge, extruded in X.</summary>
        public static Mesh Fin()
        {
            // Side profile in (z, y): root chord at the bottom, swept back at the top.
            var outline = new Vector2[]
            {
                new Vector2(0.45f, 0f),    // bottom fore
                new Vector2(-0.55f, 0f),   // bottom aft
                new Vector2(-0.7f, 1.1f),  // top aft
                new Vector2(-0.25f, 1.35f),// top fore (rounded)
                new Vector2(0.1f, 0.9f),   // leading edge blend
            };
            float halfThick = 0.045f;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddSide(float x, bool flip)
            {
                int start = verts.Count;
                for (int i = 0; i < outline.Length; i++)
                {
                    verts.Add(new Vector3(x, outline[i].y, outline[i].x));
                    uvs.Add(new Vector2(outline[i].x * 0.8f + 0.5f, outline[i].y * 0.6f));
                }
                // Fan from the first vertex; the profile is convex enough for this.
                for (int i = 1; i < outline.Length - 1; i++)
                {
                    if (flip) { tris.Add(start); tris.Add(start + i); tris.Add(start + i + 1); }
                    else { tris.Add(start); tris.Add(start + i + 1); tris.Add(start + i); }
                }
            }
            AddSide(-halfThick, false);
            AddSide(halfThick, true);

            // Stitch the rims.
            int a0 = 0, a1 = outline.Length;
            for (int i = 0; i < outline.Length; i++)
            {
                int j = (i + 1) % outline.Length;
                tris.Add(a0 + i); tris.Add(a0 + j); tris.Add(a1 + i);
                tris.Add(a0 + j); tris.Add(a1 + j); tris.Add(a1 + i);
            }

            var mesh = new Mesh { name = "Fin" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Rotor blade: a thin airfoil section extruded along +Z (the span) with
        /// chord taper, a wash-out twist toward the tip and rounded tips. U runs
        /// 0→1 along the span so textures can mark root, band and tip.
        /// </summary>
        public static Mesh Blade(float chord)
        {
            const int sections = 18;
            const int ringPts = 8;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // Closed airfoil cross-section in (chordwise, thickness), wound CCW.
            var section = new Vector2[]
            {
                new Vector2(0.5f, 0.0f),    // trailing edge
                new Vector2(0.3f, 0.048f),  // upper surface, forward
                new Vector2(0.0f, 0.06f),   // max thickness
                new Vector2(-0.35f, 0.04f),
                new Vector2(-0.5f, 0.0f),   // leading edge
                new Vector2(-0.3f, -0.045f),// lower surface
                new Vector2(0.0f, -0.05f),
                new Vector2(0.3f, -0.035f),
            };

            for (int s = 0; s <= sections; s++)
            {
                float t = s / (float)sections;              // 0 root → 1 tip
                float z = t;                                 // span position (scaled by transform)
                float taper = Mathf.Lerp(1f, 0.62f, t);        // chord shrinks toward the tip
                float twist = Mathf.Lerp(6f, -2f, t) * Mathf.Deg2Rad; // wash-out
                float ct = Mathf.Cos(twist), st = Mathf.Sin(twist);
                for (int p = 0; p < ringPts; p++)
                {
                    Vector2 cs = section[p];
                    float cx = cs.x * chord * taper;
                    float cy = cs.y * chord * taper;
                    verts.Add(new Vector3(cx * ct - cy * st, cx * st + cy * ct, z));
                    uvs.Add(new Vector2(t, p / (float)ringPts));
                }
            }
            for (int s = 0; s < sections; s++)
            {
                for (int p = 0; p < ringPts; p++)
                {
                    int p2 = (p + 1) % ringPts;
                    int i0 = s * ringPts + p;
                    int i1 = s * ringPts + p2;
                    int i2 = (s + 1) * ringPts + p;
                    int i3 = (s + 1) * ringPts + p2;
                    tris.Add(i0); tris.Add(i1); tris.Add(i2); // clockwise from outside
                    tris.Add(i1); tris.Add(i3); tris.Add(i2);
                }
            }

            var mesh = new Mesh { name = "Blade" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}