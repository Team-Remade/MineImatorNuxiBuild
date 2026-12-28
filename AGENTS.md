# Agent development instructions

Use this file for development, debugging, testing, and implementation context.
Keep the [README](Readme.md) focused on the app and user-facing feature usage.
Commands below use PowerShell syntax and run from the repository root unless
otherwise noted.

## Build and run

Requirements:

- .NET 11.0 SDK or newer (the app and harness target `net11.0`).
- Python 3.9+ and Vulkan SDK tools (`glslc`, `spirv-opt`, `spirv-val`) to generate portable Vulkan shaders during app builds.
- A C++ compiler (MSVC, GCC, or Clang) for NativeAOT publishing.
- An OpenGL 3.3+ compatible graphics driver and desktop session for the app
  and graphics regression checks.

After cloning, open the repository directory:

```powershell
dotnet restore
dotnet build
dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj
```

The app project enables NativeAOT publishing, embeds `assets`, copies root native
DLLs for non-publish builds, and copies `data` and `mods` into the build output.
Do not remove these resources to work around startup failures. The build requires
`MineImatorSimplyRemade\assets\ffmpeg\win-x64.zip`; if missing, restore the bundled
archive or use [UpdateBundledFfmpeg.ps1](MineImatorSimplyRemade/tools/UpdateBundledFfmpeg.ps1).

Fixed native raster shaders use embedded Vulkan SPIR-V. The app selects them by
the adapted source fingerprint. App builds generate missing or stale raster and
NuxT binaries before embedding them; generated files in
`MineImatorSimplyRemade\assets\shaders\compiled` are ignored by Git. Raster
modules are cached independently by adapted stage source and compiler recipe, so
a small shader edit only recompiles affected stages. NuxT variants are also
reused when their effective preprocessed source is unchanged, including edits in
inactive preprocessor branches. To regenerate manually after editing a native
raster shader or its adapter:

```powershell
dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj -- --bake-raster-shaders .\MineImatorSimplyRemade\assets\shaders\compiled\raster-shaders.zip
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-glsl
```

The raster bake uses Veldrid.SPIRV without creating a graphics context. Custom
native material graphs still specialize and compile on demand. OpenGL compatibility
programs also prepare on first use. NuxT shader outputs retain the two-line
source/binary fingerprint manifest consumed by the runtime; separate build
metadata supports incremental invalidation without changing that format.

Publishing uses the embedded native shaders by default. Set
`-p:SkipShaderPrecompile=false` to also generate the optional driver-specific
OpenGL cache. This runs the hidden-context `ShaderPrecompiler` and requires a
desktop session with OpenGL 3.3+ (4.3+ for NuxT compute). The precompiler safely
dispatches a 1x1 NuxT sample before extracting its compute binary. At runtime,
a compatible compute binary is reused without synthetic warmup or recapture.
A GLSL fallback dispatches once before capturing a replacement.
NuxT is compiled into three feature variants: Basic (no custom graphs),
SurfaceGraphs (surface graphs without fog), and Volumes (all features).
The optional OpenGL cache packages all three; each has a distinct cache key and source fingerprint.
The renderer chooses the smallest compatible variant from the effective scene
materials, including instance overrides, on its first sample and when the scene
changes. Removing graphs or fog switches back to a smaller shared program.
Old published executables and caches must be republished together to use variants.
OpenGL binary loading is driver-defined and may still perform expensive compiler
work; in particular, the full fog variant can still take minutes on some AMD
drivers. More aggressive offline SPIR-V optimization did not remove that delay.
Measured on the RX 7800 XT / AMD 26.11.2 driver, a fresh-process Basic binary
reload takes 0.6-0.7 seconds and its next 1x1 sample takes about 16 ms. A surface
graph's first real render takes about 26 seconds (13 seconds loading its binary).
The first fog render still takes about 14 minutes, including 4.6 minutes loading
the binary; subsequent fog renders take milliseconds. A cache hit or an empty
1x1 warmup therefore does not prove that the driver's first real graph dispatch
will be fast. The full `--nuxt-graphics` check needs a 20-minute deadline on this
driver; a 10-minute run times out during that first fog render.

For focused cache generation, `ShaderPrecompiler` accepts `--compute-only` and
`--compute-variant Basic|SurfaceGraphs|Volumes` alongside `--output`. Normal
publishing omits those filters so the cache contains all raster programs and all
three compute variants.

Veldrid does **not** load that driver-specific compute cache. The portable NuxT
programs are embedded from `assets/shaders/compiled`; the app build invokes the
incremental bake automatically. To regenerate manually or validate the generated
artifacts after changing `nuxt.comp` or its expanded includes, run from the
repository root:

```powershell
python .\MineImatorSimplyRemade\tools\BuildNuxTShaders.py
python .\MineImatorSimplyRemade\tools\BuildNuxTShaders.py --check
```

Regeneration needs the Vulkan SDK (`glslc`, `spirv-opt`, `spirv-val`). `--variant`
limits the build to one feature level. Prefer `--check` for an existing checkout.
`--check` verifies
that the two Vulkan specialization IDs are actually present in the graph modules,
not just that their hashes match. Runtime checks the expanded source and binary
fingerprints before constructing a pipeline.
The shaders use samplerless data textures, a std140 parameter block, a read/write
accumulation buffer and a write-only RGBA8 output. Keep each shader module alive
as long as its pipeline. Each viewport/export owns its accumulation. Vulkan specializes
two 32-bit masks (constant IDs 0/1) to the instruction kinds present in the compiled
graphs; this removes unused nodes before driver code generation. Up to 16 recently
used pipelines share the device's
shader modules. Changing just a graph's values doesn't create a new pipeline.
Unlinked fog outputs have no VM instructions. `ConstantVolumes` removes the
interpreter only when **every** graph uploaded with the scene has zero compiled
instructions; a linked graph uses the general interpreter. BLAS/TLAS data texels
store `(start, count, nextAfterSubtree, rightChild)`: the right subtree threads
to the left, the left to its parent's successor, and each BLAS root terminates
at -1. This preserves the reference hit order without two per-ray traversal stacks.
On the RX 7800 XT, the same linked-density fog scene took 498 s for its first Vulkan
sample with the unspecialized SPIR-V, versus 8.7 s with opcode specialization;
its next sample took 1.2 ms. The full graph test also exercises high mask bits
with Separate XYZ and Path. These are driver- and scene-specific measurements, not
a deadline or a guarantee for graphs that need many instruction types.
The first combined native graph regression with fresh Vulkan shader binaries took
533 s on this machine. A subsequent fresh process with warm driver caches took
14.3 s for the 37 graph/fog cases plus the compute checks. Measure through pixel
readback: command submission and pipeline creation alone do not include all
first-use driver work.

At runtime, the app keeps its own aggregate cache at
`%LOCALAPPDATA%\SimplyRemadeNuxi\shader-cache\<driver fingerprint>\shader-program-cache.bin`.
It checks compatible aggregate entries first, then legacy per-program and packaged entries;
programs compiled from GLSL are added atomically, and stale/corrupt caches are
regenerated as needed. A GLSL-built NuxT compute binary is added only after its
safe warmup dispatch. Drivers without OpenGL program-binary support continue to
compile from GLSL and do not create a binary cache; cache write failures are logged
and are non-fatal.

## Debugging workflow

1. Reproduce with the compatibility OpenGL renderer (`--renderer=opengl`) first. Record the scene, timeline
   position, reproduction steps, and whether the problem affects the viewport,
   camera previews, picking, shadows, or export.
2. Inspect `logs\latest.log` next to the running executable. Startup logging
   mirrors `Console.WriteLine` and `Console.Error` into this file and retains up
   to five `logs\previous-N.log` files. Capture the relevant log before restarting,
   since startup rotates it.
3. Inspect timestamped `crash-reports\crash-yyyyMMdd-HHmmss.log` files next to the
   executable for fatal exceptions and recent log context. Logging and crash
   handling live in [Logger.cs](MineImatorSimplyRemade/src/core/log/Logger.cs) and
   [CrashReporter.cs](MineImatorSimplyRemade/src/core/log/CrashReporter.cs).
4. App-local settings use `%LOCALAPPDATA%\SimplyRemadeNuxi`; the ImGui layout is
   `imgui.ini` there. Preserve user settings and projects when investigating.
5. For performance, use Release builds and the existing
   [FrameProfiler.cs](MineImatorSimplyRemade/src/core/diagnostics/FrameProfiler.cs).
   Its CPU wall-time and allocation sampling is main-thread only; it does not
   measure GPU execution or background cloth solver time.
6. Add focused regression cases to the existing harness for behavior being fixed.
   Run the smallest relevant checks, then broaden only as needed. Report command
   failures and unmet graphics prerequisites explicitly; do not claim graphics
   correctness from CPU tests alone.

## Regression tests

[NxObjectTests](MineImatorSimplyRemade/tools/NxObjectTests/NxObjectTests.csproj)
is a custom executable harness, not a `dotnet test` project. No test adapter is
required. Pass harness options after `--`; build options go before it.
Check [Program.cs](MineImatorSimplyRemade/tools/NxObjectTests/Program.cs) for
additional selectors and their dispatch behavior. Some graphics selectors return
early, so run them separately rather than assuming every combined flag executes.
CPU selectors also filter successively: combining unrelated selectors can execute
zero tests. Run each feature selector separately and check the reported test count.

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --frames
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --mi-import
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --audio
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --audio-playback
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --meshcache
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --meshcache-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --texture-sheets
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --texture-sheets-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --resourcepack-animation-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --backups
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --modifiers
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --world-player
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --world-preview
dotnet run --configuration Release --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --water-terrain-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --effects-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --particles-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --emissive-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --lights-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --transparent-shadows
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --transparent-shadows-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --material-colors
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --material-colors-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-graph
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-graph-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-cache
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-cache-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-cache-graphics "C:\path\to\publish\shader-program-cache.bin"
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-cache-graphics --shader-cache-output ".\MineImatorSimplyRemade\tools\NxObjectTests\bin\Debug\net11.0\shader-cache-regression.bin"
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-cache-graphics ".\MineImatorSimplyRemade\tools\NxObjectTests\bin\Debug\net11.0\shader-cache-regression.bin"
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --block-rotation-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --schematic-placement
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --build-mode
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --build-mode-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --schematic-fixtures
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --rigid-body
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --nuxt
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --nuxt-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --nuxt-area-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --nuxt-optics-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --nuxt-images-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-graph
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shader-graph-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --fluid
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --fluid-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --instancing-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-glsl
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-post-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-overlay-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-picking-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-presentation-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-camera-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-export-graphics
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --veldrid-nuxt-graphics --variant Basic
```

Coverage and prerequisites:

- `--mi-import`: sparse/default-relative poses, cameras/lights/text, constraints,
  modifiers, effect toggles/conversions, builtin model lookup, normal-map formats,
  background aliases, portable resource tracks and meshcache-first scenery.
- `--audio`: imported sound triggers, portable project assets, source/end trims,
  pitch, loop bounds, overlapping clips and exact exported PCM samples.
- `--audio-playback`: FFmpeg and OpenAL; actual decoding, pitch, trimmed playback,
  looping seeks and bounded stopping. For silent checks with OpenAL Soft, set
  `$env:ALSOFT_DRIVERS = 'null'` in the test process.
- `--meshcache-graphics`: OpenGL 3.3; actual cache geometry/UV pixels, cache-only
  `.miobject` scenery and portable archive reload, without stray scene roots.
- `--lights-graphics`: OpenGL 3.3; point/spot specular strength through timeline
  evaluation, light collection and GPU upload, standard/PBR dielectric/metal
  pixels, energy/cone/unlit gating, and exclusion of highlights from diffuse GI.
- `--indirect-lighting`: legacy defaults, validation and project round-trip.
  `--indirect-lighting-graphics` checks actual OpenGL bounce radiance, all three
  GI buffer sizes on an odd-sized target, settings changes, and full-size compositing.
  Also checks custom fill-light spawning, serialization and directional
  illumination in both standard and PBR shading, plus both directional shadow
  slots, rotation invalidation, the caster limit, and opaque/transparent passes.
- `--transparent-shadows`: old-project defaults, project round-trip/reset,
  directional and point shadow-cache invalidation, and a real ImGui checkbox click.
- `--transparent-shadows-graphics`: OpenGL 3.3; disabled depth-only parity,
  zero/partial/full opacity, deterministic neutral coverage, tinted textured
  shadows, alpha masks, overlapping transparent/opaque casters, point/spot maps,
  shader compilation and preview-target resizing.

- `--startup-graphics`: OpenGL 3.3; loading-logo GIF frame pixels, per-frame
  delays, looping, and the startup UI's animated image draw commands.
- `--world-preview`: nonblocking preview polling, cancellation, empty terrain,
  and worker error propagation without a GPU. `--water-terrain-graphics` also
  checks asynchronous terrain geometry/material parity, filter snapshots, and
  full-height tile UI-stage timing with OpenGL 3.3. It also checks water compositing,
  animated wave pixels with wind off, the default material's reflection, and RTX
  water rejection of foreground refraction and out-of-viewport samples. A shallow
  stripe must stay in place as distortion fades out at the shoreline.
- `--wind`: water wind opt-out, terrain/foliage independence, and saved object and
  project settings. `--wind-graphics` checks deformation across color, shadow,
  picking and silhouette passes.
- `--frames`: keyframe import/export, timeline navigation, mouse-anchored zoom,
  interactive playhead-pivot scaling and endpoint stretching, including frame
  bounds, collisions, reversible previews, custom bindings, and undo/redo.
  These checks drive ImGui without a GPU.
- `--camera-spawn`: immediate camera position/rotation properties without cursor
  placement, with work-camera copying enabled and disabled; no GPU required.
- `--armor`: adult/baby mixed armor variants, omitted pieces, custom textures,
  rig preservation, per-piece leather dye/undyed overlay pixels, trim palette
  pixels (including darker matching materials) and persistent generated models.
  `--mi-import` also covers imported armor piece materials, leather dyes and trims.
  `--spawn-preview-graphics`
  also checks the armor editor's left-hand modal preview, exact pixel parity
  with original and spawned armor, and outfit reload with OpenGL 3.3 and the
  application's full asset data. It also checks the Blocks tab's dyed standing
  and wall banner previews, spawning, and restore. Run it with the harness
  output directed to the application bin folder so the full catalog resolves.
- `--backups`: preference defaults/persistence, timed snapshots, retention,
  failure safety, and preservation of unsaved edits without a GPU.
- `--texture-sheets`: import validation, exact rectangular tile pixels and alpha,
  project/object persistence, undo, ImGui controls, and live tile-cut overlays.
- `--texture-sheets-graphics`: OpenGL 3.3; uploaded tile dimensions, pixels, alpha,
  existing material orientation rules, and the dialog's image preview,
  orientation, transparency, and texture cleanup.
- `--resourcepack-animation-graphics`: OpenGL 3.3; incremental pack loading preserves
  existing terrain, item and imported sheet texture handles/pixels; animated
  textures reproduce paused seeks, exact tick boundaries, speed changes, shadow
  signatures, independent asset previews, camera previews and PNG exports.
- `--ctm-graphics`: OpenGL 3.3; loads a synthetic OptiFine-style pack and checks
  tiled block geometry, standard and compact edge tiles, cropped and rotated
  UVs, blockstate rotations, and horizontal/vertical strips. Schematic and world
  preview meshes also check sparse neighbors, concave corners, slab edges,
  texture-based connections, and fallback without the pack. It also checks named
  and path-based tiles, base-texture placeholders, repeat wrapping, and weighted
  random rules for repeated blocks and terrain.
- `--effects-graphics`: OpenGL 3.3 desktop session; real rendered pixels,
  animation/seek reproducibility, emission, and empty-mesh rebuilding.
- `--particles-graphics`: OpenGL 3.3; particle sprite image orientation, textures,
  animation frames, opacity, camera-facing rotation, and block particles.
- `--emissive-graphics`: OpenGL 3.3; auto-emissive source positions in modern and
  legacy schematics, including the terrain format used by world imports.
- `--material-colors`: object/camera color-operation persistence, duplication,
  undo, inheritance, timeline channels, reset defaults, and ImGui controls.
- `--material-colors-graphics`: OpenGL 3.3 and Vulkan; exact RGB/HSV
  operation pixels, stacking/clamping, alpha, PBR parity, previews, and PNG export.
- `--shader-graph`: graph validation, project archive/library roundtrips, duplication, and ImGui socket interactions.
- `--shader-graph-graphics`: OpenGL 3.3 sphere renders for all presets, including
  bump, emission, metallic response, alpha coverage, and disabled-mode parity.
  Supply a PNG path after the flag to save the render contact sheet.
- `--fluid`: deterministic position-based solving, box and scene-mesh collision,
  bounds, validation, and source-generated archive/import/duplication persistence.
- `--fluid-graphics`: OpenGL 3.3; particle and reconstructed surface pixels,
  animation, and backward-seek reproduction.
- `--instancing-graphics`: OpenGL 3.3; instanced scene draws against per-mesh draws
  (exact pixels, merged draw/mesh counts, interleaved meshes staying in scene order, opt-in
  reordering), plus a mutation check that changes every public `Mesh` and `StandardMaterial`
  setting and requires `Mesh.CanInstanceWith` to notice it.
- `--veldrid-glsl`: no GPU; every fixed native raster program has embedded Vulkan SPIR-V matching
  its adapted source fingerprint, and the std140 layout rules hold. It also
  checks conditional shader branches, named uniform blocks and literal-index sampler arrays, and
  runs in the default suite.
- `--veldrid-post-graphics`: OpenGL 3.3 plus Vulkan. Veldrid pixelate against its CPU reference; the scene renderer's
  row order against OpenGL with a lopsided quad (centre pixels cannot catch a vertical flip);
  static geometry buffer reuse and `Mesh.GeometryVersion` invalidation; `VeldridCameraEffects`
  passes for Bloom, Depth of Field, Glow, Lens Dirt, Watermark and the other camera effects against
  production `Viewport.Apply*Pass` methods on the same image; and the sky (procedural, sphere, box)
  and background image against `RenderSky` and `RenderBackgroundPlane` with injected synthetic
  textures. Most effects match within one level; Lens Dirt allows two levels.
  Film grain, FXAA and the star field are allowed a small fraction of outlier pixels because
  their hashes and thresholds round differently between OpenGL and Vulkan. Both paths share one OpenGL
  context, because the application caches compiled programs in statics tied to the context
  that created them. The scene-pass cases compare the live Veldrid viewport with a rendered
  OpenGL camera preview: shadow maps and caster toggles, AO/exclusions, depth and normal
  outlines, reduced-resolution multi-bounce GI, and unclipped HDR highlights.
- `--veldrid-overlay-graphics`: just the editor-overlay pixel comparisons from
  `--veldrid-post-graphics`. Exercises occluded selections and descendants, filtered
  masks, pick-only proxies, skinning, resize, gizmo hover/drag, billboards, all three
  light guides, bones and particle/fluid bounds. Line comparisons allow one pixel of
  rasterizer-dependent displacement and check coverage in both directions.
- `--veldrid-picking-graphics`: compares Vulkan hits, placement positions/normals and
  depth-of-field focus distances with OpenGL. Covers
  alpha masks and hashing, helpers and bones, skinned geometry, combined Array copies,
  viewport edges, ground, point focus and nearest/farthest visible depth.
- `--veldrid-presentation-graphics`: desktop SDL2/OpenGL plus Vulkan. Presents
  real main and detached swapchains and checks the same UI draw data on a readable
  target (swapchain images are not portably readable). Covers clipped images, font
  pixels, native scene orientation, same-handle asset reload/resize, dynamic GL images,
  explicit thumbnail capture (including selection edges), queued editor clicks, native selection/light
  presentation without a scene readback or GL UI import, and runtime recovery. A deliberate bad
  native image ID logs a presentation failure before the OpenGL recovery assertion.
- `--veldrid-camera-graphics`: Vulkan camera screens and preview pixels, stable
  512x512 feeds, feedback, actual dock/pop presentation, preview resize, picking/focus,
  HDR-to-RGBA8 conversion, main thumbnail isolation, native export, GL fallback
  history, and a raster graph export on OpenGL.
  The ordinary native path must not read back a scene or transfer a feed through GL.
- `--veldrid-export-graphics`: native RGB/RGBA row order at odd dimensions, HDR
  conversion, hidden geometry, decoded PNG and two-frame MOV, progressive NuxT
  capture while an independent preview is visible, and native export of graph
  emission. The selector does not need to draw the compatibility GL scene.
- `--veldrid-nuxt-graphics`: no GL oracle or desktop window. Dispatches the packaged
  binaries on each supported device, measures pipeline creation separately from a
  real sample **through GPU readback**, compares Basic with the CPU (including tile boundaries), and checks
  graph image emission and fog radiance. Use `--variant Basic|SurfaceGraphs|Volumes|ConstantVolumes`
  and/or `--backend Vulkan` to limit the run; use `--no-build` after
  building to exclude asset copying and C# compilation from wall time. The existing
  `--nuxt-graphics` checks the **OpenGL** implementation and still exercises its driver.
  Add `--graph-suite` to run the same detailed graph and fog pixel assertions
  directly on the selected native device without loading OpenGL.
- `--block-rotation-graphics`: OpenGL 3.3; button mounting/facing (including legacy
  stone and wooden buttons), trapdoors, both door halves, multipart rotations,
  legacy and modern wood/nether fences, gate alignment, pane connections and
  stained-glass transparency, plus consistent geometry after conversion to
  animatable blocks, rebuilding, and resource-pack reapplication. Checks exterior
  UV corner orientation on all six faces of block models, textured fallback cubes,
  and culled schematic blocks, including authored flips and rotations on models.
  A two-color schematic texture checks rendered left/right orientation on -X,
  -Y, and +Z.
- `--build-mode`: CPU checks for voxel hits, face and distance selection under
  scale, paired bed placement in all four directions, state interactions,
  source-relative grid expansion, bundled legacy
  schematic edits, and ImGui clicks that assign blocks to the active hotbar slot.
  `--build-mode-graphics` requires OpenGL 3.3 and checks uploaded mesh bounds,
  legacy and palette schematic edits, undo/redo, immutable source files, portable
  object reload and empty structures.
- `--schematic-placement`: CPU checks for legacy block IDs/metadata, including
  nether brick fences/stairs, fence-gate orientation, anvil damage/orientation,
  and fire/redstone state.
- `--schematic-fixtures`: CPU audit of every schematic under `data/schematics`;
  parses each file, checks every used legacy or palette block state resolves to a
  bundled blockstate/model, and verifies model texture references and assets.
- `--rigid-body`: no GPU; Jolt falling/resting, determinism, shapes, collision
  collections, kinematic bodies and keyframed handoff, fluid buoyancy/sinking/
  particle displacement, viewport bake playback, staleness, inclusive ranges,
  standalone and coupled fluid bakes, ragdoll joints and handoff, clearing and persistence.
- `--nuxt`: no GPU; NuxT path-tracer environment, intersections, albedo/alpha-mask
  cutouts, emission, diffuse bounces, ambient/directional/point lighting and
  shadows, deterministic samples, settings validation, fog quality settings and
  their project round trip, the app-level renderer preference format, and
  progressive cancellation/reset.
- `--nuxt-graphics`: OpenGL 4.3; compute shader compilation and dispatch, textured
  scene pixels against the CPU reference, progressive accumulation, camera/scene
  resets, empty-scene environment output, and a 200,000-triangle scene whose old
  expanded triangle buffer exceeded 64 MiB. It also traces custom shader graph
  surfaces and fog volumes (glow, absorption/tint, ambient and point-light scattering,
  anisotropy, top cutoff, voxel snapping, Path node windows and fog shadows) and
  compares real radiance values (`NuxTShaderGraphTests.cs`).
- `--nuxt-area-graphics`: OpenGL 4.3; focused Basic-variant area-light footprint,
  soft-edge and CPU pixel-parity checks without running the long fog-heavy suite.
- `--nuxt-optics-graphics`: OpenGL 4.3; focused Basic-variant GPU reflection and
  IOR-1 refraction and animated water scenes whose pixels are compared with the CPU path tracer,
  without running the long fog-heavy `--nuxt-graphics` suite.
  `--nuxt-project "path\to\project.nxProj"`
  restores a supplied project read-only, prepares its NuxT scene and reports one
  GPU sample or a device-limit fallback; run it with the harness output directed
  to the application bin folder so bundled data assets resolve.
- `--shader-graph`: custom shader graph validation, socket values, multi-output
  links, legacy graph upgrades, persistence, canvas/inspector controls for every
  node kind, editor shortcuts, and the Fog Volume Output, Path node, output
  swapping and tracer-side path resolution.
- `--shader-graph-graphics`: OpenGL 3.3; preset pixels, every node kind and
  output on the GPU, Alpha, Time-driven animation, screen-space transmission
  and IOR refraction, and raster fog volume marching (coverage, centre-vs-rim
  thickness, density, emission, an opaque object inside the volume, a camera
  inside it, and noise-driven graphs). Pass a PNG path after the selector to
  write a contact sheet.
- `--nuxt-images-graphics`: OpenGL 4.3; uses the SurfaceGraphs variant to check
  independent Image Texture node RGB and alpha from real pixels. The same
  scene is covered by the full NuxT graphics suite, and `--shader-graph-graphics`
  checks the equivalent raster result.
- `--shader-cache`: built-in shader catalog and include coverage, expanded-source
  fingerprints, driver/source mismatch rejection, malformed/truncated cache
  rejection, non-fatal cache I/O failures, separate variant cache entries, and
  effective scene capabilities through material overrides, discarded geometry,
  shared instances and lighting clones.
- `--shader-cache-graphics`: hidden OpenGL 3.3 context; compiles every built-in
  raster program, checks failed-compile retry and startup warmup reuse, and when
  supported verifies driver-specific binary reload pixel parity and NuxT compute
  binary reload, real dispatch warmup, stale-GL-error isolation and shared-program
  reuse after renderer disposal. It reports compute binary-load and first-sample
  timings. Basic is the default compute variant; pass
  `--shader-cache-variant SurfaceGraphs` or `--shader-cache-variant Volumes`
  to measure a larger variant separately. Add `--shader-cache-output "path\inside\the\repository.bin"` to
  retain a newly generated cache for validation in a second process; the output
  must not already exist. Passing a published cache path checks its active driver
  identity and expanded compute-source fingerprint for the selected variant before dispatch.
  Program-binary checks are skipped on drivers without that OpenGL capability.

NuxT shader graphs and fog volumes:

- `nuxt.comp` defines `GRAPH_COMPUTE` and includes `shader_graph.glsl`, so the viewport
  and the path tracer run one interpreter. In compute mode each graph program is one
  row of the `uShaderGraphData` texture (binding 15) and the per-hit state (graph row,
  bounds, frame, path slots, `uModel`) is set by `BindGraph`. Path polylines follow the
  program rows in the same texture, resampled to `NuxTShaderGraph.PathSamples` points
  by arc length. Material texels are `MaterialStride` (17): the 11 surface texels, then
  graph info, bounds minimum and frame, bounds size, the four path rows, and water wave
  parameters and RTX-style water transmission tint. Raster and compute share `water_waves.glsl`; the CPU tracer mirrors its
  world-space normal calculation in `WaterSurfaceSettings`.
- `NuxTMaterial.ShaderGraph` is a `NuxTShaderGraph`: the compiled program plus bounds,
  time and resolved path points. It compares by content so unchanged scenes keep
  their fingerprint. `Viewport.NuxT.cs` hashes graph identity and followed path points
  in the capture hash, because path edits change no mesh geometry.
- A fog volume is a closed mesh whose graph ends in `FogVolumeOutput`. `Trace` enters
  it on a front-facing hit, ray marches to the next hit on the same instance, and
  treats a back-facing first hit as starting inside. Fog never blocks light itself:
  shadow rays go through `ShadowTransmittance`, which integrates fog with a few
  samples (and is skipped when the Fog shadows setting is off). Voxel size, randomness
  and Top Cutoff are plain node settings because the sample position is snapped to the
  voxel grid before the graph runs. A graph's Path slot is its index in
  `ShaderGraphProgram.PathTargets`, which follows graph evaluation order, not node ids.
  `MaxPaths` bounds the distinct paths so slots fit one texel.
- The CPU tracer ignores graphs and treats fog volumes as invisible; only the GPU
  tracer implements them. Fog quality lives in `NuxTSettings` (and project settings).
- Fog Volume Output's `Clamp` flag is labelled **Ignore Object Scale** and packed as `w` of
  the settings texel (`readShaderGraphVolumeSettings`, now a `vec4`). When set, the raster
  march (`fogEvaluate`) and the tracer (`EvaluateVolumeAt`, `VolumeVoxelCenter`) snap voxels
  on `local * scale` and run the graph with `gGraphPositionScale` set to the per-axis length of
  the `uModel` columns (`graphMatrixScale`), so position-based nodes see world-sized units.
  Object-space `local` still drives edge softness and the top cutoff plane. `Generated`
  coordinates come from `graphGeneratedCoordinates(local, scale)`, which maps the bounds to
  0..1 at scale 1 and otherwise grows outward from the bounds' centre by `scale`, so a
  bigger object shows more of the same pattern (values outside 0..1) instead of stretching
  it; `fogEvaluate` and `EvaluateVolumeAt` also feed it into the UV input, and the Texture
  Coordinate node divides the scale out of its position first. It is a per-axis scale of the
  full object-to-world matrix (parent scale included); shear and rotation are not separated.
  Reset `gGraphPositionScale` to 1 after the call, since the global is shared by every
  graph. `--shader-graph`, `--shader-graph-graphics` and `--nuxt-graphics` render a scaled
  object with and without the option, driven by both Position and Generated coordinates.
- The raster viewport ray marches fog volumes in `simple.frag` (`fogVolumeMarch`),
  using the same `runShaderGraph` and `readShaderGraphVolume` as the tracer.
  `Viewport.RenderDepthOrdered` calls `CaptureFogVolumeInputs` right before each volume:
  it copies the scene depth (`Mesh.FogVolumeSceneDepthTexture`, unit 17) and draws the
  volume into an RGBA32F range texture (`Mesh.FogVolumeRangeTexture`, unit 16) with
  `Mesh.FogVolumeRangePass`. That pass blends with max for red (farthest inward-facing
  surface distance) and min for alpha (nearest outward-facing one), so the march pass can
  draw both faces with no depth test and let exactly one fragment per pixel run: the
  nearest outward-facing surface, or the farthest inward-facing one when the camera is
  inside. It marches from there to the exit or the scene depth, whichever is nearer.
  Winding follows `CullFrontFaces` through `uFogInvertFaces`; the distances are measured
  from `uCameraPosition`, so a pixel's fragments must agree within a tolerance.
- Raster fog is premultiplied: the volume draws with `One / OneMinusSrcAlpha`, writing
  display-encoded in-scattered light and opacity `1 - min(transmittance)`. Coloured
  extinction adds the remainder using the captured backdrop (`uShaderGraphSceneColor`).
  Lighting is ambient plus every directional light (one shadow-map tap per step) and up
  to `FOG_MAX_POINT_LIGHTS` point lights (one shadow-cube tap each), with the phase
  function scaled so an isotropic medium is 1. Step size, step cap and dither are
  constants in `simple.frag`. Fog volumes are excluded from every shadow pass and shadow
  bounds (`Mesh.IsFogVolume`), because the medium would otherwise shadow itself. Draws
  without those inputs (unshaded views, GPUs below 18 texture units) fall back to
  `graphVolumePreview`, a translucent shell. The march reads the range and depth
  textures with unit offsets from `uFogOrigin`, so a viewport with a window offset works.
- The tracer tone maps with `x / (1 + x)` before sRGB encoding, so a radiance of 1
  reads as byte 188. Graphics tests that check graph or fog output should invert both
  (see `NuxTShaderGraphGraphics`). `new NuxTSettings()` zeroes every field; use named
  arguments such as `new NuxTSettings(Samples: 32)` to get the declared defaults.
- The renderer choice is an app preference (`UseNuxTRenderer` in `preferences.json`),
  not a project setting. `Viewport.SetNuxTRenderer` saves it, so tests must set
  `Viewport.UseNuxTRenderer` instead to avoid writing the developer's real preferences.
  Startup reads it before the window exists unless `--renderer=` is passed.

Shader graph nodes are described by `ShaderGraph.Spec`; their numeric kinds are
saved in projects and match the instruction codes in `shader_graph.glsl`. Add
new sockets at the end of a node's input list and keep existing kind values so
saved links stay valid.

Image Texture nodes embed compressed PNG data in the graph. The compiled node
stores its image slot in the first parameter; negative slots distinguish legacy
albedo sampling from a node with no image. Each image reference counts back
from texel 1023 in its graph's program row. Raster stores two RGBA8 pixels per
texel in the remaining rows of the same texture; NuxT references its existing
scene texture pixel atlas instead.

### Camera outline regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --outline
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --outline-graphics
```

CPU checks cover saved settings, independent copies, undo/dirty detection,
timeline interpolation and conditional normal-pass controls. The graphics
selector requires OpenGL 3.3 and checks depth/normal edges, grazing-terrain
slope rejection (including image borders), pixel radius, soft
thresholds, all five blend modes, strength, alpha and preview/PNG export parity.

### Pixelate camera regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --pixelate
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --pixelate-graphics
```

CPU checks cover saved settings, independent copies, undo/dirty detection,
timeline interpolation and the ImGui pixel-size slider. The graphics selector
requires OpenGL 3.3 and verifies exact block sizes, partial image-edge blocks,
whole-pixel rounding, alpha, stacking, fast/high-quality previews and PNG export.

### Motion blur camera regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --motion-blur
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --motion-blur-graphics
```

CPU checks cover shutter-angle persistence, copies, dirty detection, keyframes,
neighboring-pose sampling/restoration, frame-zero forward sampling, camera cuts,
and the ImGui slider. Graphics checks require OpenGL 3.3 and at least one of
Vulkan; they verify camera translation, rotation and zoom, static
and zero-shutter no-ops, determinism, alpha, and native pixel parity.

### Cinematic bars camera regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --cinematic-bars
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --cinematic-bars-graphics
```

CPU checks cover persistence, independent copies, undo/dirty detection, timeline
interpolation, sliders and the color picker. Graphics checks require OpenGL 3.3
and cover exact bar coverage, rotation, offset, color/alpha, stacking, all preview
shading modes (without forcing camera effects), and PNG export.

### Heat distort camera regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --heat-distort
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --heat-distort-graphics
```

CPU checks cover saved settings, independent copies, undo/dirty detection,
timeline interpolation and all three ImGui percentage sliders. Graphics checks
require OpenGL 3.3 and cover displacement, strength/speed/scale, deterministic
seeking, frozen animation, alpha, stacking, previews and PNG export.

### Frame Skip modifier regression checks

Run `--modifiers` with the NxObjectTests harness for stepped transform, imported
rotation, bone bend, Follow Path and camera sampling, independent child tracks,
backward seeking, export/physics sampling, discrete control keys, persistence,
duplication, undo/dirty detection and the actual Frames Per Pose slider.
Frame Skip quantizes an object's keyframe sample time, not the global playhead;
its own controls always sample unquantized timeline time.
It also steps Shake noise and its keyframe-influence envelope, regardless of
modifier order, and saved Cloth playback. Physics solving still advances every
frame. Run `--cloth` for held baked geometry, upload reuse and restoration checks.
Run `--shake-graphics` for held position/rotation/bend pixels, boundary changes
and backward-seek repeatability with OpenGL 3.3.

### Shake modifier regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --modifiers
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --shake-graphics
```

Modifier CPU/ImGui checks cover deterministic transform and bend sampling,
camera/child/Array propagation, model bend limits, keyframe interpolation and
influence, percentage controls, persistence, duplication, undo and dirty detection.
The graphics selector requires OpenGL 3.3 and verifies changed position, rotation
and bend pixels, exact backward-seek repeatability and disabled-pose restoration.
Shake is evaluated before constraints and physics, without changing authored
transforms or bends. Its automatic pattern is keyed by the saved modifier ID.

### Wiggle bone regression checks

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --wiggle
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --wiggle-graphics
```

CPU checks exercise endpoint springs, damping, gravity/wind, connected chains,
sphere contacts, freeze/mute, full-timeline bake persistence, backward seeking,
undo, atomic cancellation/failure, and actual ImGui controls. The graphics selector
requires OpenGL 3.3 and verifies visible bone-mesh pixels, repeatability, and rigid
pose restoration. Bone physics lives in evaluated world transforms, never authored
position/rotation/scale. Bake wiggle before sampling cloth that depends on it.

Mesh collisions use visible evaluated mesh surfaces and the shared collision BVH;
exclude self/descendant meshes and skin palettes driven by those bones. MiBone
bend wiggle uses independent angular springs in editable bend space, preserving
model axes/limits and IK input. Save bend frames alongside world transforms and
include both in the bake memory budget.

### Cloth tests and profiling

```powershell
dotnet run --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --cloth
dotnet run --configuration Release --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --cloth-graphics
```

`--cloth-graphics` checks OpenGL pixels/geometry, exercises bent loader planes,
and reports frame time and allocations for a 32x32 extruded plane. Use
`--configuration Release` before `--project` for representative performance
measurements. CPU checks include dense-scene idle/playback allocation budgets,
saved-bake roundtrips, shuffled-collider BVH locality, and animated bend/skin
collider parity.

For cloth in an existing project, use
`--cloth-project "path\to\project.nxProj"` to restore its saved hierarchy,
pose/groups, and visible colliders, then validate a full-timeline bake and
mesh-area bounds without modifying the project. This needs OpenGL and the
application's full asset data. Have the user close the application before placing
the harness output in its build folder:

```powershell
dotnet run --configuration Release --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -p:OutputPath="<absolute application bin folder>" -p:AppendTargetFrameworkToOutputPath=false -- --cloth-project "path\to\project.nxProj"
```

Replace the placeholder with the actual application output directory. Do not
end the quoted output path with a backslash. Do not overwrite a running app's
build output or modify the supplied project to make this check pass.

## Implementation notes

### UI localization

Add English fallback text for new `text.*` keys to
[en_us.json](MineImatorSimplyRemade/data/languages/en_us.json). Other language
catalogs can omit entries and fall back to English. Use `Localization.Label`
for ImGui widget labels with stable IDs, and `Localization.T` for plain display
text such as tooltips and combo previews.

### Meshcache scenery

`MeshCacheData` reads big-endian QDataStream scalars and little-endian raw
vertex/index arrays. Format 7 uses Zstandard and byte-plane shuffled arrays;
formats 2/4/6 use gzip; format 2 also supports uncompressed input. Single-buffer
format-2 custom meshes have dummy 1x1x1 dimensions, no block atlas, and mesh-local
UVs (often negative). Preserve authored offsets and UVs; do not recenter their
bounding box or resolve UVs as block tiles. Compose `render_world_block`'s legacy
matrix with `temp_update_rot_point`'s default scenery pivot, then convert Z-up to
Y-up. In block units this is `(y - width/2, z, height - x - length/2)`; normals
become `(ny, nz, -nx)`. The reference `matrix_build` transposes its +90-degree Z
rotation. Keep UVs and reflected winding unchanged; do not apply these custom
transforms to block-atlas caches. Later formats already contain Mine-imator's
timeline-axis transform. Preserve centered block units, outward winding, per-tile
UVs and material batches.
Reject incompatible sidecars with a logged schematic fallback.

`tools/ImportMinecraftCharacters/import_characters.py` also generates
`meshcache-atlas.json` from the matching `.midata` texture-slot tables. Do not
reorder these tables or infer slot order from filenames. They contain texture
identifiers and sheet dimensions, not image assets or renderer source.

Run `--meshcache-model-graphics "path\to\model.miobject" "path\to\render.png"`
for the supplied Phainon outfit's actual OpenGL attachment pixels against an
independent raw-cache reference transform, using one body-framed camera for all
three caches. It requires the full application asset data; the PNG is optional.
Run the custom harness with `--meshcache` for CPU decoding, malformed input,
sidecar freshness and asset/archive persistence; run `--meshcache-graphics`
separately for OpenGL pixel/orientation and reload checks. Use
`--meshcache-file "path\to\file.meshcache"` to validate a real file without
modifying it. Imports are bounded to 512 MiB decompressed data and eight million
rendered vertices.

### Greedy 3D extrusion

Unbent opaque 3D planes and items share `GreedyExtrusion`: front/back faces merge
into occupied rectangles, and silhouette edges merge into straight strips.
UVs follow the source texture continuously; side strips keep the perpendicular
coordinate at the source pixel centre. Bent, vertex-edited, inflated and
partially transparent textures keep the old geometry. Cloth restores dense
geometry before group editing, saved-bake validation and sampling so saved
vertex indices stay valid.

Run `--greedy-extrusion-graphics` with the NxObjectTests harness for exact surface
coverage, nearest RGBA samples, winding, alpha holes, cropped rectangular images,
mirror/invert/shape transforms, unchanged bends/vertex edits, cloth topology
restoration, and production OpenGL pixel comparisons from front/back/oblique views.
The graphics check permits at most 0.5% changed pixels, confined to one-pixel
texture/silhouette edges (or one channel level of rounding).
`NX_NO_GREEDY_MESHING=1` disables merging in `--perf-project` for A/B comparisons.
Use identical backend, resolution, frames and `NX_NO_PROFILE=1` for both runs.

### Scene instancing

Consecutive scene-pass meshes with identical geometry and shading state draw as one
`DrawElementsInstanced` call (`Mesh.Instancing.cs`, `Viewport.RenderDepthOrdered`). The
vertex shader reads the model matrix from attributes 5-8 and clip position from `uViewProj`
when `uUseInstancing` is set; everything else comes from the first mesh's uniforms.

- Merging never changes draw order, so blending and depth results stay identical. Meshes
  that are skinned, actively bent (non-zero `GpuBend.Angle`), shape-keyed, cloth, wind
  affected, animated-texture, glint, shader-graph or picking-only stay on per-mesh draws,
  as do scenes with more than `MaxLightsPerMesh` point lights (light selection is per
  mesh position).
- Geometry equality is exact: `GetGeometryShare` hashes the uploaded vertex data and
  confirms it element by element. Material equality is the hand-written
  `Mesh.InstanceStateEquals`. It deliberately avoids reflection, which NativeAOT cannot
  rely on. When you add a public setting to `Mesh` or `StandardMaterial`, add it to that
  method; `--instancing-graphics` fails when a changed setting is not noticed.
- `Mesh.InstancingReorder` (off by default) additionally gathers identical meshes that are
  not neighbours. Moving a mesh across others can change partially transparent parts that
  still write depth, so enable it only for scenes known to be opaque or cutout.
- Per-mesh submission cost dominates large scenes. Instancing removes it only for merged
  runs. Mine-imator character parts with an active bend remain individual draws.

Consecutive OpenGL parts with identical model matrices and shading state can also
join one indexed geometry draw, even when their geometry differs
(`Mesh.GeometryBatching.cs`). This preserves triangle order and leaves the original
meshes available for editing, picking and shadows. Deforming parts stay separate.
The head mesh owns the extra GPU buffers; source identity/order and `GeometryVersion`
invalidate them. Runs are bounded to one million vertices.
`CombinedGeometryDrawCalls` and `CombinedGeometryMeshes` report this separately from
instancing. `--instancing-graphics` checks partial alpha, indexed/non-indexed geometry,
material edits, source removal and upload invalidation.

### Render batch state reuse

Inside `Mesh.BeginRenderBatch`, `Mesh.Render` avoids re-sending state the previous mesh
already left in place. Most of a mesh's roughly 90 uniforms are identical to its
neighbour's, and checking them one by one was the largest per-mesh cost.

- `ApplyMaterialUniforms` is skipped when the mesh's material matches the last mesh drawn
  with the same program: `MaterialStateEquals` (the shared part of `InstanceStateEquals`)
  plus the call inputs that `RenderMeshWithModeOverride` overrides (fog, unlit) and the
  lighting flag. Everything else in that block is a scene-wide static that cannot change
  inside a batch. `uPbrEnabled` is set outside the block because `Render` resets it after
  every draw. Add per-mesh values that are not covered by `MaterialStateEquals` to that
  method, not to the block.
- The batch also tracks the bound program, scene uniform buffer link, vertex array, face
  culling and texture unit 13, and restores the defaults once when it ends. Code that
  changes GL state inside a batch must call `Mesh.InvalidateBatchTextureCache`.
- `Mesh.BatchStateReuse = false` (`NX_NO_STATE_REUSE=1` in `--perf-project`) sends all state
  for every mesh. `--instancing-graphics` renders a mixed-material row both ways and
  requires identical pixels; it fails if a reused value goes stale.
- Shadow passes (`RenderShadowCasters`, `RenderPointShadowCasters`) run in their own
  batch per map or cube face. Each point-light face culls casters against that face's
  frustum.

OpenGL meshes without an enabled custom graph or screen-space optics use the graph-free `simple.*` variant;
enabling a graph selects the full interpreter again. The bodies and lighting remain
shared, but the variants have separate source fingerprints and binary cache keys.
Native shaders already specialize this way. Native material reuse must also match the
actual `VeldridFullscreenPass`, not just the material: individual and instanced
programs have independent uniform and texture state.

### Playback performance

- `--perf-project "path\to\project.nxProj" [frames] [width] [height] [startFrame]` renders
  real frames of a saved project and prints the `FrameProfiler` stage table and counters.
  Build the harness with `-p:IncludeFullHarnessAssets=true` for a representative
  run: its default output contains only a few test assets, so Minecraft textures
  and models may otherwise be missing. This copies the app's `data` into the
  harness output, without writing into the application build folder. Copied files
  persist between builds; use a fresh output directory when assets have been
  removed. Check the loaded version and texture counts in the benchmark log.
  It registers the timeline, marks it as playing and applies each frame's keyframes
  (`Keyframe application` line) before rendering, like playback in the editor. Switches:
  `NX_PAUSED=1` applies the start-frame pose once and holds it while measuring the paused
  scene; it does not repeatedly apply advancing keyframes. `NX_ORBIT=1` rotates the benchmark
  camera by 0.002 radians per frame, including warmup, to measure moving-view rendering.
  `NX_RENDERED=1` renders the Rendered view
  (shadows and lighting passes), `NX_NO_INSTANCING=1`, `NX_REORDER=1` and
  `NX_NO_STATE_REUSE=1` turn individual optimizations off for A/B runs. Use a Release
  build. A bare frame counter without keyframe application hides the animation cost.
  `NX_NO_GEOMETRY_BATCHING=1` and `NX_NO_SHADER_SPECIALIZATION=1` disable the new
  OpenGL geometry and graph-free shader optimizations independently for A/B runs.
  The harness waits for GPU completion but excludes editor UI and presentation;
  its scene FPS is not a guarantee of the full editor's framerate.
- `Timeline.ApplyKeyframeChannels` resolves track owners through one id lookup per call
  (`BuildObjectLookup`, same precedence as `FindObjectById`). Searching the scene for each
  of thousands of tracks made playback cost tracks x objects per frame.
- A keyframe pass defers bend visuals with `MiBoneSceneObject.BeginBendRefreshBatch`, so a
  bone with CPU-bent geometry (extruded 3D planes) rebuilds once per frame instead of once
  per axis. `RegenerateMeshes` disposes the meshes it replaces, and a rebuild is skipped
  while the effective bend angle and the bone's meshes are unchanged. Anything else that
  changes how those meshes are generated must reset `_generatedBendAngle`.
- Shadow maps cannot be reused while the timeline plays or an animation exports
  (`CanReuseShadowMaps`), so the scene signature is not hashed then and the cached map is
  marked invalid.
- Per-frame costs measured on the bundled benchmark project (Release, 1280x720, timeline
  playing): the plain preview takes about 20 ms, and the Rendered view with shadows about
  60 ms, most of it the shadow passes.

Native renderer profiling:

- `--perf-project` also accepts `[capture.png] [vulkan]` after `startFrame`.
  Supply a full capture path inside the repository when selecting a native backend.
  Native runs wait for material preparation, render offscreen without the compatibility
  image bridge, and wait for the selected GPU after each measured frame. OpenGL runs
  use `gl.Finish`. These are scene timings, not window/presentation or editor FPS.
- `NX_GL_BRIDGE=1` measures the compatibility native-to-OpenGL camera path instead.
  `NX_NO_NATIVE_REUSE=1` restores ordinal resource-set pooling and per-draw command-list
  uniform uploads for A/B comparison; it does not disable geometry or light-selection
  caching. Use fresh processes and identical frames, quality and resolution.
- `NX_NO_PROFILE=1` disables per-stage profiler instrumentation while retaining frame
  wall times, GPU completion waits and allocation totals. Use this on all compared
  backends for throughput measurements; native rendering has more instrumented scopes.
- Native uniform snapshots are immutable within a submission. Vulkan host-visible
  dynamic uniform writes are safe only after the previous submission's fence has
  completed; command-list updates inside a draw loop end Vulkan render passes.
  Dynamic evaluated geometry uploads once per submission and shares its buffers across
  shadow faces, the scene and overlays. Do not overwrite it between those passes.
- The viewport validates native geometry batches once using the effective per-object
  fog and texture settings; the draw consumes that validated ordered run. Procedural
  updates gather a full collider snapshot only when a visible, unbaked fluid needs it;
  cloth playback traverses the scene without recursive iterator allocations.
  On the 17,801-mesh project with full assets, a 60-frame paused Vulkan offscreen run
  at 1406x455 measured 46.1 ms before and 44.2 ms after these changes, with main-thread
  allocation falling from 3.45 to 3.03 MB/frame. An orbit run measured 45.7 vs 44.9 ms.
  The still and first orbit captures were byte-identical; these small timings vary and
  exclude editor presentation.
- `--veldrid-post-graphics` checks repeated/changing uniform snapshots, reordered texture
  bindings, exact original/optimized pixels, dynamic buffer reuse, animated skinning,
  backward seeks and resource retirement, in addition to the existing renderer parity
  cases. Allow time for first-use graph/fog shader compilation.

### Look At constraints

Camera forward is local -Z; Mine-imator character and bone faces use local +Z.
Look At reads target positions, so reciprocal aiming is valid. Keep dependencies
on position-writing constraints and on ancestors that can move target origins;
do not make an object's own rotation-only constraint a position dependency.
Camera targets use their evaluated eye position, including pivot displacement.

Run `--copy-constraints` for CPU/ImGui checks, or `--look-at-graphics` with the
NxObjectTests harness for OpenGL 3.3 front-face pixel checks using the bundled
adult armor, baby armor and Steve models.

### Bend IK constraints

`CopyConstraintType.BendIk` is appended at persisted enum value 6. Its desired local
rotation is `Rotation(ownerWorld)^T * Rotation(targetWorld)` using the scale-safe
copy-constraint rotation extraction. The bend matrix is `RotY * RotX * RotZ` of the
editable angles, so the solver seeds both YXZ Euler branches (including the X-over-90
branch) and the current bend, then uses coordinate ascent to maximize rotation trace
inside each enabled axis's limits. Unsupported or constraint-disabled axes stay fixed;
equal-quality solutions prefer the current pose. Inverted storage is converted by
`MiBoneSceneObject`, while solving and limits remain in editable-angle space.

Bend IK has no captured offset. Its Influence blends each solved editable angle with
the bend already produced by the owner's constraint stack; it does not edit authored
channels. The target's evaluated rotation and the owner's inherited bend sources are
job dependencies. MI import maps `BEND_IK_TARGET` as a discrete object reference and
`BEND_IK_INFLUENCE` to the blend channel, and warns that its authored-bend blending
differs from Community Build replacement semantics.

Run `--bend-ik` for CPU solver, limits/axis subsets, influence/reset, dependency,
timeline, ImGui, persistence and import checks; `--copy-constraints` also includes
the Bend IK controls.

### Biome colors

Preset climate and color values are based on the
[Java 26.3 biome data](https://github.com/misode/mcmeta/blob/26.3-summary/data/worldgen/biome/data.json)
and the bundled grass/foliage colormaps.

### Cloth

Preserve the user-facing behavior and limits documented in the README:
cloth is bake-only, never live, and all enabled cloth is solved together.
Failed bakes keep previous saved frames; playback, seeking, and export read
saved frames without running the solver or evaluating colliders.

- Scene animation/colliders are sampled one frame at a time on the UI thread;
  rendering continues while the background worker solves each frame.
- Paused redraws reuse uploaded geometry. Viewport, camera feeds, shadows,
  picking, and export must share the deformation.
- Contacts near pinned vertices bound each particle's correction to penetration
  depth rather than magnifying tiny interpolation weights.
- Dense extruded planes retain full render geometry. Self-contact reuses
  refitted collision trees and padded contact candidates, refreshing them as
  particles move instead of rebuilding and sorting trees every solver iteration.
- During baking, collider collection reuses triangle buffers, caches unchanged
  local bend geometry, and builds bone lookups only for skinned colliders, once
  per model root per sample.
- BVH refits preserve spatially sorted triangle identities; unchanged scene
  colliders reuse their bounds without substep refits. Animated colliders use
  swept bounds and interpolated substeps.
- `ClothColliderCollection` identifies UI-thread sampling costs. The main-thread
  frame profiler does not include background solver time.

Weld and deformation invariants:

- Equal-sized groups share simulated particles, including velocity and collision
  response. Different-sized groups attach extra vertices at interpolated
  positions along the smaller group, preserving the denser edge's detail.
  Matching positions share particles.
- Edge-only groups use normalized mesh/vertex index order, not spatial proximity
  or edge length. **Reverse target order** reverses the correspondence.
- Groups containing selected faces match normalized two-dimensional surface
  coordinates fitted in mesh-local space, independent of object position and
  rotation. They use barycentric attachments to the smaller region's triangles.
  Extra rows outside a triangle extrapolate instead of clamping several vertices
  onto its boundary. Use corresponding surface patches, not closed surfaces or
  overlapping folds. **Reverse target order** flips the region's length direction.
- Region-to-edge welds and region matches that would collapse distinct vertices
  are rejected explicitly. Stretch/bend rest lengths retain authored geometry,
  rather than recording initial weld distortion.
- A single-vertex group welds an edge seam to one point. UV/triangle duplicates
  at exactly coincident source positions are automatically welded.
- Pins overlapping a seam snap-bind to its joined rest pose when baking. Each pin
  follows its object's animation from that joined local-space anchor, rather
  than its original separated position. Animation that pulls joined pinned
  anchors apart is rejected explicitly.
- Cloth operates on source geometry before Array copies and is not inherited
  from parent modifiers. A bent mesh uses its current bend as the initial rest
  shape, retained in baked frames; cloth replaces bend deformation rather than
  bending twice. Disabling cloth restores normal bend rendering.
- Animated collider skinning/bending is sampled on the CPU.

### Rigid bodies (Jolt Physics)

Preserve the README behavior: rigid bodies are bake-only and solved together.
`RigidBodySimulation` is UI-independent; `Viewport.RigidBody.cs` samples each
frame on the UI thread (with `RigidBodyEvaluation.Suspend()` so old bakes don't
feed the authored pose) and solves it on a background task.

- Bakes store object world transforms without pivot. `RigidBodyEvaluation.Apply`
  runs inside `InverseKinematicsSolver.Evaluate` before copy constraints/IK, and
  `SceneObject` gives the override priority over copy transforms, so viewport,
  export, cloth/wiggle sampling and children all see the same motion.
- Simulated poses are deltas: `N_t = B_t * B_0^-1 * N_0`, where `B` is the rigid
  Jolt body frame and `N` the captured object world matrix. This preserves
  scale, shear, mirroring and pivots of the authored transform.
- `RigidBodyBake.Matches` ignores `Animated`, because it is keyframeable for
  animated-to-dynamic handoff; other setting, world or frame-rate changes make
  the bake stale and the authored pose is shown.
- Coupled fluids are initialized at the shared bake start and stepped at their own fixed 60 Hz
  inside physics substeps. Buoyancy uses Jolt's `Body.ApplyBuoyancyImpulse` with
  a water level from `2 * median - floor` of particles in a ring around the body,
  which ignores splashes. Particles are pushed out with exact body-local signed
  distances (hull planes come from Jolt's hull faces); water trapped against the
  fluid domain slides along the wall instead of being clamped back in.
- Ragdolls are model modifiers. The bake captures each bone's evaluated starting
  world transform and bend. Movable Mine-imator bends split into two collision
  bodies with a hinge or a six-axis constraint at the bend pivot; playback fits
  their relative rotation to the model's editable bend axes and limits.
  Children attached to the bent half are jointed to that body. Old tracks without
  bend frames still use their saved handoff bend. Jolt swing/twist joints connect
  bones through their nearest bone ancestor and filter collisions
  between joint neighbours. An excluded bone prunes its entire branch from ragdoll
  bodies, joint creation and collider capture. Saved tracks use model-relative
  hierarchy keys, not scene IDs.
- JoltPhysicsSharp 2.24 binding bugs: `BodyInterface.ApplyBuoyancyImpulse`
  passes the body ID by pointer (always fails) and
  `NarrowPhaseQuery.CollideShape` ignores the query transform. Use the `Body`
  overload and the signed-distance push-out instead. Verify any new binding call
  against joltc behavior with a focused test.
- Windows NativeAOT publishes embed `joltc.dll`. `NativeLibraryBootstrap`
  extracts and loads it but leaves the JoltPhysicsSharp assembly's resolver
  registration to Jolt. The `MagickNativePublishSmoke` executable tests both
  embedded Magick decoding and a Jolt simulation without loose DLLs.

The bundled Windows x64 `joltc.dll` is rebuilt from the wrapper and Jolt
commits recorded in `tools/BuildJoltNative.ps1`. Run that script before building
or publishing the Windows x64 app; rebuilding requires Git, CMake and Visual
Studio C++ Build Tools. From the repository root, run:

```powershell
.\MineImatorSimplyRemade\tools\BuildJoltNative.ps1
```

The script's CMake options disable AVX, AVX2, AVX-512, SSE4, F16C, FMADD,
LZCNT and TZCNT so Jolt uses an SSE2 baseline. The project excludes the NuGet
native asset for Windows x64 and embeds this replacement for NativeAOT publishes.
This changes Jolt's CPU requirement only; it does not guarantee that the .NET
runtime, graphics driver or other bundled native libraries support every older
CPU.

### Procedural 3D effects

Presets share a path -> fractal noise -> branches -> tube geometry pipeline.
The implementation uses original, seed-hashed multiscale displacement, bounded
branching, and parallel-transport tube frames. Stateless timeline evaluation
makes every export frame repeatable.

Geometry is bounded to 128 path segments, 12 tube sides, and 16 single-level
branches (at most 84,168 vertices per effect). Unchanged evaluations reuse their
uploaded mesh; animated changes use the existing mesh-upload pipeline.
The experimental Veldrid renderer can draw the geometry, but retains the
lighting/post-processing limitations below.

Research behind the approach:

- [Conn Buranicz: Procedural Lightning](https://www.connburanicz.com/procedural-lightning)
  describes controllable source/target paths, randomized offsets, branching,
  and procedural strand geometry. Camera-facing ribbons/quads are economical;
  tubes cost more geometry but remain volumetric from every camera angle.
- [Jettelly: Draw Lightning Generators](https://jettelly.com/blog/draw-lightning-generators-procedural-lightning-with-geometry-nodes-in-blender)
  describes curve-driven lightning and reuse of generated curves for other
  procedural structures. This motivates separating path generation from tube
  construction rather than introducing a lightning-only renderer.

The implementation does not embed either source's code or assets.

## Experimental Veldrid scene renderer

Lantern is the default raster renderer. Startup tries Vulkan before falling back
to OpenGL. NuxT is available in the app only with a live Vulkan scene renderer,
not on OpenGL. The low-level OpenGL NuxT regression harness remains available for
shader checks. Explicit API overrides from the repository root:

```powershell
dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj -- --renderer=opengl
dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj -- --renderer=vulkan
```

This is an incremental migration, not a GL-free renderer. Veldrid renders the
main viewport (sky, background image, geometry,
lighting, fog and the camera effects listed below) into an offscreen target and
submits real GPU draw commands. Static, non-deforming mesh buffers persist across
frames and are invalidated by `Mesh.GeometryVersion`; dynamic geometry stays
frame-scoped. The editor draws ImGui and presents on the selected device. Its visible
SDL window has **no client API**; a separate hidden GL window owns the compatibility
context. Use `WindowHandle` for input, placement, docking and title changes;
`GlContextHandle` for current-context calls and camera-window resource sharing.
The startup splash still uses its OpenGL ImGui backend. With native presentation,
the camera pop-out is an ImGui platform window on its own swapchain. Only the OpenGL
presenter creates a separate compatibility `CameraWindow`, lazily on undocking.

What the Veldrid viewport covers:

- Scene: the production `simple.vert`/`simple.frag` shaders render ambient, directional,
  point and spot lighting, fog, wind, PBR/material colours, normal/emission maps, alpha
  masks, text outlines, glint and the end portal. The MRT target includes scene colour,
  GI albedo/radiance and outline normals. The rendered viewport records directional,
  custom fill and point/spot shadows on the selected device, including transparent
  shadow channels. The material shader uses these maps for shadows and subsurface lighting.
- Lighting passes: AO reads scene depth after opaque AO participants and before excluded
  objects and translucency; the AO-only view uses the same mask. World GI uses the scene
  lights; screen-space GI traces the radiance and albedo attachments, ping-pongs HDR
  bounce/filter targets at the project resolution, then composites at full resolution.
  Screen-space mode does not also create proxy lights for emissive surfaces.
- Backdrop (`Viewport.DrawVeldridBackdrop`): the procedural, sphere and box sky and the
  background image, drawn before the geometry with `sky.frag` and `background.frag`.
- Editor overlays (`VeldridSceneRenderer.Overlays.cs`): after post-processing and editor
  meshes, draw light billboards, bone indicators, light guides, emission/domain bounds,
  the selection mask and Sobel edge, then transform gizmos. Depth-tested draws use the
  original scene depth even when post-processing ends on the spare colour texture.
  Selection silhouettes ignore scene depth and use the same poses, cutouts, animation
  and wind as the scene. The native `pick.vert` variant reads already-deformed positions
  and UVs with a compact input layout matching the real offsets and full scene stride.
  Wide light-guide lines use clipped quads
  (two triangles per segment) so they do not depend on device line widths.
  OpenGL and Veldrid consume the same gizmo geometry, colours, visibility and
  selection/instance traversal. Hit testing and the subsequent 2D ImGui overlays stay shared.
- Selection and click-to-place share the OpenGL hierarchy and hit resolution. On Veldrid,
  a depth-tested 3x3 target uses the full viewport shifted to the cursor; hashed cutouts
  keep their full-image coordinates. Read one `R32_Float` texel for an object ID or
  position, or up to nine for a face normal. Focus picks instead sample the rendered
  scene depth before camera effects: fetch the clicked pixel or reduce non-sky depths
  to the nearest/farthest on the GPU. Only one float comes back per focus request.
  The shared lens shader limits its feather to the aperture radius so depth rounding
  cannot blur an in-focus edge when the focus range is zero.
  Native previews pick with their own view/projection, not the main camera's.
  OpenGL fallback frames allocate their GL pick framebuffer on demand.
- Camera effects (`VeldridCameraEffects`, assembled by `Viewport.BuildVeldridEffects` in the
  OpenGL order): transparent-background alpha resolve, colour management, colour correction
  with the camera material, vignette, chromatic aberration, distort, heat distort, FXAA, film
  grain, pixelate, Glow, Motion Blur, Outline, Bloom, Depth of Field, Lens Dirt, watermark and cinematic bars.
  Enabling colour management uses a half-float scene so highlights reach the
  display transform before clipping. Bloom and Depth of Field
  match their production OpenGL passes within two channel levels on the graphics regression;
  watermark texture pixels match within one level.
- A frame switches to the OpenGL scene, with the reason shown above the viewport, for custom
  shader-graph materials and screen-space reflection/refraction (`Viewport.GetVeldridFallbackReason`). Watermark and
  cinematic bars use OpenGL only when the configured watermark image cannot be imported.

The Vulkan scene renderer batches adjacent compatible meshes with identical model matrices
into indexed draws without changing their order. Batch buffers are cached by source identity
and geometry version, and runs are limited to one million vertices. Static, non-deforming
meshes use a compact position/normal/UV vertex layout in both full and fast-preview passes;
other meshes retain the general layout. `CombinedGeometryDrawCalls`,
`CombinedGeometryMeshes` and `VeldridStaticVertexDrawCalls` expose the corresponding work
in the frame profiler.

On a paused copy of the 17,801-mesh / 25,015,584-vertex model, Vulkan preview rendering at
1406x455 on an RX 7800 XT measured 49.6 ms mean, 47.6 ms p50 and 60.5 ms p95 across 95
frames (about 20 FPS), down from 82.2 ms mean before native geometry batching. Repeated
runs varied from 47.3 to 60.3 ms mean, so treat whole-frame timing as approximate. The
captured frame was byte-identical to the pre-optimization baseline. This isolated,
native-offscreen benchmark excludes editor UI and presentation and still does not meet a
30 FPS target. The order-preserving scene-collection path avoids per-object modifier
iterator allocations, builds bone lookup only when a skinned mesh needs it, and skips
bevel reset work unless that object previously had an active Bevel modifier. One
before/after run measured SceneCollection at 6.39 ms / 1,232,640 B and 5.79 ms / 475,656 B
per frame, respectively.

How the port works:

- `VeldridGlslAdapter` rewrites the project's GLSL 3.3 sources (loose uniforms, `sampler2D`,
  named std140 uniform blocks, literal-index sampler arrays, conditional branches, implicit
  locations, `gl_VertexID`) into the Vulkan GLSL that Veldrid.SPIRV compiles. Shader
  bodies stay untouched, so one `.frag` file feeds both renderers until the OpenGL one is
  removed. Loose uniforms become one std140 block, each sampler becomes a texture and sampler
  pair, `bool` uniforms are stored as `uint`, uniform initializers become defaults, sampler
  parameters of helper functions are split into texture and sampler, and identifiers that GLSL
  4.x reserves (`sample`, `filter`, ...) are renamed. Sampler arrays require literal indices and
  share one sampler across their separate texture bindings; interface blocks and sampler arrays
  passed to helper functions are not supported. The live scene pass uses the production
  `simple.*` shaders with shader-graph interpretation disabled, a `SceneData` block and a per-mesh
  writer. Skinned/bent geometry is still CPU-evaluated for this pass; wind remains in the vertex
  shader. Fullscreen passes write a colour-only framebuffer view, including on the return
  leg of ping-pong: sampled depth, GI and normals must not also be draw attachments.
- `VeldridSceneRenderer.Shadows.cs` renders the production caster shaders before main-scene
  geometry, using the same culling, evaluated mesh data and animated UVs. Directional
  and custom fill maps use sampleable depth unless coloured shadows require an RGB target.
  Point/spot lights render radial distances to six faces of a colour cubemap with one
  shared 2D depth buffer. Paused maps have their own Veldrid cache signatures, independent
  of the OpenGL maps. A point slot also checks which light occupies it. OpenGL shadow
  targets are not allocated at main viewport initialization or for an empty caster/light list.
- Veldrid targets are stored in OpenGL row order (row zero is the bottom of the picture). The
  adapter and the scene vertex shader negate clip-space Y when the device's UV origin is
  top-left (`VeldridFullscreenPass.FlipClipY`), and the scene pipelines use the matching front
  face, so `gl_FragCoord`, `texelFetch` and UVs behave as in OpenGL and readback needs no row
  flip. Keep this convention for every new Veldrid target or shader.
- `VeldridFullscreenPass` runs one adapted shader over a target (`Set("uSize", 4f)`,
  `SetTexture("uScene", view, sampler)`), from a vertex-less triangle or from the shared backdrop
  quad. `VeldridPostProcessor` owns the passes, samplers and the ping-pong targets and runs an
  ordered `IVeldridPostEffect` list. `EndFrameNative` returns a borrowed final view (including
  ping-pong results and native mesh overlays) valid until the next frame for that view. Scene
  and UI commands use the same device queue; wait for the scene fence before reusing its
  resources, not for a CPU copy. Staging is allocated only for explicit captures and the
  GL composition path (`EndFrame`). Keep the main viewport's flipped image UVs.
- Pass decoded material/UI pixels through `VeldridTextureAssets.Upload` after binding the
  compatibility GL name. The active device takes a pixel snapshot, uploads it on first
  use, drops the CPU snapshot, and owns the texture/view until replacement or deletion.
  Publish in-place changes (including leaf alpha and file reloads) too. `Delete` defers
  name recycling until queued UI draws finish; use it for the matching owner cleanup.
  OpenGL-only runs create no native snapshots. Unregistered GL render targets and
  plug-in textures are not immutable assets: bridge their current contents
  for the frame. Never persist one of those copies by GL name alone.
- Camera renders share scene geometry and programs, but Main, Preview and Feed have
  independent depth, colour and post-process scratch targets. `FinishFrame` publishes
  each feed to its stable RGBA8 material texture on the GPU, **after** it is no longer
  sampling that texture. A self-reference sees the previous image; cross-references see
  the last completed update in scene traversal order. Native previews, UI and materials
  use device views. A GL consumer synchronizes native-written feeds on demand, and the
  first native consumer uploads any newer GL-written history. Removing the last
  reference retires both the native target and its GL alias after queued UI draws.
- `VeldridImGuiRenderer` handles draw-list offsets, clipping, DPI, atlas create/update/
  destroy and the swapchains of detached editor panels. ImGui IDs above the GL `uint`
  range identify native views; no framebuffer readback is needed to show the scene.
  Selections and gizmos do not force a compatibility copy; the GL watermark tail
  still does. Saving a thumbnail explicitly captures the latest
  native frame. A scene failure leaves native UI presentation alive; a presentation
  failure restores the original GL window/ImGui backend and logs the exception.
  [Veldrid.ImGui](https://www.nuget.org/packages/Veldrid.ImGui/) renders ImGui.NET draw
  data and uses SDL2 integration. It is not a drop-in backend for this editor's
  Hexa.NET.ImGui/SDL2 contexts and does not implement 3D overlays or selection masks.
- `sky.frag` and the directional/point shadow lookups in `simple.frag` use `textureLod(..., 0.0)`
  for their mipmap-less textures. Use explicit levels for lookups inside loops in shaders
  Veldrid must run. Guard graph-only varyings in **both** stages of `simple.*` so their
  interfaces remain compatible across Vulkan shader compilation and pipeline creation.

To port another OpenGL effect: add a builder to `VeldridCameraEffects` that mirrors the OpenGL
pass's settings, skip rules and uniforms; add a case to `VeldridEffectParity`
(`VeldridPostParityTests.cs`) that compares it with the production pass; wire it into
`Viewport.BuildVeldridEffects` (or remove its type from `GetVeldridFallbackReason`); and list new
shaders in `VeldridFullscreenShaders` so the CPU compile check covers them.

Exports have a fourth render destination, not the editor preview. Convert HDR to
RGBA8 before staging, honor mapped row pitch, and reverse rows once when producing
FFmpeg's top-down RGB24/RGBA bytes. The progress panel uses the native export view.
Native NuxT composites straight-alpha coverage over the shaded scene after alpha
resolve and before camera effects. Camera feeds stay raster. Compatibility texture
aliases, raster shader graphs, screen-space optics, raster fog volumes, and the SDL2
platform backend remain.
Native presentation is not a claim that the whole editor is GL-free or faster: GL-only
images still incur transfers. Verify the active backend and transfer counts when testing.
`VeldridPostProcessPipeline`, `VeldridShadowPass` and the other unused scaffolding in
`src/core/graphics` predate this port and are not wired in.

## Importing Mine-imator Minecraft assets

Use Python 3.9+ and the matching ZIP and `.midata` files from a local Mine-imator
installation:

```powershell
python .\MineImatorSimplyRemade\tools\ImportMinecraftCharacters\import_characters.py "D:\path\to\Data\Minecraft\26.3.zip"
```

Existing models (including their texture manifests), textures, and animation
loops are skipped by default. This preserves customized or manually moved
assets under `characters/vanilla`.

Use `--replace-existing` to regenerate existing archive models and manifests
and replace shared textures and loops. This intentionally replaces custom edits
to matching assets; it does not move or delete unrelated files. Do not use it
without approval to replace those edits.

Add `--check` for a read-only check of assets that would be imported. Combine it
with `--replace-existing` to compare existing assets against generated output
too; customized models may intentionally fail that comparison.
