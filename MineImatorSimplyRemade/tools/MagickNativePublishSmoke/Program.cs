using System.Buffers.Binary;
using MineImatorSimplyRemade.core.math;
using ImageMagick;
using MineImatorSimplyRemade.core.audio;
using MineImatorSimplyRemade.core.startup;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

var applicationAssembly = typeof(NativeLibraryBootstrap).Assembly;
string[] nativeResourceNames =
{
    "Assimp64.dll",
    "cimgui.dll",
    "ImGuiImpl.dll",
    "ImGuiImplSDL2.dll",
    "nfd.dll",
    "OpenAL32.dll",
    "joltc.dll",
    "Magick.Native-Q16-HDRI-x64.dll",
    "SDL2.dll",
    "libveldrid-spirv.dll"
};

string[] embeddedResourceNames = applicationAssembly.GetManifestResourceNames();
foreach (string nativeResourceName in nativeResourceNames)
{
    if (!embeddedResourceNames.Contains(nativeResourceName, StringComparer.Ordinal))
        throw new InvalidOperationException($"Missing embedded resource: {nativeResourceName}");

    if (File.Exists(Path.Combine(AppContext.BaseDirectory, nativeResourceName)))
        throw new InvalidOperationException($"The native library must not be loose beside the executable: {nativeResourceName}");
}

NativeLibraryBootstrap.Initialize();

byte[] bitmap = new byte[58];
bitmap[0] = (byte)'B';
bitmap[1] = (byte)'M';
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(2), bitmap.Length);
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(10), 54);
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(14), 40);
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(18), 1);
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(22), 1);
BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(26), 1);
BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(28), 24);
BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(34), 4);
bitmap[56] = 255;

using var image = new MagickImage(bitmap);
if (image.Width != 1 || image.Height != 1)
    throw new InvalidOperationException($"Unexpected decoded image size: {image.Width}x{image.Height}");

Console.WriteLine("Magick decoded a 1x1 BMP using the embedded native library.");

if (args.Contains("--audio", StringComparer.Ordinal))
{
    using var audio = new AudioEngine();
    audio.Initialize();
    if (!audio.IsInitialized)
        throw new InvalidOperationException("OpenAL Soft could not initialize; set ALSOFT_DRIVERS=null for a silent smoke test.");

    var clip = new AudioClip(new byte[44100 * 4], 44100, 2, 16, 1, "publish-smoke");
    AudioSourceHandle source = audio.CreateSource(clip);
    if (!source.IsValid)
        throw new InvalidOperationException("OpenAL Soft could not upload a test source buffer.");

    try
    {
        audio.PlaySource(source);
        if (!audio.IsSourcePlaying(source))
            throw new InvalidOperationException("OpenAL Soft did not start the test source.");
    }
    finally
    {
        audio.DestroySource(source);
    }

    Console.WriteLine("OpenAL Soft played a test source using the embedded native library.");
}
else
{
    var world = mat4.Translate(new vec3(0, 2, 0));
    var body = new RigidBodySource("smoke", new() { Shape = RigidBodyShape.Box }, world,
        [new(-0.25f, 1.75f, -0.25f), new(0.25f, 2.25f, 0.25f)], []);
    using var simulation = new RigidBodySimulation([body], new());
    simulation.Step(1f / 30f, [new(world, Dynamic: true)], [], fluidStartSeconds: 0);
    float height = simulation.GetWorld(0).m31;
    if (!float.IsFinite(height) || height >= 2f)
        throw new InvalidOperationException($"Jolt did not simulate the falling body: Y = {height}.");

    Console.WriteLine("Jolt simulated a falling rigid body using the embedded native library.");
}