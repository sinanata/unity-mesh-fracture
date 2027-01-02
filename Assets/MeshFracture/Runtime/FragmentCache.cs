using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MeshFracture
{
    /// <summary>
    /// Pre-bakes Voronoi mesh fragments off the hot path. Voronoi
    /// fragmentation cost is O(n²) in fragment count and runs entirely on the
    /// CPU — 8 fragments of a 1,600-triangle character take about 2 ms on a
    /// desktop and 10 ms on a slow phone, 16 take three times as long. Doing
    /// the work at game-start (or first-load time) instead of at the moment
    /// of impact turns destruction into a cheap mesh swap.
    ///
    /// Pattern: queue once per <c>(modelId, fragmentCount)</c> pair via
    /// <see cref="RequestPreBake"/>. The worker reads the prefab's bind-pose
    /// <c>sharedMesh</c> immediately, then defers the Voronoi step to the
    /// next frame so the visual creation frame stays light. Subsequent calls
    /// for the same key are no-ops. Look up at impact time with
    /// <see cref="TryGet"/>; if the bake hasn't completed yet, fall back to
    /// your non-fragment effect (smoke puff, particle burst) — the visual is
    /// usually invisible by the next frame.
    /// </summary>
    public static class FragmentCache
    {
        public struct CachedData
        {
            /// <summary>Fragment meshes (shared, treat as read-only).</summary>
            public Mesh[] Meshes;
            /// <summary>Where each piece belongs around <see cref="MeshCenter"/>, already turned by <see cref="MeshRotation"/>. In the world that's <c>middle + LocalCentroids[i] - MeshCenter</c>, and <c>middle</c> is <c>t.position + t.rotation * MeshCenter</c> for the transform of the renderer that was cut.</summary>
            public Vector3[] LocalCentroids;
            /// <summary>Center of the source mesh's bounds, in the mesh's own space.</summary>
            public Vector3 MeshCenter;
            /// <summary>Rotation the source SkinnedMeshRenderer was authored with — apply when spawning fragments so they inherit the model's facing.</summary>
            public Quaternion MeshRotation;
            /// <summary>One mesh for the collider of each piece, in the order of <see cref="Meshes"/>. Up to 100 corners it's the piece without its double corners, cooked as a convex shape: give it to a <c>MeshCollider</c> (<c>convex = true</c> first, then <c>sharedMesh</c>) and Unity takes that shape as it is. With more corners it's the visible mesh itself, and nothing is cooked: take a <c>BoxCollider</c>. <see cref="FractureBurst"/> does both for you.</summary>
            public Mesh[] ColliderMeshes;
        }

        private static readonly Dictionary<int, CachedData> s_cache = new();
        private static readonly HashSet<int> s_pending = new();
        private static FragmentCacheWorker s_worker;

        /// <summary>True if the cache has a finished bake for this key.</summary>
        public static bool TryGet(int key, out CachedData data)
            => s_cache.TryGetValue(key, out data);

        /// <summary>
        /// Queue an async bake for the given prefab. Reads the source
        /// <see cref="SkinnedMeshRenderer"/> or <see cref="MeshFilter"/>
        /// sharedMesh immediately (no instantiation), then runs Voronoi
        /// fragmentation on a coroutine — one bake per frame to avoid stacking
        /// spikes when several keys are requested at once. Safe to call multiple
        /// times for the same key; duplicates are ignored.
        /// </summary>
        /// <param name="key">Caller-defined identity for this bake. Typically a hash of (modelId, skinId, fragmentCount).</param>
        /// <param name="modelPrefab">The prefab to read the source mesh from. Reads the first <see cref="SkinnedMeshRenderer"/> child, then falls back to the first <see cref="MeshFilter"/>.</param>
        /// <param name="fragmentCount">Number of Voronoi cells to produce. 3 reads as "split in two-or-three" — usable on mobile. 8 reads as "shattered" — desktop default.</param>
        public static void RequestPreBake(int key, GameObject modelPrefab, int fragmentCount)
        {
            if (s_cache.ContainsKey(key) || s_pending.Contains(key))
                return;
            s_pending.Add(key);

            // Read source mesh from the prefab without instantiating it.
            // lossyScale captures FBX import scale baked into the hierarchy
            // (e.g. a model imported at scale 40) so the fragments end up
            // matching the in-scene character size, not the bind-pose size.
            Mesh sourceMesh = null;
            Quaternion meshRotation = Quaternion.identity;
            Vector3 modelScale = Vector3.one;

            var smr = modelPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && smr.sharedMesh != null)
            {
                sourceMesh = Object.Instantiate(smr.sharedMesh);
                meshRotation = smr.transform.rotation;
                modelScale = smr.transform.lossyScale;
            }
            else
            {
                var mf = modelPrefab.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    sourceMesh = Object.Instantiate(mf.sharedMesh);
                    meshRotation = mf.transform.rotation;
                    modelScale = mf.transform.lossyScale;
                }
            }

            if (sourceMesh != null && modelScale != Vector3.one)
            {
                var verts = sourceMesh.vertices;
                for (int i = 0; i < verts.Length; i++)
                    verts[i] = Vector3.Scale(verts[i], modelScale);
                sourceMesh.vertices = verts;
                sourceMesh.RecalculateBounds();
            }

            if (sourceMesh == null || sourceMesh.vertexCount == 0)
            {
                s_pending.Remove(key);
                return;
            }

            if (s_worker == null)
            {
                var go = new GameObject("[FragmentCacheWorker]");
                Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                s_worker = go.AddComponent<FragmentCacheWorker>();
            }

            s_worker.Enqueue(key, sourceMesh, meshRotation, fragmentCount);
        }

        /// <summary>
        /// Bake synchronously from an arbitrary mesh (no prefab required).
        /// Use this when the source is procedurally generated or already in
        /// memory, e.g. a runtime-baked <see cref="SkinnedMeshRenderer"/>
        /// pose. Blocks the main thread for the full Voronoi cost — call from
        /// a loading screen, not from gameplay code.
        /// </summary>
        public static void BakeSynchronous(int key, Mesh sourceMesh, Quaternion meshRotation, int fragmentCount)
        {
            if (s_cache.ContainsKey(key) || sourceMesh == null) return;

            Vector3 center = sourceMesh.bounds.center;
            var fragments = MeshFragmenter.Fragment(sourceMesh, fragmentCount, center);

            var data = new CachedData
            {
                Meshes = new Mesh[fragments.Length],
                LocalCentroids = new Vector3[fragments.Length],
                ColliderMeshes = new Mesh[fragments.Length],
                MeshCenter = center,
                MeshRotation = meshRotation,
            };
            for (int i = 0; i < fragments.Length; i++)
            {
                data.Meshes[i] = fragments[i].Mesh;
                data.LocalCentroids[i] = center + meshRotation * (fragments[i].Centroid - center);
                data.ColliderMeshes[i] = BuildAndBakeColliderMesh(fragments[i].Mesh);
            }
            s_cache[key] = data;
            s_pending.Remove(key);
        }

        /// <summary>
        /// A piece with more corners than this takes a BoxCollider. The convex
        /// hull of N points has up to 2N-4 triangles, and Unity stops at 256:
        /// 100 corners stay safely under that. Most pieces of anything rounder
        /// than a crate have more.
        /// </summary>
        internal const int MAX_HULL_CORNERS = 100;

        /// <summary>
        /// Makes the mesh for a piece's convex MeshCollider and cooks it right
        /// away (<see cref="UnityEngine.Physics.BakeMesh"/>), so that Unity
        /// doesn't have to when the piece appears.
        ///
        /// A piece with more than 100 different corners comes back as it is,
        /// and nothing is cooked: give it a BoxCollider, as
        /// <see cref="FractureBurst"/> does.
        /// </summary>
        public static Mesh BuildAndBakeColliderMesh(Mesh source)
        {
            var result = WithoutDoubleCorners(source);
            if (result.vertexCount <= MAX_HULL_CORNERS)
            {
                // Unity 6000.3 replaced the int-instanceID overload of BakeMesh
                // with an EntityId overload. Before 6000.2 there is no
                // GetEntityId(), and in 6000.6 GetInstanceID() is an error.
#if UNITY_6000_3_OR_NEWER
                UnityEngine.Physics.BakeMesh(result.GetEntityId(), convex: true);
#else
                UnityEngine.Physics.BakeMesh(result.GetInstanceID(), convex: true);
#endif
            }
            return result;
        }

        /// <summary>
        /// The visible mesh has the corners of each cut twice, so that the cut
        /// can have a flat normal of its own. For a collision shape that's the
        /// same corner twice, and twice the work.
        ///
        /// Ends at the first corner too many and returns the source: that piece
        /// takes a BoxCollider, and comparing all of its corners with each
        /// other took longer than the cut itself.
        /// </summary>
        internal static Mesh WithoutDoubleCorners(Mesh source)
        {
            var srcVerts = source.vertices;
            const float epsSq = 1e-8f;
            var unique = new List<Vector3>(MAX_HULL_CORNERS + 1);
            var indexMap = new int[srcVerts.Length];
            for (int i = 0; i < srcVerts.Length; i++)
            {
                Vector3 p = srcVerts[i];
                int found = -1;
                for (int j = 0; j < unique.Count; j++)
                {
                    if ((unique[j] - p).sqrMagnitude < epsSq) { found = j; break; }
                }
                if (found >= 0) { indexMap[i] = found; continue; }

                if (unique.Count == MAX_HULL_CORNERS) return source;
                indexMap[i] = unique.Count;
                unique.Add(p);
            }
            if (unique.Count == srcVerts.Length) return source;   // no doubles (or no corners at all)

            var srcTris = source.triangles;                       // both submeshes in one
            var newTris = new int[srcTris.Length];
            for (int i = 0; i < srcTris.Length; i++) newTris[i] = indexMap[srcTris[i]];

            var result = new Mesh { name = source.name + "_Coll" };
            result.SetVertices(unique);
            result.SetTriangles(newTris, 0);
            return result;
        }

        internal static void StoreResult(int key, CachedData data)
        {
            s_cache[key] = data;
            s_pending.Remove(key);
        }

        /// <summary>Drop every cached bake. Use on scene unload or quality-setting changes.</summary>
        public static void Clear()
        {
            s_cache.Clear();
            s_pending.Clear();
        }

        /// <summary>Drop a single cached bake. Use when the underlying prefab/skin changes.</summary>
        public static void Evict(int key)
        {
            s_cache.Remove(key);
            s_pending.Remove(key);
        }
    }

    /// <summary>
    /// Coroutine driver that processes <see cref="FragmentCache.RequestPreBake"/>
    /// requests at one bake per frame. Internal — the cache spawns this on first
    /// use and parents it under <c>DontDestroyOnLoad</c>.
    /// </summary>
    internal class FragmentCacheWorker : MonoBehaviour
    {
        private struct Request
        {
            public int Key;
            public Mesh SourceMesh;
            public Quaternion MeshRotation;
            public int FragmentCount;
        }

        private readonly Queue<Request> queue = new();
        private bool processing;

        public void Enqueue(int key, Mesh sourceMesh, Quaternion meshRotation, int fragmentCount)
        {
            queue.Enqueue(new Request
            {
                Key = key,
                SourceMesh = sourceMesh,
                MeshRotation = meshRotation,
                FragmentCount = fragmentCount,
            });

            if (!processing)
                StartCoroutine(ProcessQueue());
        }

        private IEnumerator ProcessQueue()
        {
            processing = true;
            while (queue.Count > 0)
            {
                var req = queue.Dequeue();

                // Defer fragmentation to the NEXT frame so the visual
                // creation frame stays light. Without this yield, calling
                // RequestPreBake() during scene load makes the load frame
                // pay the Voronoi cost on top of mesh import + texture
                // upload + animator wiring — visible as a long startup hitch.
                yield return null;

                Vector3 center = req.SourceMesh.bounds.center;
                var fragments = MeshFragmenter.Fragment(req.SourceMesh, req.FragmentCount, center);

                var data = new FragmentCache.CachedData
                {
                    Meshes = new Mesh[fragments.Length],
                    LocalCentroids = new Vector3[fragments.Length],
                    ColliderMeshes = new Mesh[fragments.Length],
                    MeshCenter = center,
                    MeshRotation = req.MeshRotation,
                };

                for (int i = 0; i < fragments.Length; i++)
                {
                    data.Meshes[i] = fragments[i].Mesh;
                    data.LocalCentroids[i] = center + req.MeshRotation * (fragments[i].Centroid - center);
                    // Pre-bake the convex hull collision data on this idle
                    // pre-bake frame instead of paying for it during the
                    // fracture spawn frame. The cooked PhysX shape lives on
                    // the mesh asset; consumers reuse it when assigning to
                    // MeshCollider.sharedMesh.
                    data.ColliderMeshes[i] = FragmentCache.BuildAndBakeColliderMesh(fragments[i].Mesh);
                }

                FragmentCache.StoreResult(req.Key, data);

                // RequestPreBake made this copy. If nothing could be cut, it
                // is the only piece itself.
                if (data.Meshes[0] != req.SourceMesh) Destroy(req.SourceMesh);

                // Yield between items so multiple pre-bakes don't stack
                // into one frame even when the queue has built up.
                if (queue.Count > 0)
                    yield return null;
            }
            processing = false;
        }
    }
}
