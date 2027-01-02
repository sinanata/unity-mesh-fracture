# Unity Mesh Fracture

[![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black?logo=unity&logoColor=white)](https://unity.com)
[![By Exceptionly](https://img.shields.io/badge/by-Exceptionly-FF2A17)](https://exceptionly.com/open-source/unity-mesh-fracture/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Live demo](https://img.shields.io/badge/demo-live-22C55E)](https://open.exceptionly.com/unity-mesh-fracture/)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)
[![Stars](https://img.shields.io/github/stars/sinanata/unity-mesh-fracture?logo=github)](https://github.com/sinanata/unity-mesh-fracture/stargazers)

Drop-in **Voronoi mesh fracturing for Unity URP**. Pure-C# fragmentation, watertight fragments with separate exterior + cap submeshes, optional Unity-physics bouncing, alpha-fade dissolve — and a pre-bake cache (with cooked convex hulls) so the expensive Voronoi step happens at load time, not at the moment of impact. Open-sourced as part of a small giving-back set of Unity tools — alongside the [UI Toolkit design system](https://github.com/sinanata/unity-ui-toolkit-design-system), the [3D-to-sprite baker](https://github.com/sinanata/unity-3d-to-sprite-baker), the [prefab-thumbnail renderer](https://github.com/sinanata/unity-prefab-thumbnail-renderer), and the [cross-platform build orchestrator](https://github.com/sinanata/unity-cross-platform-local-build-orchestrator).

<blockquote>
<a href="https://exceptionly.com/open-source/unity-mesh-fracture/"><img src="docs/exceptionly.png" align="left" width="70" height="70" hspace="12" alt="Exceptionly"></a>
Made by <strong><a href="https://exceptionly.com/">Exceptionly</a></strong>, an indie game studio, for its own games. It comes out of <strong><a href="https://leapoflegends.com/">Leap of Legends</a></strong> (free, with cross-play on <a href="https://store.steampowered.com/app/2269500/">Steam</a>, the <a href="https://apps.apple.com/us/app/leap-of-legends/id6761757484">App Store</a> and <a href="https://play.google.com/store/apps/details?id=com.exceptionly.leapoflegends">Google Play</a>), where characters burst into pieces this way. What it does, what it doesn't and the demo, on one page: <a href="https://exceptionly.com/open-source/unity-mesh-fracture/">exceptionly.com/open-source</a>.
</blockquote>

> **Using an AI coding assistant?** This repo ships an [`AGENTS.md`](AGENTS.md) and an [`llms.txt`](llms.txt) so Copilot, Cursor, Codex, and Claude Code call `MeshFragmenter` / `FragmentCache` / `FractureBurst` correctly instead of guessing.

---

## Contents

- [Demo](#demo)
- [Why this exists](#why-this-exists)
- [Requirements](#requirements)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Architecture](#architecture)
- [What makes this robust](#what-makes-this-robust)
- [When NOT to use this](#when-not-to-use-this)
- [Contributing](#contributing)
- [Credits & support](#credits--support)
- [Licence](#licence)

```
MeshFragmenter.Fragment(mesh, count, center) →  FragmentResult[]   pure C#, zero deps
FragmentCache.RequestPreBake(key, prefab, n)  →  async load-time bake (+ cooked PhysX hulls)
FragmentCache.BakeSynchronous(...)            →  sync bake for loading-screen use
FragmentCache.TryGet(key, out cached)         →  O(1) impact-time lookup
new FractureBurst().Initialize(fragments,…)   →  ballistic + tumble + trail + alpha fade
burst.UseUnityPhysics = true                  →  optional Rigidbody + convex MeshCollider mode
```

## Demo

**[▶ Live WebGL preview](https://open.exceptionly.com/unity-mesh-fracture/)** — eight pedestals, click any object to fracture it, drag right-mouse to orbit, slider to retune fragment count.

[![Unity Mesh Fracture — interactive WebGL preview. Click any object to fracture it, drag right-mouse to orbit, slider to retune fragment count.](docs/screenshots/mesh_fracture_showcase.gif)](https://open.exceptionly.com/unity-mesh-fracture/)

The repo is a complete Unity project — clone, open in Unity 6, press Play. The demo scene auto-spawns:

- 2 primitives (cube, sphere) and 5 [Kenney pirate-kit](https://kenney.nl/assets/pirate-kit) props (barrel, crate, chest, cannon, rocks) for the static-mesh path.
- 1 [Kenney character](https://kenney.nl/assets/animated-characters-1) for a skinned mesh. It's cut ahead of time like the others, so its fragments have the rest pose. For the pose of the moment, take `MeshFragmenter.BakeSkinnedMesh` and cut that, at the cost of cutting on impact.
- **4 sprite destructibles** — Kenney AC2 characters (skater m/f, criminal, cyborg) baked at scene start through the [`unity-3d-to-sprite-baker`](https://github.com/sinanata/unity-3d-to-sprite-baker) submodule and rendered as thin-card meshes. Click any of them to fracture the sprite-card into 2D pieces; each fragment carries a slice of the original atlas UVs, so the burst plays as a sprite shattering rather than 3D fragments. Demonstrates the joint pipeline — same destruction code path as the 3D objects, but the visual is a baked sprite atlas.
- A UI Toolkit overlay (fragment-count slider, explosion-force slider, trails toggle, fracture-all / restore-all buttons, hotkey legend) authored against the [Unity UI Toolkit Design System](https://github.com/sinanata/unity-ui-toolkit-design-system) — same dark token palette, same `.ds-btn` / `.ds-slider` / `.ds-toast` components used in [Leap of Legends](https://leapoflegends.com).

### Cloning this demo project

The demo consumes two sibling Unity packages as git submodules (vendored under `Vendor/`) and links each drop-in folder into `Assets/` via a per-clone OS link. Pure-runtime consumers of the fracturer (the recipe in [Installation](#installation) below) don't need either submodule — only this repo's demo scene does.

```bash
git clone --recurse-submodules https://github.com/sinanata/unity-mesh-fracture
cd unity-mesh-fracture
```

Then create the per-clone links from `Assets/` to the vendored copies:

```powershell
# Windows — directory junctions (no admin / Developer Mode required)
cmd /c mklink /J Assets\DesignSystem Vendor\unity-ui-toolkit-design-system\Assets\DesignSystem
cmd /c mklink /J Assets\SpriteBaker  Vendor\unity-3d-to-sprite-baker\Assets\SpriteBaker
```

```bash
# macOS / Linux — symbolic links
ln -s ../Vendor/unity-ui-toolkit-design-system/Assets/DesignSystem Assets/DesignSystem
ln -s ../Vendor/unity-3d-to-sprite-baker/Assets/SpriteBaker         Assets/SpriteBaker
```

The junctions / symlinks themselves are gitignored; each contributor re-runs the commands after their first clone. Open in Unity 6000.3.8f1 (or compatible) and press Play in `Assets/Demo/Scenes/MeshFractureDemo.unity`.

If you forgot `--recurse-submodules`, run `git submodule update --init --recursive` after the fact, then create the links.

The 4 sprite destructibles are wired in `Assets/Demo/Runtime/SpriteCharacterTarget.cs` (~170 lines) — bakes the Kenney character through the sprite-baker, then displays the atlas on a thin-box mesh that the existing `MeshFragmenter` cuts at click time.

For a minimum-viable example to wire the fracturer into your own scene, read `Assets/MeshFracture/Demo/MeshFractureDemo.cs` — ~140 lines, shows the full pipeline (pre-bake at `Start`, look up at impact, spawn `FractureBurst`).

### Build the WebGL preview locally

The build flow lives in a shared cross-platform orchestrator vendored as a submodule at `Tools/.orchestrator/` — clone with submodules so `Build-Demo.ps1`'s shim resolves:

```powershell
git clone --recurse-submodules https://github.com/sinanata/unity-mesh-fracture
# or, after a plain clone:
git submodule update --init --recursive

copy Tools\Build\config.example.json Tools\Build\config.local.json
# Edit unity.windowsEditorPath if Unity isn't in C:\Program Files\Unity\Hub\Editor\6000.3.8f1\
.\Tools\Build\Build-Demo.ps1 -Serve     # build + serve at http://localhost:3000
.\Tools\Build\Build-Demo.ps1 -Deploy    # build + force-push to gh-pages
```

`Build-Demo.ps1` is a thin shim — the heavy lifting (lockfile cleanup, Burst-AOT auto-retry, live progress, deploy worktree) lives in [`unity-cross-platform-local-build-orchestrator`](https://github.com/sinanata/unity-cross-platform-local-build-orchestrator). See `Tools/Build/README.md` for daily usage and the orchestrator's README for the full reference.

## Why this exists

Mesh fracturing in Unity is a long-tail problem. Asset-store solutions are expensive and over-featured (rigid bodies, joints, multi-stage cracking). What most games actually want is one beat: **character/object explodes into a handful of fragments, fragments fall under gravity, fragments fade and disappear**. Cheap CPU sim by default; opt-in Unity physics when you need fragments to actually bounce off the world. No multi-stage cracking, no joints, no asset-store-style overhead — just convincing chunks.

This repo is that beat, finished:

- **Pure-C# Voronoi fragmenter.** No native libraries, no editor-only restrictions. Runs at edit time, build time, or runtime — your call. The pieces are closed, also those of a mesh with dents or holes.
- **Pre-bake cache.** Voronoi is O(n²) in fragment count and runs entirely on the CPU. Doing the work on a loading screen turns destruction into a cheap mesh swap. The cache also gets the collision shapes ready, so that Unity has nothing to work out on impact.
- **Two-submesh fragments.** Submesh 0 = original surface (keep your character's textured skin). Submesh 1 = cap faces from the cuts (gets a separate "raw interior" material — bone, gore, fresh stone, whatever fits your art direction).
- **Two simulation modes.** Default: CPU ballistic sim with a cheap `y = -1` floor — zero scene interaction, runs anywhere. `UseUnityPhysics = true`: each fragment gets a `Rigidbody` and a collider and bounces off whatever colliders the scene has (ground, pedestals, walls). Pair-wise `IgnoreCollision` between siblings stops the depenetration impulse that would otherwise launch shared-boundary fragments skyward at spawn.
- **Two dissolve trigger modes.** Default time-based: alpha fades over `DissolveDuration` ending at `Lifetime`. Settle-based (`DissolveAfterSettle = true`): fragments come to rest, hold for `SettleHoldDuration`, then fade. If motion never stops, the time-based fallback always fires so chunks fade rather than pop.
- **No custom shader.** Fragments use stock URP/Lit configured at runtime for transparent + Cull Off + ZWrite-on (`MaterialFactory.ConfigureFractureTransparent` — 10 lines, replicates what URP/Lit's editor inspector calls when you flip the Surface dropdown). Fade animates `_BaseColor.a` 1 → 0. Zero `.shader` assets to ship; one Unity validates on every release.
- **Progressive build.** `Initialize` captures inputs and pre-computes per-fragment state, then spawns `BUILD_BATCH_SIZE` fragments per `Update` tick instead of all at once. On a processor slowed down six times, like a cheap phone, the worst frame of an eight-piece burst takes 8 ms that way, and 10 ms without.

What you don't get: multi-stage cracking, sub-fragmentation, persistent debris. If you need those, look at Obi or RayFire. If you need "boom, debris, gone" with optional bounce physics, low per-impact GC, and a clean URP look, you're in the right place.

The measurements behind this, and three checks that work for any cutter: [Why breaking a mesh stutters, and how to cut it on the loading screen](https://exceptionly.com/blog/unity-mesh-fracture-lag-spike/).

## Requirements

| Requirement | Notes |
| --- | --- |
| **Unity 6** (6000.x or newer) | Tested in 6000.3.8f1 and 6000.6.7f1. Written for 6000.0 and later. |
| **URP** (Universal Render Pipeline) | The library configures stock URP/Lit at runtime for transparent + Cull Off. The C# code is pipeline-agnostic — for Built-in / HDRP you only need to wire your own transparent material with a `_BaseColor` alpha that the burst can fade. |
| `com.unity.render-pipelines.universal` | Already present if you started from a URP template. |

No NuGet, no external native libraries. The code has an assembly of its own, `MeshFracture.Runtime`. Scripts without an `.asmdef` see it by themselves. If yours have one, add a reference to it.

## Installation

**From [OpenUPM](https://openupm.com/packages/com.sinanata.meshfracture/):** `openupm add com.sinanata.meshfracture`. New versions then show up in the Package Manager. Its page also has the way without the command line.

**From its Git address:** in the Package Manager, choose *+ > Install package from git URL* and paste this. Paste it again to update.

```
https://github.com/sinanata/unity-mesh-fracture.git?path=/Assets/MeshFracture
```

**Or as a folder.** The repo is a complete Unity project (the demo scene above lives here), but the runtime is **one folder** you drop into `Assets/`:

```
your-unity-project/
└── Assets/
    └── MeshFracture/                    ← drop the whole folder
        ├── package.json
        ├── Runtime/
        │   ├── MeshFracture.Runtime.asmdef
        │   ├── MeshFragmenter.cs
        │   ├── FragmentCache.cs
        │   └── FractureBurst.cs
        └── Demo/
            ├── MeshFracture.Demo.asmdef
            └── MeshFractureDemo.cs      ← single-script "drop on a cube" example
```

`Assets/Demo/` is the WebGL preview scene with the 8 fracturable objects — leave it behind when you copy `Assets/MeshFracture/` into your own project.

**Option A — copy files:**

```powershell
git clone https://github.com/sinanata/unity-mesh-fracture ../mesh-fracture-src
cp -r ../mesh-fracture-src/Assets/MeshFracture Assets/MeshFracture
```

**Option B — git submodule:**

```bash
cd your-unity-project
git submodule add https://github.com/sinanata/unity-mesh-fracture Assets/MeshFracture-src
# Symlink or copy Assets/MeshFracture-src/Assets/MeshFracture → Assets/MeshFracture
```

Unity reimports automatically — no shader assets to compile, no `.mat` GUIDs to migrate.

## Quick start

```csharp
using MeshFracture;
using UnityEngine;

public class DestructibleEnemy : MonoBehaviour
{
    public GameObject characterPrefab;     // The 3D model to fracture
    public Material exteriorMaterial;      // Character's skin material
    public Material interiorMaterial;      // "Raw interior" — gore / bone / wood

    private const int FragmentCount = 8;
    private int bakeKey;

    private void Start()
    {
        // Bake on a loading screen, NOT at gameplay time. Eight pieces of a
        // 1,600-triangle character take about 2 ms on a desktop, and 10 ms
        // on a slow phone.
        bakeKey = characterPrefab.GetHashCode() ^ (FragmentCount * 7919);
        FragmentCache.RequestPreBake(bakeKey, characterPrefab, FragmentCount);
    }

    public void Die()
    {
        // Look up pre-baked fragments. If the bake hasn't finished yet
        // (rare — usually done within one frame of Start), fall back to
        // a smoke puff or particle burst.
        if (!FragmentCache.TryGet(bakeKey, out var cached))
            return;

        // The pieces go where the mesh is, turned as far as it has turned
        // since the bake. Then the mesh itself can hide.
        var body = GetComponentInChildren<Renderer>();
        Quaternion now = body.transform.rotation;
        Quaternion turned = now * Quaternion.Inverse(cached.MeshRotation);
        Vector3 middle = body.transform.position + now * cached.MeshCenter;
        body.enabled = false;

        var fragments = new FragmentResult[cached.Meshes.Length];
        for (int i = 0; i < fragments.Length; i++)
            fragments[i] = new FragmentResult
            {
                Mesh = cached.Meshes[i],
                Centroid = middle + turned * (cached.LocalCentroids[i] - cached.MeshCenter),
            };

        // Spawn the burst. The component handles gravity, tumble, trails,
        // alpha fade, and self-destruction at the lifetime end.
        var burstGO = new GameObject("FractureBurst");
        burstGO.transform.position = middle;
        var burst = burstGO.AddComponent<FractureBurst>();
        // For collision-aware fragments that bounce off the world, also set:
        //   burst.UseUnityPhysics       = true;
        //   burst.PreBakedColliderMeshes = cached.ColliderMeshes;
        //   burst.DissolveAfterSettle   = true;   // fade once chunks come to rest
        burst.Initialize(fragments, exteriorMaterial, interiorMaterial,
            explosionForce: 18f, meshRotation: now);
    }
}
```

That's the entire gameplay-side wiring.

> **Materials must be transparent.** The burst animates `_BaseColor.a` 1 → 0 over `DissolveDuration`; an opaque material renders the alpha at full regardless. Configure your URP/Lit materials for transparent + Cull Off + ZWrite-on at runtime — see `Assets/Demo/Runtime/MaterialFactory.cs::ConfigureFractureTransparent` for the exact recipe (10 lines).

## Architecture

```
MeshFragmenter.cs           ← pure C# Voronoi fracturer (zero deps), watertight cells
FragmentCache.cs            ← async pre-bake worker + cooked convex hulls + lookup
FractureBurst.cs            ← per-fragment lifecycle (CPU sim or Unity physics, alpha fade, trails)
```

The library ships zero `.shader` and zero `.mat` assets — fragment materials are stock URP/Lit configured at runtime. See [Materials section](#materials) below.

### `MeshFragmenter`

```csharp
FragmentResult[] Fragment(Mesh source, int count, Vector3 center);
Mesh BakeSkinnedMesh(SkinnedMeshRenderer smr);
```

The fragmenter generates `count` Voronoi seeds in a jittered grid, then for each seed, iteratively half-space-clips the source mesh against the bisecting planes between that seed and every other. Each surviving cell becomes a fragment with two submeshes: 0 = exterior (original surface, original normals), 1 = cap faces (cut surfaces, flat normals along the cap plane).

**Watertightness contract.** If your mesh is closed, every fragment is closed, too, with the front of each triangle on the outside, and together the fragments have exactly the volume of the whole. We checked that with cubes, rings, stars and the closed models of the demo: 4,000 cuts into 2 to 24 pieces. All but two added up to within 0.0003%. Those two were a chest whose parts run through each other, and they were off by less than 1%.

There is one list of triangles with a submesh tag for each, and everything in it is re-clipped against every plane, caps from earlier planes included. So caps stay sealed where two planes meet inside a cell. Each cut is closed along its own outline. That can be several lines (two legs), a line with a dent (an arm beside the body) or one with a hole (a pipe), and dents and holes stay open. If the source itself has gaps, because somebody deleted faces that nobody sees, they get closed with straight lines. Where such open parts run into each other, as the planks of the demo's crate do, a small flap can stick out now and then.

A fragment keeps only the corners that it uses. So its bounds, its collider and the point it spins around are its own, not those of the whole mesh. Cells with nothing in them are dropped, and if nothing is left at all, the source mesh comes back as a single fragment, so callers don't need null-handling.

It cuts differently each time, because the seeds are random. The cache keeps one result for each key, so everything with the same key breaks the same way.

### `FragmentCache`

```csharp
void RequestPreBake(int key, GameObject modelPrefab, int fragmentCount);
void BakeSynchronous(int key, Mesh sourceMesh, Quaternion rot, int fragmentCount);
bool TryGet(int key, out CachedData data);
void Evict(int key);  void Clear();

struct CachedData {
    Mesh[]      Meshes;          // fragment meshes (visual)
    Mesh[]      ColliderMeshes;  // one per fragment: a cooked hull, or the fragment itself if it takes a box
    Vector3[]   LocalCentroids;  // where each belongs around MeshCenter, already turned by MeshRotation
    Vector3     MeshCenter;      // source bounds center
    Quaternion  MeshRotation;    // source SMR / MeshFilter rotation
}
```

The async path runs one bake per frame on a coroutine — multiple `RequestPreBake` calls during scene load won't stack into one big spike. Reads the prefab's bind-pose `sharedMesh` immediately and multiplies vertices by `lossyScale` so fragments match the in-scene size of the model, not the bind-pose size.

The synchronous path blocks the main thread for the full Voronoi cost. Use it during loading screens when you'd rather pay the time up front and avoid the "bake hasn't finished" branch.

**Collision shapes.** A convex `MeshCollider` holds 255 triangles at most, and a hull around 100 corners stays safely under that. So for a fragment with up to 100 different corners, both paths make a mesh without the double ones (every cut has its corners twice, for the light) and cook it with `Physics.BakeMesh(convex: true)`. A fragment with more corners takes a `BoxCollider` of its own size, and its entry in `ColliderMeshes` is the fragment itself. With eight pieces, the demo's cube, crate and chest get a hull for nearly every piece, its rocks for about half, its character for one to four. The rounder barrel, cannon and sphere take boxes.

### `FractureBurst`

```csharp
void Initialize(FragmentResult[] fragments, Material exterior, Material interior,
                float explosionForce = 18f, float trailWidth = 0.12f,
                Gradient trailGradient = null, Quaternion meshRotation = default);

// Lifetime
float Lifetime = 5f;             // target burst duration; hard safety net at 2× Lifetime
float DissolveDuration = 1f;     // alpha fade window — animates _BaseColor.a 1 → 0

// CPU sim — defaults
Vector3 GravityVector = (0,-25,0); // CPU sim only; physics mode uses Physics.gravity
bool    LockToXY = false;          // CPU sim only — locks Z + tumble for side-on 2D

// Trails
bool EnableTrails = true;          // false = skip TrailRenderer setup (mobile perf)

// Optional Unity physics — fragments get a Rigidbody and a collider
bool  UseUnityPhysics = false;
float Bounciness = 0.35f;
float Friction = 0.5f;
float FragmentMass = 0.5f;

// Optional settle-based dissolve (with time-based fallback at Lifetime - DissolveDuration)
bool  DissolveAfterSettle = false;
float SettleHoldDuration = 1f;

// Optional: cached.ColliderMeshes, one per fragment
Mesh[] PreBakedColliderMeshes;

// Read-only — true once the progressive-build phase finishes
bool IsFullyInitialized { get; }
```

Each fragment is a child GameObject with `MeshFilter` + `MeshRenderer` + (optional) `TrailRenderer` + (physics mode) `Rigidbody` + a collider. The progressive build instantiates `BUILD_BATCH_SIZE` fragments per `Update` tick rather than all at once, so an 8-fragment burst is complete after four frames.

**CPU sim path.** Gravity + tumble integration in a single loop, cheap floor at `y = -1`. Quaternion derivative integration (`q + (½ω·dt) ⊗ q`) keeps tumble stable at high angular velocities without gimbal-lock artefacts. No `Rigidbody`, no `Physics.Simulate`, no scene-wide allocations.

**Unity physics path.** Each fragment gets a `BoxCollider`, or a convex `MeshCollider` if it has no more than 100 corners, plus a `Rigidbody`. Pair-wise `IgnoreCollision` between sibling fragments runs once after the build completes — without it, the depenetration impulse on shared cell boundaries launches half the burst skyward at spawn. Fragments still collide with all non-fragment scene geometry.

The default 5-second lifetime + 1-second dissolve fade matches LoL's "boom, debris, gone" cadence; the WebGL demo bumps these to 12 s + 1.2 s with `DissolveAfterSettle = true` so chunks come to rest before fading. Tune for your game.

### Materials

The library is shader-agnostic: `FractureBurst` only requires that the materials you hand to `Initialize()` expose `_BaseColor` (alpha is animated 1 → 0 over `DissolveDuration`). The recommended path is **stock URP/Lit configured at runtime for transparent + Cull Off + ZWrite-on**. The exact 10-line configuration lives in `Assets/Demo/Runtime/MaterialFactory.cs::ConfigureFractureTransparent`:

```csharp
mat.SetFloat("_Surface",   1f);   // Transparent
mat.SetFloat("_Blend",     0f);   // Alpha
mat.SetFloat("_Cull",      0f);   // Off — both faces render
mat.SetFloat("_ZWrite",    1f);   // ON — closer face wins (see below)
mat.SetFloat("_SrcBlend",  (float)BlendMode.SrcAlpha);
mat.SetFloat("_DstBlend",  (float)BlendMode.OneMinusSrcAlpha);
mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
mat.SetOverrideTag("RenderType", "Transparent");
mat.renderQueue = (int)RenderQueue.Transparent;
```

This replicates what URP/Lit's editor inspector calls when you flip the Surface dropdown to Transparent — but `BaseShaderGUI.SetupMaterialBlendModeAndDepthWriteAndDepthTest` doesn't run for `new Material(shader)` instances, so the per-pass blend state, keyword, and render queue must be set explicitly.

**ZWrite-on in a transparent pass** is non-standard but **load-bearing for the chunk-debris look**. With Cull Off both faces of a fragment rasterize, and ZWrite Off would let "whichever triangle the GPU happened to draw last" win the pixel — that's back-face lighting (unlit interior) about half the time, presenting as the "see-through to interior" symptom on solid chunks. ZWrite On means the depth test selects the closer face regardless of rasterization order.

**Why no custom shader.** An earlier iteration shipped a hand-rolled Lambert + alpha URP shader. Three rounds of WebGL2-specific fixes (texture default binding, shadow-keyword strip, CBUFFER reorder to mirror URP/Unlit) all rendered correctly on D3D11 / Metal / Vulkan and the editor while continuing to render every fragment solid black on WebGL2 in Chrome. Pre-fracture URP/Lit primitives in the SAME build rendered correctly throughout, isolating the bug to the custom shader's HLSL → GLSL ES 3.0 cross-compilation. Stock URP/Lit sidesteps the cross-compiler entirely; the custom shader was removed. The runtime now ships zero `.shader` assets.

## What makes this robust

- **Closed pieces.** Each cut is closed along its own outline, with its dents and holes, and caps from earlier planes are cut again by later ones. The volumes of the pieces add up to the volume of the whole. You can draw them with an ordinary material that hides back faces, and there is no hole to look through.
- **Little work on impact.** All Voronoi allocation happens at bake time. The impact path looks up cached meshes and their collision shapes. On a processor slowed down six times, an 8-fragment burst with full physics takes 8 ms in its worst frame, and cutting it there as well would take 16. Only the very first one after the start takes about 50 ms, because shaders, trails and physics have to get going: let one thing break behind your loading screen, where the camera sees it.
- **Two-submesh fragments.** Most fracture libraries paint the same material on the cuts as on the surface — the result reads as "weird seams". This system gives the cap faces their own submesh + normal, so a character's textured skin and the bloody interior render with the right shader for each.
- **CPU simulation by default; optional Unity physics.** Default mode integrates gravity and tumble on the CPU with a cheap `y = -1` floor — zero scene interaction, no `Rigidbody`, no `Physics.Simulate`. Set `UseUnityPhysics = true` and each fragment gets a collider + `Rigidbody` so chunks bounce off any collider in the scene; pair-wise `IgnoreCollision` handles the depenetration impulse on shared cell boundaries that would otherwise launch half the burst skyward at spawn.
- **Collision shapes before the hit.** `FragmentCache` decides for each fragment while the level loads: a cooked convex hull up to 100 corners, a box beyond that. And `FractureBurst` hands them over in the order that makes Unity take them as they are. A new `MeshCollider` helps itself to the mesh of a `MeshFilter` that's already there, and one that isn't convex yet cooks its mesh the other way first.
- **Settle-aware dissolve with lifetime fallback.** `DissolveAfterSettle = true` waits for every fragment to come to rest for `SettleHoldDuration` before fading. If a fragment never settles (slides off a stage, bounces forever), the time-based fallback at `Lifetime − DissolveDuration` always fires so chunks fade rather than pop. Both paths drive the same `_BaseColor.a` 1 → 0 animation.
- **`AnimationCurve` with linear tangents.** Trails use a noisy width curve with linear in/out tangents. Default smooth tangents would sand the bumps into invisible gentle waves; the verbose tangent setup is what makes trails read as "spurts".
- **Quaternion derivative integration.** Each fragment's CPU-sim rotation integrates as `q + (½ω·dt) ⊗ q` rather than `Quaternion.Euler(angVel * dt)`. Keeps the simulation stable at high angular velocities and avoids gimbal-lock-style artefacts on tumbling fragments.
- **Mobile knob.** `EnableTrails = false` skips the TrailRenderer setup entirely. Combined with `fragmentCount = 3` in your bake, you get a fragmenting effect that runs cleanly on lower-end Android.

The whole runtime is ~2k lines of C# (`MeshFragmenter` + `FragmentCache` + `FractureBurst`) and no shader — small enough to read in one sitting. Half of the comments are documentation of the trade-offs.

## When NOT to use this

- **Heavy stack of breakables.** Each fragment is a separate GameObject with its own MeshFilter + MeshRenderer. Thirty enemies that burst in the same moment are 240 GameObjects within four frames: roughly 5 ms in each of them on a desktop, but 50 ms on a slow phone. For an entire stadium of breakables you'll want a custom indirect-instanced renderer.
- **Re-fracturing fragments.** This is single-stage. The fragments don't break further on impact. Sub-fragmentation requires a CSG-aware fracturer (this one isn't) — try Obi or RayFire.
- **Persistent debris.** The fade-then-destroy lifecycle is the design. `Lifetime` is configurable, but debris that stays on the ground forever needs a different system (LOD, batching, eventual cleanup) — fragments aren't combined, batched, or LOD'd.
- **Prefabs made of several meshes.** `RequestPreBake` reads the first `SkinnedMeshRenderer` in the prefab, or else its first `MeshFilter`. A chest with a separate lid would lose the lid. Make one mesh of them first (`Mesh.CombineMeshes`) and hand it to `BakeSynchronous`, as the demo does in `DemoTarget.ResolveSourceMesh`. The whole outside gets one material.
- **Non-URP pipelines.** The C# is pipeline-agnostic but the runtime material setup is URP-only. For Built-in / HDRP, wire your own transparent + Cull Off material with a `_BaseColor` alpha the burst can drive — the C# fade pass uses `mat.SetColor("_BaseColor", c)` and only assumes that property exists.

## Contributing

Issues and PRs welcome. The whole runtime is small enough to read in one sitting.

Areas where help is especially useful:

- **HDRP / Built-in pipeline support.** Today the runtime material setup targets URP/Lit. An equivalent helper for HDRP/Lit (or a Built-in surface-shader path) would let consumers pick the same fade behaviour without rolling their own — the C# code is pipeline-agnostic, only `MaterialFactory.ConfigureFractureTransparent` needs alternates.
- **More shapes for the tests.** `Assets/Tests/Editor` cuts a cube, a sphere, an L and a ring and adds up the volumes of the pieces (Test Runner, EditMode). If a mesh of yours breaks wrongly, it's the next test.
- **Editor tool that bakes fragments to assets.** Useful for source-controlled determinism and avoiding the runtime bake entirely.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the PR checklist.

## Credits & support

Made by **[Exceptionly](https://exceptionly.com/)** and [Sinan Ata](https://sinanata.com/). We make games, and we [find game developers and AI engineers](https://exceptionly.com/talent/) for other teams. If this saved you time:

- ⭐ Star the repo
- 🎮 Play [Leap of Legends](https://leapoflegends.com/), free: [Steam](https://store.steampowered.com/app/2269500/) · [App Store](https://apps.apple.com/us/app/leap-of-legends/id6761757484) · [Google Play](https://play.google.com/store/apps/details?id=com.exceptionly.leapoflegends)
- 🛰️ Or [Geometry TD](https://geometrytd.com/), tower defense on a starship you fly yourself: [Steam](https://store.steampowered.com/app/2451080/)
- 🐦 Shout out [@sinanata](https://x.com/sinanata)

Coming next: [City'n Stuff](https://cityandstuff.com/), a crime town in Unreal, and [How They Built the Great Wall](https://exceptionly.com/games/how-they-built-the-great-wall/), a comedy about stolen bricks. All our packages: [exceptionly.com/open-source](https://exceptionly.com/open-source/).

## Licence

MIT — see [LICENSE](LICENSE). Free for commercial use. No warranty.

The 3D models in `Assets/Demo/Resources/Models/` are by [Kenney](https://kenney.nl) and licensed under [CC0](https://creativecommons.org/publicdomain/zero/1.0/) — see `Assets/Demo/Resources/Models/CREDITS.txt` for the per-asset attribution. The demo scene is independent of the fracturer; if you only want the runtime, copy `Assets/MeshFracture/` and ignore `Assets/Demo/`.

