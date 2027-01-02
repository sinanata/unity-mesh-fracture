using System.Collections.Generic;
using UnityEngine;

namespace MeshFracture
{
    /// <summary>One Voronoi cell of a fractured mesh.</summary>
    public struct FragmentResult
    {
        /// <summary>Fragment mesh, recentered on its centroid. It has only the corners that it uses.</summary>
        public Mesh Mesh;
        /// <summary>The average of its corners, which is where the fragment belongs. From <see cref="MeshFragmenter.Fragment"/> it's in the source mesh's own space; <see cref="FractureBurst.Initialize"/> wants it in the world.</summary>
        public Vector3 Centroid;
    }

    /// <summary>
    /// Static utility that Voronoi-fractures a mesh into convex cells using
    /// iterative half-space clipping. Each fragment is a 2-submesh mesh:
    /// submesh 0 = exterior (the original surface), submesh 1 = interior (cap
    /// faces from the cuts) — letting you assign separate materials so cuts
    /// look like fresh interior, not like exterior surface.
    ///
    /// Watertightness contract: if the source is closed, every fragment is
    /// closed, too, with the front of every triangle on the outside, and
    /// together the fragments have exactly the volume of the source. Caps from
    /// earlier planes are clipped + capped by later planes, so there is one
    /// triangle list with a submesh tag for each triangle, and everything in
    /// it is re-clipped against every plane. A cut is closed along its own
    /// outline: dents and holes stay open.
    ///
    /// The algorithm is pure C# and has no dependencies beyond
    /// <c>UnityEngine</c>. It cuts differently each time, because the seeds
    /// are random. Cheap enough at runtime for a few pieces, and made for
    /// pre-baking via <see cref="FragmentCache"/>.
    /// </summary>
    public static class MeshFragmenter
    {
        // Submesh tags. Stored as bytes in a parallel list to keep the
        // ClipResult small; expanded to ints only at mesh-build time.
        private const byte TAG_EXTERIOR = 0;
        private const byte TAG_CAP      = 1;

        /// <summary>
        /// Fracture a mesh into <paramref name="count"/> Voronoi cells.
        /// </summary>
        /// <param name="source">Input mesh. Read-only — not mutated.</param>
        /// <param name="count">Target number of fragments. Must be ≥ 2; smaller values return the source unchanged.</param>
        /// <param name="center">Goes into the random seed, together with the time, and is the centroid if nothing can be cut.</param>
        /// <returns>Array of fragments. May be shorter than <paramref name="count"/> if some cells degenerate (sliver geometry, fully eroded by neighbours). Always non-empty — falls back to a single fragment containing the source mesh if every cell degenerates.</returns>
        public static FragmentResult[] Fragment(Mesh source, int count, Vector3 center)
        {
            if (source == null || count < 2)
                return new[] { new FragmentResult { Mesh = source, Centroid = center } };

            var bounds = source.bounds;
            var seeds = GenerateSeeds(count, bounds, center);

            // Corners of a cut that are closer than this are the same one: a
            // tenth of a millimeter, less for things under two meters, and
            // never less than a float can tell apart that far from the origin.
            float near = Mathf.Min(1e-4f, 5e-5f * Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)))
                + 3e-7f * (bounds.center.magnitude + bounds.extents.magnitude);

            // Read source mesh data once.
            var srcVerts = source.vertices;
            var srcNorms = source.normals;
            var srcUVs = source.uv;
            var srcTangents = source.tangents;
            var srcTris = source.triangles;

            // Defensive: missing normals/UVs/tangents is common on procedurally
            // generated source meshes. Pad with zero-vectors so the per-vertex
            // arrays stay aligned with the position array — split vertices
            // produced by clipping interpolate over these.
            int srcVertCount = srcVerts.Length;
            if (srcNorms.Length    != srcVertCount) srcNorms    = new Vector3[srcVertCount];
            if (srcUVs.Length      != srcVertCount) srcUVs      = new Vector2[srcVertCount];
            if (srcTangents.Length != srcVertCount) srcTangents = new Vector4[srcVertCount];

            // Every cell starts with the whole mesh. Triangles carry a submesh
            // tag (0 = exterior, 1 = cap) so caps from one plane get clipped +
            // retagged correctly when later planes pass over them — the key
            // property that makes the final fragment watertight.
            var allVerts    = new List<Vector3>(srcVerts);
            var allNorms    = new List<Vector3>(srcNorms);
            var allUVs      = new List<Vector2>(srcUVs);
            var allTangents = new List<Vector4>(srcTangents);
            var allTris     = new List<int>(srcTris);
            var allTags     = new List<byte>(new byte[srcTris.Length / 3]);   // TAG_EXTERIOR

            var results = new List<FragmentResult>();
            var lines = new CutLines();

            for (int s = 0; s < seeds.Length; s++)
            {
                // The lists of this cell. ClipMeshByPlane only reads them and
                // returns new ones, so all cells can share the first ones.
                var cellVerts    = allVerts;
                var cellNorms    = allNorms;
                var cellUVs      = allUVs;
                var cellTangents = allTangents;
                var cellTris     = allTris;
                var cellTags     = allTags;

                bool cellValid = true;

                for (int other = 0; other < seeds.Length; other++)
                {
                    if (other == s) continue;

                    // Bisecting plane between seed[s] and seed[other]. Verts
                    // with positive distance lie on seed[s]'s side and are
                    // kept; the rest is discarded.
                    Vector3 midpoint    = (seeds[s] + seeds[other]) * 0.5f;
                    Vector3 planeNormal = (seeds[s] - seeds[other]).normalized;

                    ClipResult clip = ClipMeshByPlane(
                        cellVerts, cellNorms, cellUVs, cellTangents,
                        cellTris, cellTags,
                        midpoint, planeNormal);

                    if (clip.Verts.Count < 3 || clip.Tris.Count < 3)
                    {
                        cellValid = false;
                        break;
                    }

                    cellVerts    = clip.Verts;
                    cellNorms    = clip.Norms;
                    cellUVs      = clip.UVs;
                    cellTangents = clip.Tangents;
                    cellTris     = clip.Tris;
                    cellTags     = clip.Tags;

                    // Close the cut. Its edges include cuts on the source
                    // surface AND on any earlier-plane caps that this plane
                    // also crossed — together they bound the cell's footprint
                    // on the new plane.
                    if (clip.CutEdges.Count >= 6)
                        CloseCut(clip.CutEdges, -planeNormal, near, lines,
                            cellVerts, cellNorms, cellUVs, cellTangents, cellTris, cellTags);
                }

                if (!cellValid || cellTris.Count < 3) continue;

                // Centroid + recenter: fragment GameObjects sit at the
                // centroid, so storing verts relative to it makes
                // subsequent rotations cheap.
                Vector3 centroid = Vector3.zero;
                for (int i = 0; i < cellVerts.Count; i++)
                    centroid += cellVerts[i];
                centroid /= cellVerts.Count;

                for (int i = 0; i < cellVerts.Count; i++)
                    cellVerts[i] -= centroid;

                // Partition triangles by tag into the two submesh lists.
                // Empty submeshes (a fragment that's all-cap from a degenerate
                // source slice, or all-exterior from a 1-plane cut) get an
                // empty triangle list — Unity tolerates this fine and
                // material assignment still maps correctly.
                int triCount = cellTags.Count;
                var extTris = new List<int>(triCount * 3);
                var capTris = new List<int>(triCount);
                for (int t = 0; t < triCount; t++)
                {
                    int b = t * 3;
                    if (cellTags[t] == TAG_EXTERIOR)
                    {
                        extTris.Add(cellTris[b]);
                        extTris.Add(cellTris[b + 1]);
                        extTris.Add(cellTris[b + 2]);
                    }
                    else
                    {
                        capTris.Add(cellTris[b]);
                        capTris.Add(cellTris[b + 1]);
                        capTris.Add(cellTris[b + 2]);
                    }
                }

                var mesh = new Mesh { name = $"Fragment_{s}" };
                if (cellVerts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(cellVerts);
                mesh.SetNormals(cellNorms);
                mesh.SetUVs(0, cellUVs);
                mesh.SetTangents(cellTangents);
                mesh.subMeshCount = 2;
                mesh.SetTriangles(extTris, 0);
                mesh.SetTriangles(capTris, 1);
                mesh.RecalculateBounds();

                results.Add(new FragmentResult { Mesh = mesh, Centroid = centroid });
            }

            // Fallback: every cell degenerated. Returning the source as a
            // single "fragment" lets callers proceed without null checks.
            if (results.Count == 0)
                results.Add(new FragmentResult { Mesh = source, Centroid = center });

            return results.ToArray();
        }

        /// <summary>
        /// Bake a <see cref="SkinnedMeshRenderer"/>'s current animated pose
        /// into a static <see cref="Mesh"/>. The skinning pipeline evaluates
        /// bone matrices, so the resulting vertices are in SMR-local space
        /// — caller multiplies by <c>smr.transform.lossyScale</c> if they
        /// want world-scale fragments.
        ///
        /// We use the explicit <c>(mesh, useScale: false)</c> overload —
        /// the no-arg version of <c>BakeMesh</c> already multiplies by the
        /// SMR's lossy scale on Unity 2021+, so callers that also pre-scale
        /// (the obvious "I want world-size fragments" path) get the scale
        /// applied twice and produce 1.69×-too-big fragments on a 1.3×
        /// character. Forcing <c>useScale: false</c> here makes the
        /// caller's <c>lossyScale</c> multiply load-bearing instead of
        /// redundant.
        /// </summary>
        public static Mesh BakeSkinnedMesh(SkinnedMeshRenderer smr)
        {
            var baked = new Mesh();
            smr.BakeMesh(baked, useScale: false);
            baked.RecalculateBounds();
            baked.RecalculateTangents();
            return baked;
        }

        // =====================================================================
        // Seed generation
        // =====================================================================

        private static Vector3[] GenerateSeeds(int count, Bounds bounds, Vector3 center)
        {
            // Jittered grid distribution: divides the bounding box into a
            // roughly cubic grid of cells, places one seed per cell, then
            // jitters within the cell. Pure random distribution produces
            // clumpy fragments; pure grid produces visually obvious "Voronoi
            // tile" patterns. Jittered grid hits the sweet spot.
            int side = Mathf.CeilToInt(Mathf.Pow(count, 1f / 3f));
            var seeds = new List<Vector3>();
            var rng = new System.Random(center.GetHashCode() ^ System.Environment.TickCount);

            Vector3 step = new Vector3(
                bounds.size.x / side,
                bounds.size.y / side,
                bounds.size.z / Mathf.Max(side, 1));

            for (int ix = 0; ix < side && seeds.Count < count; ix++)
            for (int iy = 0; iy < side && seeds.Count < count; iy++)
            for (int iz = 0; iz < Mathf.Max(side, 1) && seeds.Count < count; iz++)
            {
                Vector3 basePos = bounds.min + new Vector3(
                    (ix + 0.5f) * step.x,
                    (iy + 0.5f) * step.y,
                    (iz + 0.5f) * step.z);

                basePos += new Vector3(
                    ((float)rng.NextDouble() - 0.5f) * step.x * 0.8f,
                    ((float)rng.NextDouble() - 0.5f) * step.y * 0.8f,
                    ((float)rng.NextDouble() - 0.5f) * step.z * 0.8f);

                seeds.Add(basePos);
            }

            // Pad with random seeds if grid didn't produce enough.
            while (seeds.Count < count)
            {
                seeds.Add(bounds.min + new Vector3(
                    (float)rng.NextDouble() * bounds.size.x,
                    (float)rng.NextDouble() * bounds.size.y,
                    (float)rng.NextDouble() * bounds.size.z));
            }

            return seeds.ToArray();
        }

        // =====================================================================
        // Plane clipping
        // =====================================================================

        private sealed class ClipResult
        {
            // The mesh before the cut, read only.
            public List<Vector3> SrcVerts;
            public List<Vector3> SrcNorms;
            public List<Vector2> SrcUVs;
            public List<Vector4> SrcTangents;

            // Where each of its corners is in the result, plus one. Zero
            // stands for a corner that no triangle has asked for yet.
            public int[] TakenAs;

            public List<Vector3> Verts;
            public List<Vector3> Norms;
            public List<Vector2> UVs;
            public List<Vector4> Tangents;
            public List<int>     Tris;     // every triangle (exterior + caps), tag-parallel to Tags
            public List<byte>    Tags;     // 0 = exterior, 1 = cap; one entry per triangle
            public List<int>     CutEdges; // pairs of vertex indices on this plane's cut

            // Edge → split-vertex cache. Two triangles that share an edge ask
            // for the same split point, and it has to be the same vertex: with
            // two in the same place, the cut's edges don't connect.
            public Dictionary<long, int> LerpCache;
        }

        private static ClipResult ClipMeshByPlane(
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<Vector4> tangents,
            List<int> tris, List<byte> tags,
            Vector3 planePoint, Vector3 planeNormal)
        {
            var result = new ClipResult
            {
                SrcVerts    = verts,
                SrcNorms    = norms,
                SrcUVs      = uvs,
                SrcTangents = tangents,
                TakenAs     = new int[verts.Count],

                Verts     = new List<Vector3>(verts.Count),
                Norms     = new List<Vector3>(verts.Count),
                UVs       = new List<Vector2>(verts.Count),
                Tangents  = new List<Vector4>(verts.Count),
                Tris      = new List<int>(tris.Count),
                Tags      = new List<byte>(tags.Count),
                CutEdges  = new List<int>(),
                LerpCache = new Dictionary<long, int>(),
            };

            // Classify vertices: positive = on the kept side, negative = discard.
            float[] dists = new float[verts.Count];
            for (int i = 0; i < verts.Count; i++)
                dists[i] = Vector3.Dot(verts[i] - planePoint, planeNormal);

            int triCount = tags.Count;
            for (int t = 0; t < triCount; t++)
            {
                int b = t * 3;
                int i0 = tris[b], i1 = tris[b + 1], i2 = tris[b + 2];
                byte tag = tags[t];
                float d0 = dists[i0], d1 = dists[i1], d2 = dists[i2];
                bool above0 = d0 >= 0, above1 = d1 >= 0, above2 = d2 >= 0;

                int aboveCount = (above0 ? 1 : 0) + (above1 ? 1 : 0) + (above2 ? 1 : 0);

                if (aboveCount == 3)
                {
                    result.Tris.Add(Take(result, i0));
                    result.Tris.Add(Take(result, i1));
                    result.Tris.Add(Take(result, i2));
                    result.Tags.Add(tag);
                }
                else if (aboveCount == 0)
                {
                    continue;
                }
                else
                {
                    SplitTriangle(result, tag, i0, i1, i2, d0, d1, d2, above0, above1, above2);
                }
            }

            return result;
        }

        /// <summary>
        /// Takes a corner of the source over into the result, once, and
        /// returns where it is there. Only corners that a triangle still uses
        /// get this far. If a piece kept the corners of the whole mesh, its
        /// bounds would be those of the whole mesh, its centroid would sit in
        /// the middle of the whole mesh, and so would its collider.
        /// </summary>
        private static int Take(ClipResult result, int i)
        {
            int at = result.TakenAs[i] - 1;
            if (at >= 0) return at;

            at = result.Verts.Count;
            result.Verts.Add(result.SrcVerts[i]);
            result.Norms.Add(result.SrcNorms[i]);
            result.UVs.Add(result.SrcUVs[i]);
            result.Tangents.Add(result.SrcTangents[i]);
            result.TakenAs[i] = at + 1;
            return at;
        }

        private static void SplitTriangle(ClipResult result, byte tag,
            int i0, int i1, int i2, float d0, float d1, float d2,
            bool above0, bool above1, bool above2)
        {
            // Arrange so that the lone vertex (alone on its side) is first. The
            // other two follow in the triangle's own order, or the new
            // triangles would show their back.
            int lone, pair1, pair2;
            float dLone, dPair1, dPair2;
            bool loneAbove;

            if (above0 == above1)
            {
                lone = i2; dLone = d2; loneAbove = above2;
                pair1 = i0; dPair1 = d0;
                pair2 = i1; dPair2 = d1;
            }
            else if (above0 == above2)
            {
                lone = i1; dLone = d1; loneAbove = above1;
                pair1 = i2; dPair1 = d2;
                pair2 = i0; dPair2 = d0;
            }
            else
            {
                lone = i0; dLone = d0; loneAbove = above0;
                pair1 = i1; dPair1 = d1;
                pair2 = i2; dPair2 = d2;
            }

            int intA = LerpVertex(result, lone, pair1, dLone, dPair1);
            int intB = LerpVertex(result, lone, pair2, dLone, dPair2);

            if (loneAbove)
            {
                result.Tris.Add(Take(result, lone));
                result.Tris.Add(intA);
                result.Tris.Add(intB);
                result.Tags.Add(tag);
                // The cut runs from intA to intB here. The cap on the other side
                // of this edge needs it the other way round.
                result.CutEdges.Add(intA);
                result.CutEdges.Add(intB);
            }
            else
            {
                int kept1 = Take(result, pair1);
                int kept2 = Take(result, pair2);

                result.Tris.Add(kept1);
                result.Tris.Add(kept2);
                result.Tris.Add(intB);
                result.Tags.Add(tag);

                result.Tris.Add(kept1);
                result.Tris.Add(intB);
                result.Tris.Add(intA);
                result.Tags.Add(tag);

                result.CutEdges.Add(intB);
                result.CutEdges.Add(intA);
            }
        }

        private static int LerpVertex(ClipResult result, int a, int b, float da, float db)
        {
            // Triangles that split the same edge (a,b) get the same vertex,
            // whichever end they name first. Lerp(a,b,t) and Lerp(b,a,1-t) are
            // the same place, so the second one finds it in the cache.
            long key = a < b
                ? ((long)a << 32) | (uint)b
                : ((long)b << 32) | (uint)a;
            if (result.LerpCache.TryGetValue(key, out var existing))
                return existing;

            float t = da / (da - db);
            t = Mathf.Clamp01(t);

            int newIdx = result.Verts.Count;
            result.Verts.Add(Vector3.Lerp(result.SrcVerts[a], result.SrcVerts[b], t));
            result.Norms.Add(Vector3.Lerp(result.SrcNorms[a], result.SrcNorms[b], t).normalized);
            result.UVs.Add(Vector2.Lerp(result.SrcUVs[a], result.SrcUVs[b], t));
            result.Tangents.Add(Vector4.Lerp(result.SrcTangents[a], result.SrcTangents[b], t));

            result.LerpCache[key] = newIdx;
            return newIdx;
        }

        // =====================================================================
        // Closing a cut
        // =====================================================================

        /// <summary>
        /// One closed line on the plane of a cut: the corners of the cap along
        /// it, and where they are on the plane.
        /// </summary>
        private sealed class Loop
        {
            public readonly List<int>     Corners;
            public readonly List<Vector2> At;

            public Loop(int count) { Corners = new List<int>(count); At = new List<Vector2>(count); }

            /// <summary>Above zero for an outline that faces out of the piece, below zero for a hole in one.</summary>
            public float Area()
            {
                float sum = 0f;
                for (int i = 0, j = At.Count - 1; i < At.Count; j = i++)
                    sum += At[j].x * At[i].y - At[i].x * At[j].y;
                return sum * 0.5f;
            }

            public void TurnRound() { Corners.Reverse(); At.Reverse(); }

            public bool Contains(Vector2 p)
            {
                bool inside = false;
                for (int i = 0, j = At.Count - 1; i < At.Count; j = i++)
                    if (At[i].y > p.y != At[j].y > p.y
                        && p.x < (At[j].x - At[i].x) * (p.y - At[i].y) / (At[j].y - At[i].y) + At[i].x)
                        inside = !inside;
                return inside;
            }
        }

        /// <summary>
        /// Fills the cut of one plane with triangles (TAG_CAP). Most cuts are a
        /// single convex line. But a plane through a body and its raised arm
        /// cuts a line with a dent, one through both legs cuts two lines, and
        /// one through a pipe cuts a line with a hole. The cap leaves dents
        /// and holes open.
        ///
        /// Its corners are new ones with the plane's normal, so lighting on the
        /// cut face stays flat instead of lerping into the surface around it.
        /// </summary>
        private static void CloseCut(
            List<int> cutEdges, Vector3 capNormal, float near, CutLines lines,
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<Vector4> tangents,
            List<int> outTris, List<byte> outTags)
        {
            // The plane's own two axes, turned so that a loop with a positive
            // area shows its front to the outside.
            Vector3 axisX = Vector3.Cross(capNormal,
                Mathf.Abs(capNormal.x) > 0.6f ? Vector3.up : Vector3.right).normalized;
            Vector3 axisY = Vector3.Cross(capNormal, axisX);

            lines.Read(cutEdges, verts, axisX, axisY, near);
            var outlines = lines.Walk();
            List<Loop> holes = null;
            for (int l = 0; l < outlines.Count; l++)
            {
                var loop = outlines[l];
                for (int i = 0; i < loop.Corners.Count; i++)
                {
                    int src = loop.Corners[i];
                    loop.Corners[i] = verts.Count;
                    verts.Add(verts[src]);
                    norms.Add(capNormal);
                    uvs.Add(uvs[src]);
                    tangents.Add(tangents[src]);
                }

                if (loop.Area() >= 0f) continue;
                if (holes == null) holes = new List<Loop>();
                holes.Add(loop);
                outlines.RemoveAt(l--);
            }
            if (holes != null) PutHolesIn(outlines, holes);

            for (int i = 0; i < outlines.Count; i++) Triangulate(outlines[i], outTris, outTags);
        }

        /// <summary>
        /// Opens every hole to the outline around it: in to the hole, once
        /// round it, and back the same way. Then the outline alone describes
        /// what there is to fill.
        /// </summary>
        private static void PutHolesIn(List<Loop> outlines, List<Loop> holes)
        {
            int solid = outlines.Count;
            for (int h = 0; h < holes.Count; h++)
            {
                var hole = holes[h];
                Loop around = null;
                float least = float.MaxValue;
                for (int i = 0; i < solid; i++)
                {
                    float area = outlines[i].Area();
                    if (area < least && outlines[i].Contains(hole.At[0])) { around = outlines[i]; least = area; }
                }

                if (around != null && OpenTo(around, hole, holes, h)) continue;

                // A hole in nothing: the source isn't closed there, or its
                // triangles don't agree on which side is outside.
                hole.TurnRound();
                outlines.Add(hole);
            }
        }

        private static bool OpenTo(Loop outline, Loop hole, List<Loop> holes, int firstLeft)
        {
            int from = 0;
            for (int i = 1; i < hole.At.Count; i++) if (hole.At[i].x > hole.At[from].x) from = i;
            Vector2 a = hole.At[from];

            // The nearest corner of the outline with nothing in between.
            int to = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < outline.At.Count; i++)
            {
                float d = (outline.At[i] - a).sqrMagnitude;
                if (d >= nearest || !Sees(a, outline.At[i], outline)) continue;
                bool free = true;
                for (int k = firstLeft; k < holes.Count && free; k++) free = Sees(a, outline.At[i], holes[k]);
                if (free) { to = i; nearest = d; }
            }
            if (to < 0) return false;

            int n = hole.Corners.Count;
            var corners = new List<int>(n + 2);
            var at = new List<Vector2>(n + 2);
            for (int i = 0; i <= n; i++)
            {
                corners.Add(hole.Corners[(from + i) % n]);
                at.Add(hole.At[(from + i) % n]);
            }
            corners.Add(outline.Corners[to]);
            at.Add(outline.At[to]);
            outline.Corners.InsertRange(to + 1, corners);
            outline.At.InsertRange(to + 1, at);
            return true;
        }

        /// <summary>True if the way from a to b neither crosses the loop nor runs over one of its corners.</summary>
        private static bool Sees(Vector2 a, Vector2 b, Loop loop)
        {
            var at = loop.At;
            float tiny = (b - a).sqrMagnitude * 1e-6f;
            for (int i = 0, j = at.Count - 1; i < at.Count; j = i++)
            {
                Vector2 p = at[j], q = at[i];
                bool qIsEnd = Same(q, a) || Same(q, b);
                if (!qIsEnd && Mathf.Abs(Turn(a, b, q)) <= tiny
                    && (q.x - a.x) * (q.x - b.x) + (q.y - a.y) * (q.y - b.y) < 0f) return false;
                if (qIsEnd || Same(p, a) || Same(p, b)) continue;
                if (Turn(a, b, p) > 0f != Turn(a, b, q) > 0f && Turn(p, q, a) > 0f != Turn(p, q, b) > 0f) return false;
            }
            return true;
        }

        /// <summary>Corners in the same place have been made one before, so they match to the last bit.</summary>
        private static bool Same(Vector2 a, Vector2 b) => a.x == b.x && a.y == b.y;

        /// <summary>Twice the area of the triangle. Above zero if the way from a over b to c turns left.</summary>
        private static float Turn(Vector2 a, Vector2 b, Vector2 c)
            => (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);

        /// <summary>
        /// Fills one outline. A convex one gets a fan. One with dents is filled
        /// from its tips inward ("ear clipping"): a corner is cut off where no
        /// other corner is in the way, until three are left.
        /// </summary>
        private static void Triangulate(Loop loop, List<int> outTris, List<byte> outTags)
        {
            var at = loop.At;
            int n = at.Count;

            // What counts as straight. The corners of a cut lie on the edges of
            // the mesh, so many of them are in the middle of a straight line.
            Vector2 min = at[0], max = at[0];
            for (int i = 1; i < n; i++)
            {
                min = new Vector2(Mathf.Min(min.x, at[i].x), Mathf.Min(min.y, at[i].y));
                max = new Vector2(Mathf.Max(max.x, at[i].x), Mathf.Max(max.y, at[i].y));
            }
            float straight = (max - min).sqrMagnitude * 1e-7f;

            bool convex = true;
            for (int i = 0; i < n && convex; i++)
                convex = Turn(at[i], at[(i + 1) % n], at[(i + 2) % n]) >= -straight;
            if (convex)
            {
                for (int i = 1; i < n - 1; i++) AddCap(loop, 0, i, i + 1, outTris, outTags);
                return;
            }

            var prev = new int[n];
            var next = new int[n];
            for (int i = 0; i < n; i++) { prev[i] = (i + n - 1) % n; next[i] = (i + 1) % n; }

            int left = n, tried = 0, tip = 0;
            while (left > 3)
            {
                int a = prev[tip], b = tip, c = next[tip];
                // After a whole round without a free tip, any corner has to do:
                // a line that crosses itself still gets closed.
                if (tried < left && !IsFree(at, prev, next, a, b, c, straight)) { tried++; tip = c; continue; }

                AddCap(loop, a, b, c, outTris, outTags);
                next[a] = c;
                prev[c] = a;
                left--;
                tried = 0;
                tip = next[c];
            }
            AddCap(loop, prev[tip], tip, next[tip], outTris, outTags);
        }

        /// <summary>Can this corner go? A straight one always, a dent never, and a tip if no other dent is inside its triangle.</summary>
        private static bool IsFree(List<Vector2> at, int[] prev, int[] next, int a, int b, int c, float straight)
        {
            float turn = Turn(at[a], at[b], at[c]);
            if (Mathf.Abs(turn) <= straight) return true;
            if (turn < 0f) return false;

            for (int i = next[c]; i != a; i = next[i])
            {
                Vector2 p = at[i];
                if (Turn(at[prev[i]], p, at[next[i]]) > straight) continue;   // a tip itself: whatever reaches into the triangle has a dent in it
                if (Same(p, at[a]) || Same(p, at[b]) || Same(p, at[c])) continue;
                if (Turn(at[a], at[b], p) >= 0f && Turn(at[b], at[c], p) >= 0f && Turn(at[c], at[a], p) >= 0f) return false;
            }
            return true;
        }

        private static void AddCap(Loop loop, int a, int b, int c, List<int> outTris, List<byte> outTags)
        {
            outTris.Add(loop.Corners[a]);
            outTris.Add(loop.Corners[b]);
            outTris.Add(loop.Corners[c]);
            outTags.Add(TAG_CAP);
        }

        /// <summary>
        /// The lines that a cut leaves on its plane. A mesh in n pieces has
        /// n * (n - 1) cuts, so there is one of these for all of them, and its
        /// arrays are used again.
        /// </summary>
        private sealed class CutLines
        {
            // The corners, by number. Vertices in the same place are one corner.
            private int     corners;
            private float[] x = new float[128], y = new float[128];
            private int[]   vertex   = new int[128];   // one of the vertices there
            private int[]   firstOut = new int[128];   // the edges that leave it: this one, then nextOut
            private int[]   firstIn  = new int[128];   // the edges that arrive: this one, then nextIn
            private int[]   more     = new int[128];   // how many more leave than arrive
            private int[]   place    = new int[128];   // where it is in the chain, plus one
            private int[]   chain    = new int[128];

            // The edges, in the direction in which the cap needs them: against
            // those of the triangles that were kept.
            private int    edges;
            private int[]  from = new int[128], to = new int[128], nextOut = new int[128], nextIn = new int[128];
            private bool[] used = new bool[128];

            private int[] cornerOf = new int[1024];    // vertex → corner, plus one

            private readonly List<Loop> loops = new List<Loop>();
            private readonly List<List<int>> open = new List<List<int>>();   // lines with two ends

            public void Read(List<int> cutEdges, List<Vector3> verts, Vector3 axisX, Vector3 axisY, float near)
            {
                int ends = cutEdges.Count;
                if (ends > x.Length)
                {
                    int room = ends * 2;
                    x = new float[room]; y = new float[room];
                    vertex = new int[room]; firstOut = new int[room]; firstIn = new int[room];
                    more = new int[room]; place = new int[room]; chain = new int[room];
                    from = new int[room]; to = new int[room]; nextOut = new int[room]; nextIn = new int[room];
                    used = new bool[room];
                }
                if (verts.Count > cornerOf.Length) cornerOf = new int[verts.Count * 2];

                // When a source-exterior triangle and an earlier-plane cap both
                // straddle this plane, LerpVertex makes two vertices in the same
                // place (it can only know that two triangles share an edge, and
                // these don't). Without merging them, the cut falls apart into
                // open lines exactly where two planes meet.
                corners = 0;
                Vector3 origin = verts[cutEdges[0]];
                for (int i = 0; i < ends; i++)
                {
                    int v = cutEdges[i];
                    if (cornerOf[v] != 0) continue;

                    Vector3 p = verts[v] - origin;
                    float px = Vector3.Dot(p, axisX), py = Vector3.Dot(p, axisY);
                    int c = 0;
                    for (; c < corners; c++)
                    {
                        float dx = x[c] - px;
                        if (dx > near || dx < -near) continue;
                        float dy = y[c] - py;
                        if (dx * dx + dy * dy < near * near) break;
                    }
                    if (c == corners)
                    {
                        x[c] = px;
                        y[c] = py;
                        vertex[c] = v;
                        firstOut[c] = firstIn[c] = -1;
                        more[c] = place[c] = 0;
                        corners++;
                    }
                    cornerOf[v] = c + 1;
                }

                edges = ends / 2;
                for (int e = 0; e < edges; e++)
                {
                    int a = cornerOf[cutEdges[2 * e + 1]] - 1, b = cornerOf[cutEdges[2 * e]] - 1;
                    from[e] = a;
                    to[e] = b;
                    used[e] = a == b;
                    if (used[e]) continue;

                    more[a]++;
                    more[b]--;
                    // Two edges with the same ends and opposite directions are
                    // the seam between two parts that touch: there is material
                    // on both sides.
                    int opposite = firstOut[b];
                    while (opposite >= 0 && (used[opposite] || to[opposite] != a)) opposite = nextOut[opposite];
                    if (opposite >= 0) { used[e] = used[opposite] = true; continue; }

                    nextOut[e] = firstOut[a]; firstOut[a] = e;
                    nextIn[e]  = firstIn[b];  firstIn[b]  = e;
                }

                for (int i = 0; i < ends; i++) cornerOf[cutEdges[i]] = 0;
            }

            /// <summary>
            /// Walks along the edges and returns the closed lines: an outline
            /// with a positive area, a hole with a negative one. Their corners
            /// are still vertices of the surface.
            ///
            /// Lines can meet, where parts of a model touch or where a body
            /// touches itself. There the walk turns as far left as it can, which
            /// keeps it on the same piece of material, and a corner that it
            /// reaches for the second time ends a loop of its own.
            /// </summary>
            public List<Loop> Walk()
            {
                loops.Clear();
                // Where the source has a gap, its line has a beginning and an
                // end. Those first, from the beginning.
                for (int pass = 0; pass < 2; pass++)
                for (int first = 0; first < edges; first++)
                {
                    if (used[first] || (pass == 0 && more[from[first]] <= 0)) continue;

                    int at = from[first], next = first, length = 1;
                    chain[0] = at;
                    place[at] = 1;
                    while (next >= 0)
                    {
                        used[next] = true;
                        int before = at;
                        at = to[next] != at ? to[next] : from[next];

                        int been = place[at] - 1;
                        if (been >= 0)
                        {
                            Close(been, length);
                            while (length > been + 1) place[chain[--length]] = 0;
                        }
                        else
                        {
                            chain[length++] = at;
                            place[at] = length;
                        }

                        next = Leftmost(firstOut, nextOut, to, before, at);
                        // A source whose triangles don't agree on a direction.
                        if (next < 0) next = Leftmost(firstIn, nextIn, from, before, at);
                    }

                    if (length > 1)     // it never came back
                    {
                        var line = new List<int>(length);
                        for (int i = 0; i < length; i++) line.Add(chain[i]);
                        open.Add(line);
                    }
                    while (length > 0) place[chain[--length]] = 0;
                }
                if (open.Count > 0) JoinOpenLines();
                return loops;
            }

            /// <summary>Makes a loop of this part of the chain.</summary>
            private void Close(int start, int end)
            {
                if (end - start < 3) return;
                var loop = new Loop(end - start);
                for (int i = start; i < end; i++)
                {
                    int c = chain[i];
                    loop.Corners.Add(vertex[c]);
                    loop.At.Add(new Vector2(x[c], y[c]));
                }
                loops.Add(loop);
            }

            /// <summary>
            /// Closes the gaps of the source with straight lines, the shortest
            /// first. A plank without its two end faces, cut along its length,
            /// leaves two lines. Each one's end belongs to the other's start,
            /// not to its own at the far end of the plank.
            /// </summary>
            private void JoinOpenLines()
            {
                while (open.Count > 0)
                {
                    int a = 0, b = 0;
                    float least = float.MaxValue;
                    for (int i = 0; i < open.Count; i++)
                    for (int j = 0; j < open.Count; j++)
                    {
                        int end = open[i][open[i].Count - 1], start = open[j][0];
                        float dx = x[start] - x[end], dy = y[start] - y[end], d = dx * dx + dy * dy;
                        if (d < least) { least = d; a = i; b = j; }
                    }

                    if (a != b) open[a].AddRange(open[b]);
                    else
                    {
                        open[a].CopyTo(chain);
                        Close(0, open[a].Count);
                    }
                    open.RemoveAt(b);
                }
            }

            private int Leftmost(int[] firstAt, int[] nextAt, int[] end, int before, int at)
            {
                int best = -1;
                float most = float.MinValue;
                for (int e = firstAt[at]; e >= 0; e = nextAt[e])
                {
                    if (used[e]) continue;
                    if (best < 0) { best = e; continue; }   // nearly always the only one, and then it needs no angle
                    if (most == float.MinValue) most = Left(before, at, end[best]);
                    float left = Left(before, at, end[e]);
                    if (left > most) { best = e; most = left; }
                }
                return best;
            }

            /// <summary>How far does the way turn left at b?</summary>
            private float Left(int a, int b, int c)
            {
                float ux = x[b] - x[a], uy = y[b] - y[a], vx = x[c] - x[b], vy = y[c] - y[b];
                return Mathf.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
            }
        }
    }
}
