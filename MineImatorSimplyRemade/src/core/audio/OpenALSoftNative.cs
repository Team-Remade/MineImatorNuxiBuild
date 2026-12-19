using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MineImatorSimplyRemade.core.audio;

internal static unsafe partial class OpenALSoftNative
{
    private const string LibraryName = "OpenAL32.dll";

    internal const int AlNoError = 0;
    internal const int AlFormatStereo16 = 0x1103;
    internal const int AlBuffer = 0x1009;
    internal const int AlLooping = 0x1007;
    internal const int AlPitch = 0x1003;
    internal const int AlGain = 0x100A;
    internal const int AlSourceState = 0x1010;
    internal const int AlPlaying = 0x1012;
    internal const int AlPaused = 0x1013;
    internal const int AlSecondsOffset = 0x1024;
    internal const int AlRenderer = 0xB003;

    [LibraryImport(LibraryName, EntryPoint = "alcOpenDevice")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial IntPtr AlcOpenDevice(byte* deviceName);

    [LibraryImport(LibraryName, EntryPoint = "alcCreateContext")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial IntPtr AlcCreateContext(IntPtr device, int* attributes);

    [LibraryImport(LibraryName, EntryPoint = "alcMakeContextCurrent")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte AlcMakeContextCurrent(IntPtr context);

    [LibraryImport(LibraryName, EntryPoint = "alcProcessContext")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlcProcessContext(IntPtr context);

    [LibraryImport(LibraryName, EntryPoint = "alcDestroyContext")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlcDestroyContext(IntPtr context);

    [LibraryImport(LibraryName, EntryPoint = "alcCloseDevice")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte AlcCloseDevice(IntPtr device);

    [LibraryImport(LibraryName, EntryPoint = "alGetError")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AlGetError();

    [LibraryImport(LibraryName, EntryPoint = "alGetString")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr AlGetString(int parameter);

    [LibraryImport(LibraryName, EntryPoint = "alGenBuffers")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlGenBuffers(int count, uint* buffers);

    [LibraryImport(LibraryName, EntryPoint = "alDeleteBuffers")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlDeleteBuffers(int count, uint* buffers);

    [LibraryImport(LibraryName, EntryPoint = "alIsBuffer")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte AlIsBuffer(uint buffer);

    [LibraryImport(LibraryName, EntryPoint = "alBufferData")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlBufferData(uint buffer, int format, byte* data, int size, int frequency);

    [LibraryImport(LibraryName, EntryPoint = "alGenSources")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlGenSources(int count, uint* sources);

    [LibraryImport(LibraryName, EntryPoint = "alDeleteSources")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlDeleteSources(int count, uint* sources);

    [LibraryImport(LibraryName, EntryPoint = "alIsSource")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte AlIsSource(uint source);

    [LibraryImport(LibraryName, EntryPoint = "alSourcei")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlSourcei(uint source, int parameter, int value);

    [LibraryImport(LibraryName, EntryPoint = "alSourcef")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlSourcef(uint source, int parameter, float value);

    [LibraryImport(LibraryName, EntryPoint = "alGetSourcei")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void AlGetSourcei(uint source, int parameter, int* value);

    [LibraryImport(LibraryName, EntryPoint = "alGetSourcef")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void AlGetSourcef(uint source, int parameter, float* value);

    [LibraryImport(LibraryName, EntryPoint = "alSourcePlay")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlSourcePlay(uint source);

    [LibraryImport(LibraryName, EntryPoint = "alSourcePause")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlSourcePause(uint source);

    [LibraryImport(LibraryName, EntryPoint = "alSourceStop")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void AlSourceStop(uint source);

    internal static int GetSourceInteger(uint source, int parameter)
    {
        int value = 0;
        AlGetSourcei(source, parameter, &value);
        return value;
    }

    internal static float GetSourceFloat(uint source, int parameter)
    {
        float value = 0;
        AlGetSourcef(source, parameter, &value);
        return value;
    }

    internal static string? GetRendererName() => Marshal.PtrToStringUTF8(AlGetString(AlRenderer));
}