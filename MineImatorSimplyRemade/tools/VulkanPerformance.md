# Vulkan optimization measurements

Measured on 2026-12-06 using the supplied `Untitled Project_16`, restored read-only:
1,127 objects, 2,003 meshes and 2,225,781 vertices. Device: AMD Radeon RX 7800 XT.
Release build, 1280x720, Rendered quality, timeline playing, 180 measured frames
after three warmup frames. Every frame includes keyframe evaluation and a GPU
completion wait. Stage instrumentation was disabled on **all** compared paths.
These are offscreen scene timings, not application/window FPS.

| Path | Mean ms | Median ms | P95 ms |
| --- | ---: | ---: | ---: |
| Vulkan, legacy uniform uploads/resource binding | 84.53 | 81.68 | 99.71 |
| Vulkan, retained optimizations | 45.42 | 40.59 | 106.77 |
| OpenGL | 29.22 | 27.63 | 42.01 |

Vulkan's mean time decreased by 46.3% (1.86x throughput), but **OpenGL remains
faster** on this project. Vulkan still has substantial frame-time spikes; this
change does not claim a tail-latency improvement. Runs are sequential fresh
processes, not a statistically exhaustive benchmark.

The legacy A/B switch restores per-draw command-list uniform updates and ordinal
resource-set pooling, not the entire original renderer. Geometry and light-selection
caching remain enabled in both A/B runs. Vulkan's old command-list updates ended
active render passes. Host-visible dynamic snapshots remove those interruptions
without allowing recorded draws to observe later draws' values. Binding-identity
caching also avoids recreating resource sets when texture/draw order changes.

Other retained improvements reuse evaluated dynamic geometry buffers across
completed submissions, upload each dynamic mesh once per submission rather than
once per shadow face/draw, cache wind geometry while wind remains shader-evaluated,
and share point-light selections for meshes at the same world position.

The baseline and optimized project PNG captures were byte-identical (SHA256
`6A1B7D1406CEAEFE9CA9CA07D7D0EC9CBA078FB9E7093CC34C988785D16198FA`).
The project's files were not edited or resaved.

## Reproduce

Build the custom harness in Release, with its output directed to a separate
directory inside the repository so it receives the application's full data.
Do not overwrite a running application's output. From the repository root:

```powershell
$env:NX_RENDERED = '1'
$env:NX_NO_PROFILE = '1'
try {
    dotnet run --configuration Release --project .\MineImatorSimplyRemade\tools\NxObjectTests\NxObjectTests.csproj -- --perf-project 'D:\path\Project' 180 1280 720 0 'D:\path\inside\repository\capture.png' vulkan
} finally {
    Remove-Item Env:\NX_RENDERED
    Remove-Item Env:\NX_NO_PROFILE
}
```

Set `NX_NO_NATIVE_REUSE=1` for the legacy upload/resource A/B path, then remove it
for the optimized path. Omit the final `vulkan` argument for OpenGL. Use distinct
capture paths. Without `NX_NO_PROFILE`, the harness prints the FrameProfiler stage
table; native rendering has more instrumented scopes, so do not compare a profiled
run with an unprofiled one. Native material preparation is awaited before measuring.
`NX_GL_BRIDGE=1` explicitly measures the compatibility image-transfer path instead
of native offscreen rendering; it is not enabled for the measurements above.

## Validation and rejected experiments

- Release build: zero warnings/errors.
- `--veldrid-post-graphics`: Direct3D11 and Vulkan passed the full OpenGL parity
  suite, including new immutable-uniform, texture-binding, dynamic-buffer reuse,
  animated skinning, backward-seek and resource-retirement checks.
- `--veldrid-camera-graphics`, `--veldrid-export-graphics`, and
  `--veldrid-presentation-graphics`: passed on Direct3D11 and Vulkan. Their deliberate
  bad-image-ID errors are expected recovery assertions.
- A compact vertex-layout experiment was removed because Veldrid rejects overlapping
  attributes. An aligned uniform-page/dynamic-offset experiment passed graphics
  checks but showed no clear timing improvement and increased cold cost, so it was
  also removed. Neither requires shader rebaking or ships in the retained changes.

Remaining work includes native draw batching/instancing, per-mesh surface-uniform
CPU overhead, and shared scene-evaluation allocations. The Vulkan result should not
be generalized to other drivers, projects, resolutions, or NuxT compute workloads.