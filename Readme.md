# Mine Imator Nuxi

Mine Imator Nuxi is a desktop app for animating Minecraft scenes and exporting
images and videos. Build scenes from bundled characters, blocks, and props, then
animate them with timeline keyframes, lights, and camera effects.

### 3D plane and item geometry

Opaque, unbent 3D planes and items automatically merge adjacent pixel faces and
straight silhouette edges to reduce geometry while retaining texture details.
Bent, vertex-edited, inflated, partially transparent, and cloth geometry keeps
its per-pixel topology. Merged faces use continuous UVs: nearest-filtered textures
retain their pixel appearance, while texture blur and material UV transforms
operate continuously rather than sampling each source pixel at its centre.

## Windows development setup

### Install the prerequisites

- [Git for Windows](https://git-scm.com/download/win) to clone the repository.
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), not just the
  runtime. [global.json](global.json) requests `11.0.100` and permits later SDK
  feature bands within `11.0`.
- [Python 3.9 or newer](https://www.python.org/downloads/windows/). Make sure
  `python` is on `PATH`.
- [Vulkan SDK](https://vulkan.lunarg.com/sdk/home#windows) for shader generation.
  Make sure its `Bin` directory is on `PATH` so the build can find `glslc`,
  `spirv-opt`, and `spirv-val`.
- A desktop session and GPU driver that supports OpenGL 3.3 or later. The Vulkan
  renderer also needs a Vulkan-capable device and driver.

Open a fresh PowerShell window after installing the tools. From the repository
root, check that the required commands resolve:

```powershell
dotnet --version
python --version
glslc --version
spirv-opt --version
spirv-val --version
```

### Build, run, and debug

Clone the repository, then run these commands from its root:

```powershell
dotnet restore .\MineImatorSimplyRemade.sln
dotnet build .\MineImatorSimplyRemade.sln
dotnet run --project .\MineImatorSimplyRemade\MineImatorSimplyRemade.csproj
```

The build generates missing or stale portable shaders. To debug from an IDE,
open [MineImatorSimplyRemade.sln](MineImatorSimplyRemade.sln) in a version of
Rider or Visual Studio that supports .NET 11, and select `MineImatorSimplyRemade`
as the startup project. To force the compatibility renderer from PowerShell,
append `-- --renderer=opengl` to the `dotnet run` command.

### Native assets and publishing

Normal development builds use the bundled Windows x64 binaries; a C++ toolchain
is needed for NativeAOT publishing or rebuilding Jolt, not for day-to-day builds.

- If `MineImatorSimplyRemade\assets\ffmpeg\win-x64.zip` is missing, restore it
  from the checkout or run
  [UpdateBundledFfmpeg.ps1](MineImatorSimplyRemade/tools/UpdateBundledFfmpeg.ps1).
- If `MineImatorSimplyRemade\joltc.dll` is missing, restore the bundled DLL or
  run [BuildJoltNative.ps1](MineImatorSimplyRemade/tools/BuildJoltNative.ps1).
  Rebuilding it requires Git, CMake, and Visual Studio C++ Build Tools.
- To publish with NativeAOT on Windows, install the **Desktop development with
  C++** workload in [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/).

See [AGENTS.md](AGENTS.md) for the `NxObjectTests` regression harness, debugging,
publishing options, and implementation notes.

## Contributing

Pull requests are welcome. For major changes, open an issue first to discuss the
proposal.

## License and community

[MIT License](https://choosealicense.com/licenses/mit/) · [Discord](https://discord.gg/eswvppFuAD)