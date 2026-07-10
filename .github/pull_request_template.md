## Summary

<!-- What does this PR add or fix? Link any related issue. -->

## Screenshots / clip

<!-- A before/after of the fracture for visual changes. A short clip is ideal for burst / dissolve tweaks. -->

## Checklist

- [ ] Simple demo still works end-to-end (drop `MeshFractureDemo` on a Cube, press Space — fragments fall, fade, and are gone at `Lifetime`).
- [ ] WebGL demo still builds + works (`Tools\Build\Build-Demo.ps1 -Serve`) — click-to-fracture, sliders, fracture-all / restore-all, mobile flip below 768 px.
- [ ] No new `using LeapOfLegends.*` or other product-specific imports.
- [ ] Comments answer *why*, not *what*.
- [ ] If you touched the URP/Lit transparent setup (`MaterialFactory.ConfigureFractureTransparent` or the inline copy in `MeshFractureDemo.cs`): **ZWrite stays ON**. ZWrite Off + Cull Off lets a back-face-lit triangle win the depth race and presents as "see-through to interior" on solid chunks.
- [ ] No new `.shader` assets unless absolutely necessary — the runtime ships zero, and a custom URP shader reintroduces the WebGL2 black-fragment cross-compile bug.
- [ ] `CHANGELOG.md` updated.
- [ ] README updated if the public API or behaviour changed.
