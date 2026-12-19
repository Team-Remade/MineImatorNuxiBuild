using System.Diagnostics;

namespace MineImatorSimplyRemade.core.audio;

/// <summary>
/// Lightweight wrapper around OpenAL that decodes audio files to PCM via
/// FFmpeg and exposes per-track playback for the timeline.
/// </summary>
public sealed unsafe class AudioEngine : IDisposable
{
    private const int SampleRate     = 44100;
    private const int ChannelCount   = 2;            // stereo output
    private const int BitsPerSample  = 16;

    private IntPtr _device;
    private IntPtr _context;
    private bool _initialized;
    private bool _disposed;

    private readonly Dictionary<string, AudioClip> _clipCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public bool IsInitialized => _initialized;

    public void Initialize()
    {
        if (_initialized) return;

        try
        {
            _device = OpenALSoftNative.AlcOpenDevice(null);
            if (_device == IntPtr.Zero) return;

            _context = OpenALSoftNative.AlcCreateContext(_device, null);
            if (_context == IntPtr.Zero)
            {
                ReleaseNativeHandles();
                return;
            }

            if (OpenALSoftNative.AlcMakeContextCurrent(_context) == 0)
            {
                ReleaseNativeHandles();
                return;
            }

            OpenALSoftNative.AlcProcessContext(_context);
            _initialized = true;
        }
        catch
        {
            ReleaseNativeHandles();
        }
    }

    public AudioClip? LoadClip(string filePath)
    {
        if (!_initialized || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        lock (_lock)
        {
            if (_clipCache.TryGetValue(filePath, out var cached))
                return cached;
        }

        var clip = DecodeWithFfmpeg(filePath);
        if (clip == null) return null;

        lock (_lock) _clipCache[filePath] = clip;
        return clip;
    }

    public bool TryGetCachedClip(string filePath, out AudioClip? clip)
    {
        lock (_lock)
        {
            if (_clipCache.TryGetValue(filePath, out var c))
            {
                clip = c;
                return true;
            }
        }
        clip = null;
        return false;
    }

    public AudioSourceHandle CreateSource(AudioClip clip)
    {
        if (!_initialized)
            return new AudioSourceHandle(0, 0, clip, valid: false);

        ClearOpenALErrors();
        uint buffer = 0;
        OpenALSoftNative.AlGenBuffers(1, &buffer);
        if (buffer == 0 || OpenALSoftNative.AlGetError() != OpenALSoftNative.AlNoError)
        {
            DeleteBuffer(buffer);
            return new AudioSourceHandle(0, 0, clip, valid: false);
        }

        fixed (byte* p = clip.PcmData)
            OpenALSoftNative.AlBufferData(buffer, OpenALSoftNative.AlFormatStereo16, p, clip.PcmData.Length, SampleRate);
        if (OpenALSoftNative.AlGetError() != OpenALSoftNative.AlNoError)
        {
            DeleteBuffer(buffer);
            return new AudioSourceHandle(0, 0, clip, valid: false);
        }

        uint source = 0;
        OpenALSoftNative.AlGenSources(1, &source);
        if (source == 0 || OpenALSoftNative.AlGetError() != OpenALSoftNative.AlNoError)
        {
            DeleteSource(source);
            DeleteBuffer(buffer);
            return new AudioSourceHandle(0, 0, clip, valid: false);
        }

        OpenALSoftNative.AlSourcei(source, OpenALSoftNative.AlBuffer, (int)buffer);
        if (OpenALSoftNative.AlGetError() != OpenALSoftNative.AlNoError)
        {
            DeleteSource(source);
            DeleteBuffer(buffer);
            return new AudioSourceHandle(0, 0, clip, valid: false);
        }

        return new AudioSourceHandle(source, buffer, clip, valid: true);
    }

    public void DestroySource(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourceStop(handle.SourceId);
        DeleteSource(handle.SourceId);
        DeleteBuffer(handle.BufferId);
    }

    public void SetSourceVolume(AudioSourceHandle handle, float volume)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcef(handle.SourceId, OpenALSoftNative.AlGain, Math.Clamp(volume, 0f, 1f));
    }

    public void SetSourceLooping(AudioSourceHandle handle, bool loop)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcei(handle.SourceId, OpenALSoftNative.AlLooping, loop ? 1 : 0);
    }

    public void SetSourcePitch(AudioSourceHandle handle, float pitch)
    {
        if (!float.IsFinite(pitch) || pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcef(handle.SourceId, OpenALSoftNative.AlPitch, pitch);
    }

    public void SetSourceOffsetSeconds(AudioSourceHandle handle, float seconds)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcef(handle.SourceId, OpenALSoftNative.AlSecondsOffset, Math.Max(0f, seconds));
    }

    public void PlaySource(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcePlay(handle.SourceId);
    }

    public void PauseSource(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourcePause(handle.SourceId);
    }

    public void StopSource(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return;
        OpenALSoftNative.AlSourceStop(handle.SourceId);
    }

    public bool IsSourcePlaying(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return false;
        return OpenALSoftNative.GetSourceInteger(handle.SourceId, OpenALSoftNative.AlSourceState) == OpenALSoftNative.AlPlaying;
    }

    public bool IsSourcePaused(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return false;
        return OpenALSoftNative.GetSourceInteger(handle.SourceId, OpenALSoftNative.AlSourceState) == OpenALSoftNative.AlPaused;
    }

    public float GetSourceOffsetSeconds(AudioSourceHandle handle)
    {
        if (!_initialized || !handle.IsValid) return 0f;
        return OpenALSoftNative.GetSourceFloat(handle.SourceId, OpenALSoftNative.AlSecondsOffset);
    }

    private static void ClearOpenALErrors()
    {
        while (OpenALSoftNative.AlGetError() != OpenALSoftNative.AlNoError) { }
    }

    private static void DeleteSource(uint source)
    {
        if (source != 0)
            OpenALSoftNative.AlDeleteSources(1, &source);
    }

    private static void DeleteBuffer(uint buffer)
    {
        if (buffer != 0)
            OpenALSoftNative.AlDeleteBuffers(1, &buffer);
    }

    private void ReleaseNativeHandles()
    {
        if (_context != IntPtr.Zero)
        {
            try { OpenALSoftNative.AlcMakeContextCurrent(IntPtr.Zero); } catch { }
            try { OpenALSoftNative.AlcDestroyContext(_context); } catch { }
            _context = IntPtr.Zero;
        }

        if (_device != IntPtr.Zero)
        {
            try { OpenALSoftNative.AlcCloseDevice(_device); } catch { }
            _device = IntPtr.Zero;
        }

        _initialized = false;
    }

    private static AudioClip? DecodeWithFfmpeg(string filePath)
    {
        string ffmpegPath = FfmpegBootstrap.GetFfmpegExecutablePath();
        if (!File.Exists(ffmpegPath)) return null;

        string args = $"-y -hide_banner -loglevel error -i \"{filePath}\" " +
                      $"-f s16le -ac {ChannelCount} -ar {SampleRate} -";

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName               = ffmpegPath,
                    Arguments              = args,
                    RedirectStandardOutput = true,
                    RedirectStandardError  = true,
                    UseShellExecute        = false,
                    CreateNoWindow         = true
                }
            };
            proc.Start();

            using var ms = new MemoryStream();
            proc.StandardOutput.BaseStream.CopyTo(ms);
            proc.WaitForExit();
            if (proc.ExitCode != 0) return null;

            byte[] pcm = ms.ToArray();
            int    bytesPerSample = BitsPerSample / 8;
            int    totalSamples   = pcm.Length / bytesPerSample;
            int    frames         = totalSamples / ChannelCount;
            double duration       = (double)frames / SampleRate;

            return new AudioClip(pcm, SampleRate, ChannelCount, BitsPerSample, duration, filePath);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_lock)
        {
            _clipCache.Clear();
        }

        ReleaseNativeHandles();
    }
}

/// <summary>Decoded PCM data ready to upload to OpenAL.</summary>
public sealed class AudioClip
{
    public byte[] PcmData         { get; }
    public int    SampleRate      { get; }
    public int    Channels        { get; }
    public int    BitsPerSample   { get; }
    public double DurationSeconds { get; }
    public string SourcePath      { get; }

    public AudioClip(byte[] pcm, int sampleRate, int channels, int bitsPerSample,
                    double duration, string sourcePath)
    {
        PcmData       = pcm;
        SampleRate    = sampleRate;
        Channels      = channels;
        BitsPerSample = bitsPerSample;
        DurationSeconds = duration;
        SourcePath    = sourcePath;
    }
}

/// <summary>OpenAL source id paired with its clip.</summary>
public readonly struct AudioSourceHandle
{
    public readonly uint       SourceId;
    public readonly uint       BufferId;
    public readonly AudioClip  Clip;
    public readonly bool       IsValid;

    public AudioSourceHandle(uint sourceId, AudioClip clip, bool valid)
        : this(sourceId, 0, clip, valid)
    {
    }

    public AudioSourceHandle(uint sourceId, uint bufferId, AudioClip clip, bool valid)
    {
        SourceId = sourceId;
        BufferId = bufferId;
        Clip     = clip;
        IsValid  = valid;
    }
}