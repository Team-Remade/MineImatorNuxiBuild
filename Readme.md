# Mine Imator Nuxi

For all your Minecraft animation needs!

For development setup, debugging, regression tests, and implementation notes,
see [AGENTS.md](AGENTS.md).

## Editing multiple objects

In Local transform mode, the gizmo sits at the selection center and shows the
first selected object's axes. Drag an axis or plane to apply that edit in each
selected object's own local space. Free movement still moves the selection
together.

The Properties panel shows controls for the first selected object. Shared
transform, appearance, material and light edits apply to all compatible
objects in the selection. Object-specific controls such as names, modifiers
and camera effect stacks still edit the first selected object.

## Lights

Add **Area Light** from the **Light** section of the Spawn menu. Its guide shows
the rectangular beam along local **+Z**; rotate it to aim, then set **Area Width**,
**Area Height**, and **Range** in the Properties panel. The beam has soft rectangular
edges, stays parallel through its range, and supports the fill-light shadow toggle
in Lantern's OpenGL and Vulkan rendered views and in NuxT. Setting either area
dimension to zero disables its illumination.

## Viewport renderers

Open the renderer dropdown in the main viewport toolbar to switch between the
**Lantern**, the default raster renderer, and **NuxT**, an experimental progressive path tracer.
NuxT uses the Vulkan compute device and is unavailable on OpenGL. If native GPU
tracing fails, the status reports the fallback to CPU tracing. The same **Renderer** choice is
at the top of **Properties > Render Settings**. It is saved with your app
preferences rather than the project, so the renderer you pick is used for every
project and every later session. Start directly in NuxT for one session with
`dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj -- --renderer=nuxt`
(or force OpenGL with `--renderer=opengl`); without the flag the saved choice is used.
Startup tries Vulkan, then uses OpenGL as the compatibility fallback when the
native backend cannot initialize. A saved NuxT choice does not enable path
tracing on that fallback.

To override Lantern's automatic backend, launch with `--renderer=vulkan`.
The backend label above the viewport shows which renderer drew the scene. The
**Rendered** view supports shadow maps (including tinted
shadows), ambient occlusion, indirect lighting, and camera effects including Outline.
In raster mode, custom shader graphs and screen-space reflection/refraction still switch the scene to
OpenGL. With either Veldrid option, the main editor and detached ImGui panels present
through native swapchains. Ordinary scene frames stay on the GPU; decoded material
textures are reused until they change. Turning on **Overlays** keeps the main
viewport on the GPU: selection outlines, transform handles, light and bone guides,
and particle/fluid bounds are drawn after camera effects. Clicking to select or place an
object in the main viewport uses the same backend that drew the scene. The camera's
depth-of-field focus tools read the rendered depth without copying the viewport image.
For responsiveness, Vulkan's non-rendered shaded preview uses simplified ambient
and single-directional lighting; it omits PBR, point/custom-fill lighting, shadows,
subsurface scattering, glint, and default-water waves. Rendered views are unchanged.
Live camera textures and the camera preview now use Veldrid too. Popping the
preview out opens a native swapchain; resizing it doesn't disturb the main view.
A camera can film a screen showing its own last completed image. Camera feeds
keep camera effects but omit editor overlays and the project watermark.

Add **Motion Blur** to a camera's effect stack and animate its **Shutter Angle**
(0–360°) to blur camera translation, rotation, and zoom. This is a camera-only
effect: independently moving objects are not motion-blurred. It uses a neighboring
timeline pose, so seeking and repeated renders are deterministic; camera cuts are
not blended. It applies to combined rendered views, rendered camera previews and
feeds, and image/video exports.

Image and video exports use the selected backend too. They render the output
camera at the requested size, without editor overlays, and preserve transparency
for formats that support it. Choose **NuxT** and **Rendered → Combined** to path
trace on that device. Vulkan loads precompiled SPIR-V and prepares only the
shader nodes needed by the scene.
Drivers can still take time to prepare a new graph or fog pipeline on its first
use. OpenGL is still needed for unsupported raster materials and
the startup splash; the editor uses SDL2 for windowing and input.

Open **Properties > Render Settings > NuxT Path Tracer** to adjust samples per
pixel, maximum bounces, render scale, exposure, and the deterministic sampling
seed. These controls are saved with the project. The viewport displays progress
as samples accumulate; camera, scene, timeline, or setting changes restart the
render. Lower the render scale or sample count for faster feedback.

The **Fog Volumes** group in the same section sets the quality of volumetric fog:
**Step size** (blocks between samples while marching through fog), **Max steps**
(cap per pass through one volume; large volumes use bigger steps instead),
**Light samples** (steps per pass that sample a light; 0 lights fog with ambient
light only) and **Fog shadows** (fog dims the light that reaches surfaces and
other fog). Smaller steps and more light samples are smoother but slower. These
are saved with the project.

For raster rendering, open **Properties > Render Settings > Performance** and
enable **Transparent Shadows** to let object opacity and texture alpha affect
shadows, with material color tinting the light that passes through (for example,
colored stained glass). The option is off by default and adds shadow-map memory
and rendering work; it affects directional, area, and point/spot shadows in both raster backends, while
NuxT continues to trace material transparency independently.

Enable **Denoiser (Intel Open Image Denoise)** to filter the completed linear HDR
image with OIDN's CPU RT filter. Intermediate progressive samples remain
unfiltered, and the denoiser changes color only; the original ray coverage and
transparent-background alpha are preserved. GPU tracing reads back the finished
accumulation once and filters it off the interactive thread. OIDN is bundled for
Windows x64; if its native runtime cannot be loaded, NuxT keeps the raw render and
reports the denoiser error in the renderer status.

NuxT traces evaluated scene meshes with albedo/alpha-mask and animated textures,
unlit materials, RGB/HSV material color adjustments, approximate diffuse/metal
scattering, emission, reflective and transmissive material bounces, environment
and global ambient/directional lighting, and point/spot and bounded area lights with ray-traced
shadows. Scene preparation is time-sliced and
uses a median-partitioned BVH; GPU scene textures are transferred in bounded
batches to reduce large-scene upload overhead. GPU scene data is subject to the
device's maximum texture dimensions; unsupported sizes or compute failures use
the CPU fallback.

Select **Rendered** mode with the **Combined** pass to use NuxT in the viewport
and rendered camera previews. Raster sky/background remains visible through
primary rays that miss the NuxT geometry, and the raster camera effects and
editor overlays are applied after the path-traced layer. Other viewport modes,
diagnostic passes, and live camera feeds stay on the raster renderer. PNG and
animation exports wait for scene preparation and all configured samples, and
render at the requested output dimensions rather than the interactive render
scale, up to the renderer's 8,388,608-pixel and device texture limits.

### Custom shader graphs and fog volumes in NuxT

When a material has an enabled custom shader graph, the GPU path tracer runs the
same node graph at every hit. A **Principled Material Output** drives base color,
roughness, metallic, emission (with strength), alpha, transmission with IOR
refraction, reflection, specular response, and bump height (which perturbs the
shading normal). **Refraction Depth** affects the raster viewport's screen-space
refraction only; NuxT traces rays through the scene instead. Time, texture,
procedural and coordinate nodes work, so animated graphs follow the timeline.

The regular **Properties > Material > Surface** controls also provide **Reflection**,
**Transmission**, **Index of Refraction**, **Specular**, and **Refraction Depth**
for the base material. OpenGL captures the scene already drawn for screen-space
reflection/refraction, so it cannot reflect off-screen objects or geometry that
has not yet been drawn. NuxT uses scene-wide ray-traced reflection and refraction.

The **Principled Material Output** adds **Reflection** and **Displacement** sockets.
Reflection is available in both OpenGL and NuxT. Displacement evaluates the graph
per vertex in the OpenGL raster pass and updates its shading normal; use a mesh
with enough vertices for fine detail. It does not currently deform NuxT's ray
tracing geometry or the separate shadow/picking passes.

To turn an object into a fog volume, open its shader graph and choose
**Add > Output > Fog Volume Output** (this replaces the material output and drops its
links) or use the **Fog Volume** starter graph. Use a closed mesh such as a cube or
sphere; the volume fills its interior.

- **Color** and **Extinction Color** set the scattered color and the tint of the
  light that gets absorbed. **Density** is a percentage that can be driven by a
  texture or any procedural node. **Scattering**, **Absorption** and **Anisotropy**
  (negative scatters backwards, positive forwards) shape how light moves through it.
- **Edge Softness** fades the fog near the surface it enters and leaves, and below
  the top cutoff. **Emission Color** and **Emission Strength** make fog glow.
- **Voxel Size** snaps density to a grid in the object's space (0 keeps it smooth),
  **Voxel Size Randomness** merges neighboring voxels into larger ones, and
  **Top Cutoff** removes everything above that percentage of the volume's height.
- **Ignore Object Scale** (a checkbox on the output node, off by default) stops the
  object's scale from stretching the fog's pattern. The voxel grid and the graph's
  **Position**, **Object** and noise coordinates are then measured in world blocks along
  the object's axes, so scaling the object up or down reveals more or less of the same
  fog instead of resizing it. Voxel Size is also in world blocks. **Generated**
  coordinates keep their 0 to 1 range across the object's bounds at its original size,
  but grow outward from the centre of those bounds as the object scales, so a bigger
  object shows more of the same pattern around the edges (values below 0 and above 1)
  instead of stretching it. **Edge Softness** and **Top Cutoff** still follow the
  object's shape, and parent scale counts as part of the object's scale. Without the
  option, a larger object gets larger clouds.
- **Path Visibility** takes a **Path** node. Choose a Path object in the node, set
  its **Radius**, **Falloff**, **Start** and **End**, and link its **Visibility**
  output; the fog is only visible near that section of the path, so it can follow
  an animated path. A graph can follow up to 4 different paths, and a path that is
  missing from the scene leaves the whole volume visible.

The OpenGL **Rendered** view ray marches fog volumes too, so they show up without
switching to NuxT. Each volume is marched from where the camera ray enters it (or
from the camera when it is inside) to where it leaves or reaches opaque geometry,
using the same graph, density, voxel and Edge Softness settings. It is lit by ambient
light, the sun and fill lights (with the directional shadow map) and up to 8 point
lights (with their shadows), and fog never casts shadows itself. The raster march uses
a fixed quarter-block step of at most 64 steps with a per-pixel dither, instead of the
NuxT Fog Volumes quality settings, and it is an approximation: a concave mesh fills the
span between its first entry and last exit, and Path nodes treat every point as on the
path. Views that cannot capture the scene behind the volume (for example unshaded
views) fall back to a translucent preview. Fog volumes and custom shader graphs are
only traced on the GPU: the CPU fallback renders those materials with their standard
settings and skips fog.

NuxT is still experimental: blended/translucent surface materials are approximated
and several material and post-processing details can differ from Lantern.
Lantern remains the default renderer.

## Home screen splash artwork

Replace `MineImatorSimplyRemade\data\splashes\splash.png` to customize the home
screen artwork. Use a 1280×720 PNG (16:9) for the best fit; the splash is displayed
in a responsive 16:9 area up to 640×360 UI units. Images with other aspect ratios
are center-cropped to fit without distortion.

## Importing Minecraft worlds

Open the **Import from world** panel, choose a save and dimension, and select the
terrain bounds to import. Selections can contain up to 128 million blocks, with
each horizontal dimension limited to 4096 blocks. Large selections require
substantial memory and can take a long time to read, filter, preview and build;
the actual practical limit depends on available memory and terrain complexity.

## Wiggle bones

Select a bone and open **Properties > Wiggle Bones**. The Blender Wiggle 2-inspired
panel groups **Scene**, **Armature**, and **Bone** controls. Enable the bone, then
play the timeline to preview secondary motion without changing authored keyframes.

- **Head** and **Tail** each have mass, stiffness, damping, gravity/wind multipliers,
  and allowed stretch/compression. Higher stiffness follows the animated pose more
  closely; damping reduces oscillation. Existing bone endpoints include bend.
  Otherwise set **Tail Offset** in pixels (16 pixels = one block).
- MiBones with a bend joint also expose **Bend > Enabled**, with independent
  mass, stiffness, damping and gravity/wind settings. Bend follows animated
  angles and responds to driver acceleration without editing bend keyframes.
  Model axes/angle limits are respected. Bend is off by default and can be used
  independently of Head/Tail; saved bakes include its evaluated angles.
- **Connect head to parent tail** snaps a child to an enabled wiggle parent's tail
  and replaces head dynamics. **Chain** lets that child pull the parent's tail.
  Leave connection off for model parts attached somewhere other than the parent tip.
- Scene controls include gravity, quality, preroll, and continuing live physics
  across playback loops. Configure wind under the environment's **Wind** section.
  **Mute** restores authored motion; **Freeze** holds the evaluated world pose.
  Copy settings to selected bones or restore bone defaults from the same panel.
- Enable **Collisions** on the bone. Select a collider object, then enable
  **Wiggle Bones > Object Sphere Collider** and set its radius/local offset.
  Invisible collider spheres follow animation and scale. Bone head/tail spheres
  respond with friction and bounce. Alternatively, enable **Mesh Collisions**
  to use visible scene mesh surfaces, including animated bend/skinning, shape
  keys, saved cloth geometry and Array copies, without adding sphere colliders.
  The toggles are independent and share radius, friction and bounce.
  Collision affects enabled Head/Tail endpoints, not the entire bone or Bend
  joint; very fast moving surfaces may tunnel.
  Colliders attached to a bone or its descendants do not collide with that bone.
  Skinned meshes driven by that bone or its descendants are also excluded.
- **Bake All Wiggle Bones** pauses playback and saves all active bones together
  over the inclusive bake range. The default is frame 0 through the timeline end.
  Bones use their authored pose before the range and hold the last baked pose after it.
  A cancellable modal shows progress and
  prevents editing during sampling. Failed/cancelled bakes retain previous poses.
  A current saved bake provides exact repeatable scrubbing, camera previews, shadows
  and picking, and survives project/object saves and undo.
- Live simulation advances with timeline time, not every viewport redraw.
  Seeking resets unbaked motion; **Reset Live Simulation** restarts it.
  **Clear All Bakes** returns to live preview. Animation exports and cloth or ragdoll
  bakes simulate Wiggle sequentially in temporary, independent job state, so a manual
  Wiggle bake is optional for those operations. A complete current saved bake is reused;
  missing, stale or incomplete saved poses fall back to simulation. Job results do not
  overwrite saved Wiggle bakes. Bake manually when you need exact repeatable scrubbing
  or viewport poses; rebake after animation, hierarchy, wind or collider edits.

Limits: 256 enabled wiggle bones, 200,000 mesh collision triangles and a 64 MiB scene pose cache.
This is an original Blender-inspired implementation, not an addon port.
Baking stores evaluated world transforms, not editable rotation keyframes; bakes
are tied to the sampled scene and must be redone after duplicating/reparenting rigs.

## Cloth modifier

In **Properties > Modifiers > + > Cloth**, enable cloth on an object that owns
a triangle mesh. For useful folds, import a subdivided mesh or increase the
built-in plane's **Subdivisions** in its Properties; the default plane remains
one quad with four vertices. Adjust gravity, damping, stretch/bend stiffness,
collision thickness, substeps and solver iterations.

- Enable **Select cloth vertices** to click or box-select vertices in the main
  viewport. Selection is through the mesh (including hidden vertices). Shift adds,
  Ctrl subtracts; right/middle mouse retain camera controls.
- Create named groups from the selection. **Pin to animated object** anchors a
  group to its source position, following the object's animation. Leave the object
  stationary for fixed world-space pins.
- On another cloth object, create an edge group, then choose the
  first group under **Weld to group**. Equal-sized groups share simulated
  particles, including velocity and collision response. Different-sized groups
  preserve the denser edge's detail. Use **Reverse target order** if needed.
  For groups containing selected faces, use corresponding surface patches,
  not closed surfaces or overlapping folds; do not weld a surface group to an
  edge group. A single-vertex group welds an edge seam to one point.
  Both panel tops can remain pinned. Animate joined panels together; animation
  that pulls their pinned anchors apart is rejected explicitly.
- Scene-mesh contact and cloth self-contact (vertex/triangle and edge/edge) are
  enabled by default. Hidden/non-rendering objects and editor helpers do not
  collide. Cloth objects interact through self-collision. Raise substeps and
  thickness for fast motion or thin geometry; this is an approximate position-based
  solver, not a guarantee against tunneling under arbitrary motion.
- Cloth **never simulates live**. In the Cloth modifier settings, click **Bake
  cloth** to solve all enabled cloth together over the selected range (including
  pins, seams and animated colliders). Baking pauses playback and
  runs the solver on a background worker with a modal progress bar showing
  completed frames. Rendering continues during the bake.
  The popup prevents scene edits until baking finishes. Failed bakes keep the
  previous saved frames. Until baked, cloth adds no deformation.
  Playback, backward scrubbing and export read saved frames without running the
  solver.
  Bakes are saved with the project, so reopening does not require rebaking.
  **Clear bake** removes all scene cloth bakes and restores source rendering.
  Rebake after editing source geometry, bend, animation, pins, seams or colliders.
  Changes to cloth settings, mesh vertex counts or frame rate reject an outdated
  bake. Set **Bake start frame** and disable **Use timeline end** to set a custom
  inclusive **Bake end frame**. Cloth uses source geometry before the range and
  holds its last baked deformation after it. Scene edits do not
  silently start a new simulation. The frame-position cache is limited to 256 MiB
  per scene; reduce the timeline length or cloth vertex count if necessary.
  The viewport, camera feeds, shadows, picking and export share the deformation.
  Settings/groups survive project saves, object archives, duplication and undo.

Cloth is not inherited from parent modifiers. Disabling cloth restores normal
bend rendering. Cloth cannot coexist on the same
mesh with skinning, shape keys, shader wind or camera-facing/item-animation transforms. Animated
colliders can be skinned or bent. Changing topology requires reselecting groups.
Limits are 12,000 cloth source vertices per scene, 256 groups
per modifier, and 200,000 visible collider triangles. Invalid setups are reported
in the modifier panel rather than partially simulated.

## Particle physics and follow-up effects

Open **Properties > Particles > Types** on a preset spawner. Turn on **Rigid
Body** for the types that should collide with the scene, such as blocks in a
burst. Leave it off for smoke or other particles that should use their normal
motion. Rigid particles use the project's gravity and bounce against visible
scene geometry without pushing it or colliding with each other. Blocks use box
colliders and sprites use spheres, sized at birth. Scene collisions replace the
preset's bounding-box collision for that type; they do not require a bake.

Set **Spawn on destroy** to another preset spawner to play its effect at the
particle's last position. Leave **Emitting** off on the target if it is only a
template. A burst plays once; a continuous effect emits for the configured
**Follow-up emission (seconds)**. For rain, enable **Destroy on scene contact**
on the rigid raindrop type and select a splash spawner. The splash starts at
the contact point. Lifetime, animation, and fade deaths can also trigger
follow-ups, but particle-limit eviction and resets do not.

Follow-ups use the target's preset, not its scene transform, path, or attractor.
They share the original spawner's particle limit and can chain up to four levels.
Scene collision is limited to 200,000 visible triangles; hide unused geometry
if the spawner reports that the limit was exceeded.
Rigid particles use the scene pose evaluated for each update; jumping directly
to a time does not replay intermediate poses of animated colliders.

### Terrain debris bursts

1. Select an imported voxel schematic and move the playhead to the impact
   frame. Open **Properties > Terrain Debris**.
2. Choose **Box**, **Ellipsoid** (equal extents make a sphere), or **Cylinder**
   (along the schematic's Y axis). Enable **Edit Bounds in Viewport**, then
   drag the white center handle to move the area or the colored face handles
   to resize it. Handles snap to blocks. You can also enter the first and
   last block coordinates directly, starting at `(0, 0, 0)` at the minimum
   corner. Curved shapes select blocks whose centers lie inside the outline.
3. Set the launch speed and click **Create Debris Burst**. At the impact frame,
   the intact terrain is hidden, the cutout takes its place, and the selected
   blocks fly up and outward. The source schematic file is not changed.

The effect uses one rigid particle per selected non-air block, up to 256 or the
project's per-spawner limit, whichever is lower. Debris lasts ten seconds and
collides with visible terrain, not with other particles. Use an unanimated,
untiled schematic at the scene root with positive uniform scale. Create one
burst per schematic instance. Mesh caches,
embedded models, and blocks without a supported single-block model (including
liquids) cannot be extracted. The burst and its keyframes are saved with the
project. To retime it, move the spawner's **Emitting** impact key and both
terrain **Visible** impact keys together. Select the spawner to adjust its
launch speed after creation. To reshape an existing burst, select its spawner,
choose **Edit Bounds in Viewport**, then **Apply Bounds**. This rebuilds both
the cutout and the particle layout without changing the impact keys; **Cancel**
leaves the burst as it was.

## Rigid body physics

Rigid bodies are simulated with [Jolt Physics](https://github.com/jrouwe/JoltPhysics)
and work like Blender's Rigid Body physics. Add **Properties > Modifiers > + >
Rigid Body** to any object with geometry:

- **Type**: *Active* bodies are simulated; *Passive* bodies are static
  colliders (floors, walls, containers).
- **Animated**: the body follows its keyframed animation and pushes other
  bodies. Keyframe **Animated** off on an active body to hand it over to physics;
  it keeps its animated momentum (for example, a thrown object).
- **Mass** (kg), **Friction**, **Bounciness**, **Linear/Angular damping**,
  **Enable deactivation** (let resting bodies sleep) and **Continuous collision**
  (prevents small, fast bodies from tunneling through thin colliders).
- **Shape**: Box, Sphere, Capsule, Cylinder (along the object's Y axis),
  Convex Hull (default) or Mesh. Mesh is only available for passive bodies; use
  Convex Hull for active ones. Flat sources such as planes fall back to a thin
  box. The shape is built from the object's visible meshes and, with **Include
  child meshes**, from children that don't have their own rigid body.
- **Collision margin** (px) and 16 **Collision collections**: bodies collide only
  when they share a collection.

The **Rigid Body World** section (shown in every Rigid Body modifier) holds
scene-wide gravity, speed, substeps per frame, solver iterations and the
simulation start frame. Before the start frame bodies follow their animation;
the start frame is the initial state.

Like cloth, rigid bodies **never simulate live**. Click **Bake physics** to
solve all enabled bodies and ragdolls together with visible fluids. The end frame
is inclusive and defaults to the timeline end. Disable **Use timeline end** in
**Rigid Body World** to set it explicitly. Playback holds the last simulated
frame after the range.
Playback, scrubbing and export read the saved transforms, which replace the
object's animation, parenting and constraints; children follow their simulated
parent. Authored keyframes are never modified. Bakes are saved with the project.
Changing a body's settings, the world settings or the frame rate shows the
authored pose until you rebake; **Free bake** removes all rigid body and coupled
fluid bakes.

To make a batch of independent bodies, set up the material and **Rigid Body**
modifier on one object, then add one or more **Array** modifiers. At the frame
with the layout you want, click **Properties > Modifiers > Apply Arrays**.
The displayed copies become separate objects with the same material and
rigid-body settings. Their starting transforms come from that frame, not
from copied transform keyframes. The original keeps its animation unless
the Array moved its first instance (for example, onto a path). Then click
**Bake physics** to simulate the new bodies together. If the source
already has a physics bake, free it before applying the Arrays.

### Ragdoll animations

On a rigged model, open **Modifiers → + → Ragdoll**. Set **Bake start frame** to
the frame where the model should go limp (for example, the impact frame in a
death animation), then click **Bake physics**. The modifier creates collision
shapes and limited joints from the model's bone hierarchy. Add a passive rigid
body to the floor or other scenery you want the model to collide with.
The bake starts from the evaluated pose on the first frame and leaves your
keyframes intact. Disable the modifier or free the bake to restore the
original animation. The bake range is shared with the rest of the physics world.
To keep hair or other accessory bones out of the simulation, select the root
bone of that branch and enable **Ragdoll → Exclude from ragdoll** in its
properties. The entire branch keeps its local animation and follows its parent
normally. Rebake after changing exclusions, and keep at least two bones included.
Mine-imator bones with movable bend axes get an extra rigid-body joint at the
bend pivot. The bake starts at the animated bend and lets it move on the
enabled axes within the model's bend limits. Rebake existing ragdolls to add
bend motion.

### Floating and sinking in fluids

Use **Rigid Body World → Bake physics** from a Fluid Simulation object's
properties to bake water, with or without rigid bodies. Baked water shows its
initial state before the start frame and holds the last simulated state after
the end frame. Free the bake to return to live simulation.

Fluid Simulation objects with **Interact with rigid bodies** enabled (the
default) are co-simulated during the rigid body bake:

- Water applies Jolt buoyancy and drag to active bodies. Bodies lighter than the
  fluid's **Density** (1000 kg/m^3 for water) float at the surface, heavier ones
  sink. For example, a 1x1x1 block with a mass of 500 kg floats half-submerged.
  **Linear drag** and **Angular drag** control how quickly bobbing settles.
- Bodies push water aside: particles cannot enter active, animated or passive
  bodies (Mesh-shaped passive bodies collide as triangles), and water squeezed
  under a sinking body flows out sideways.
- The fluid's particles are baked alongside the bodies and replay exactly,
  so baked water and floating objects stay in sync during playback and export.
  Editing the fluid's settings returns it to live simulation until you rebake.

Water levels are estimated from nearby particles, so very small pools (a few
particles around a body) float bodies less precisely. Fluid particles don't
leave the fluid's bounds, but bodies can. Very light bodies are limited to 50x
their weight in buoyancy for stability.

## Procedural 3D effects

Open **Spawn > Effects** and choose **Lightning**, **Ring / Portal**, or
**Procedural Effect**. These are editable scene objects, not baked animations.

- In **Properties > Procedural Effect**, choose a **Line**, **Ring**, or **Helix**
  path. Line and helix endpoints are local-space offsets from the object's origin;
  rings lie in local XY. Move, rotate, scale, or parent the object normally.
- Change tube width, taper, path resolution, noise detail, seed, and branching.
  Set noise and branches to zero for clean beams, rings, or coils.
- **Refresh Rate** controls shape changes per timeline second; zero freezes the
  shape. **Smooth Motion** blends between shapes instead of snapping.
  Playback, backward scrubbing, previews, camera feeds, and export use timeline
  time rather than frame-to-frame random simulation.
- Animate **Path Reveal** from 0 to 1 to grow the effect. All effect controls can
  be keyframed using auto-key or their right-click menus. Seed, shape, resolution,
  branch count, and motion mode use stepped interpolation.
- Use the existing **Materials** controls for color, emission, transparency,
  textures, and blend modes. Enable the scene's **Glow** setting for a halo.
  Effects start emissive and do not cast shadows by default.
- Save custom configurations to the existing object library or export as
  `.nxObj`. Settings and keyframes survive project saves, duplication, and undo.

The initial system is a parameter-based path generator, not a node graph or a
physics simulation. It does not yet support surface-following, collision,
object-target endpoints, arbitrary drawn splines, or motion-history trails.

## Custom shader materials

Select a mesh object, open **Properties > Object > Material**, enable **Use Custom
Shader**, and open **Shader Editor**. Start with **Water**, **Magma**, **Brushed
Steel**, **Copper**, **Marble**, **Glass**, or **Lava Flow** under **Replace with
Preset**, or build your own graph with **Add Node** (or Shift+A over the canvas,
then type to search).

- Drag from an output socket to an input, or click one and then the other, to
  connect them. Drag a wire off an input or right-click the input to disconnect
  it. Drag nodes to move them, middle-drag to pan, scroll to zoom, and use
  **Frame All** to fit the graph. Right-click the canvas to add or paste nodes,
  or right-click a node for more options, including **Reset Values**. Select a
  node to edit its settings and unlinked input values in the inspector.
- While the Shader Editor is focused, the normal Delete, Duplicate, Cut, Copy,
  and Paste keybinds (and the matching **Edit** menu commands) act on the
  selected node instead of scene objects or keyframes. Press Esc to cancel a
  pending connection. The Material Output node can't be deleted or copied.
- Every input has an editable value used when nothing is connected, as in
  Blender. Nodes with several outputs (such as Noise **Fac**/**Color** or
  Separate XYZ) expose each one as its own socket. Color and vector outputs
  connected to a single-value input use their luminance.
- The **Principled Material Output** inputs are Base Color, Roughness,
  Metallic, Emission, Bump Height, Alpha, IOR, Transmission, Specular (IOR
  level), Emission Strength, Bump Strength, and Refraction Depth.
  - **Transmission** replaces diffuse shading with the scene behind the surface,
    refracted by **IOR** and tinted by Base Color. **Refraction Depth** sets how
    far behind the surface the refracted ray is sampled; rough surfaces blur it.
    IOR and Specular also set the surface's reflectivity.
  - Transmission and **Alpha** below 1 draw the object in the transparent pass.
- Node categories:
  - **Input**: Value, RGB, Texture Coordinate, Geometry, Fresnel, Layer Weight,
    Object Info, and **Time**.
  - **Texture**: Noise (with detail, roughness, distortion and a W input for
    animating), Wave, Voronoi, Checker, Gradient, Magic, Brick, White Noise, and
    Image Texture.
  - **Color**: Color Ramp (2–4 stops), Mix Color (19 blend modes),
    Invert, Hue/Saturation/Value, Brightness/Contrast, Gamma, and Blackbody.
  - **Vector**: Mapping, Vector Math, and Vector Rotate.
  - **Converter**: Math (41 operations), Map Range, Clamp, RGB to BW, and
    Separate/Combine XYZ and Color.
- The **Time** node outputs the timeline position in **Seconds** and **Frame**.
  Connect it, usually through Math, to inputs such as Noise **W**, Wave **Phase
  Offset**, or Mapping **Location** to animate a material. Seeking and exports
  render the same result for the same frame.
- Procedural textures use mesh-local coordinates unless you connect a different
  vector, such as UVs from Texture Coordinate. Rotation inputs (Mapping and
  Vector Rotate) are in degrees; Math trigonometry uses radians.
- Select an **Image Texture** node and click **Load image...** in the inspector.
  Each node can use a different image, saved with the graph. Connect **Color**
  to **Base Color** on the output (or **Alpha** to an opacity input); the node
  uses mesh UVs by default. Existing nodes that used the object's **Albedo
  Texture** keep using it until you load an image or click **Clear**.
  Images can be up to 2048 × 2048, with 4,194,304 image pixels total per graph.
- The project saves the graph even when you turn **Use Custom Shader** off to
  return to the standard material. Existing opacity, texture alpha, and cutout
  settings still apply while the graph is active. Graphs saved by earlier
  versions open with equivalent settings.

Graphs support up to 64 nodes. They use the existing OpenGL lighting and
export pipeline; the experimental Veldrid viewport switches to OpenGL for scenes
with custom shader materials. Refraction is screen-space: it can only show
what is already on screen, and library thumbnails show transmission as plain
transparency. The Water preset is a rippled surface, not a fluid simulation.

## Build Mode

Open a project and turn on **Build Mode** above the main viewport (default
shortcut **B**). The **Block inventory** stays open beside the viewport. Search
or scroll the list and click a block to assign it to the active hotbar slot.
Use the **Default state** dropdown to choose a variant. Click a slot, press
**1–9**, or scroll over the scene to switch slots. You can save blocks across
nine hotbars; right-click a slot to clear it.

- For beds, use **Bed facing** to choose a direction. The clicked cell is the
  foot; the head goes one cell in the chosen direction. Removing either half
  removes the whole bed.
- **Right-click** to place a block or use a door, trapdoor, fence gate, lever,
  candle, or campfire. **Shift + right-click** skips the use action. Matching
  slabs can stack into double slabs.
- **Left-click** removes blocks. **Middle-click** copies the targeted block and
  state to your current slot. Hold **Alt** to navigate without editing.
- Turn on **First person** (default shortcut **F**) and move the pointer into the viewport. Aim with the
  crosshair and use your normal free-fly movement keys. **Escape** releases the
  pointer, then exits Build Mode.
- Click **New structure** and place a block on the ground to start a separate
  structure. Building supports undo and redo, project saves, and `.nxobject` export.

Build Mode can edit untiled legacy and palette-based schematics, including the
bundled schematics and compatible world imports, without changing their source
files. Mesh caches and scenery with embedded models, randomized tiles, or debris
cutouts aren't editable. Picking targets voxel cells, not the exact shape of partial blocks.
Not all Minecraft placement rules or block interactions are implemented.

## Importing Mine-imator objects

### Scenery search order

For a scenery reference such as `castle.schematic`, import tries:

1. `castle.schematic.meshcache`
2. `castle.meshcache`
3. `castle.schematic`

An explicit `.meshcache` reference is loaded directly. The adjacent cache takes
priority even when older than the schematic, because it may contain edited
geometry. Object saves retain the actual cache used, so cache-only scenery remains portable. Ordinary schematic reloads
still apply their existing cache-freshness rules.

### Compatibility limits

This is feature/parameter conversion, not pixel-identical Mine-imator rendering.
Native effect kernels, light falloff, procedural noise, tone mapping and constraint
evaluation can differ. Copy Position uses native world-space constraint semantics;
the authored position is not additionally added to its offset. Heat distortion
uses native timeline timing. Cinematic bars use visible per-edge thickness, rather
than the source's offscreen rectangles and quality-dependent padding.

Unsupported objects retain placeholders, and unmapped settings/channels or missing
resources are reported in the import diagnostics. In particular:

- Builtin model states beyond the recognized rig selections and resource-pack overrides are not fully reconstructed.
- Packed SEUS/LabPBR material maps and LabPBR normals require channel conversion
  and are not applied as incompatible native maps; scalar materials are retained.
- Source additive camera brightness and color burn are not equivalent to the
  native operations and are not applied. VHS, vertex snapping, advanced bloom/DOF
  sampling controls, custom camera output sizes and renderer-specific shadow
  controls are not mapped.
- Chromatic aberration imports radial channel scaling, not the source's spectral
  blur or nonlinear channel distortion.
- Unsupported scenery repeat/texture overrides and unsupported
  particle regions are reported rather than silently simulated.
- Background biome/resource selection, image probes and other unmapped
  environment channels require manual adjustment.

Audio is imported into the project's audio timeline, not the object hierarchy.
Project-wide audio tracks are not embedded when exporting an individual `.nxObj`.

## Mine-imator Minecraft assets

The bundled 26.3 catalog includes 129 additional character models from the
Mine-imator Minecraft data archive.
Equipment models and special-block/prop models are available as standalone
objects in the **Equipment** and **Props** spawn categories, with model
previews and compatible texture variants. Equipment is not automatically
attached to a character yet.
Standing and wall banners in **Blocks** preview and spawn the bundled banner
props in the block's dye color, rather than using resource-pack block geometry.

OptiFine-style connected textures work on repeated **Blocks**, imported schematics,
and world terrain when you select a resource pack with CTM rules. Standard (`ctm`)
rules pick from 47 tiles; compact (`ctm_compact`) rules combine quadrants from five
tiles to keep borders around exposed edges. Horizontal and vertical strips, weighted
`random` variation, and `repeat` grids are supported. Tiles can be numbered, named,
or referenced by path. For replacement rules, `<default>` and `<skip>` keep the
original face texture. Repeat grids and random variation use coordinates within the
imported selection or repeated block object. Overlay methods are not supported.

Terrain connects neighboring faces by block or texture within each imported selection.
Connections don't span separate objects, and the world importer's tiled preview may
show seams that aren't in the final import. Schematics are rebuilt from block data
when CTM rules are active, rather than using a meshcache sidecar. Standalone meshcache
files don't contain the block data needed to connect textures.

## Contributing

Pull requests are welcome. For major changes, please open an issue first
to discuss what you would like to change.

## License

[MIT](https://choosealicense.com/licenses/mit/)

[Discord](https://discord.gg/eswvppFuAD)
