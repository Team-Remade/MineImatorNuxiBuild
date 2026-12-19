using MineImatorSimplyRemade.core.math;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

public enum CameraEffectType
{
    CameraShake = 0,
    FilmGrain = 1,
    DepthOfField = 2,
    Bloom = 3,
    ColorCorrection = 4,
    LensDirt = 5,
    Vignette = 6,
    ChromaticAberration = 7,
    Distort = 8,
    Outline = 9,
    Pixelate = 10,
    HeatDistort = 11,
    CinematicBars = 12,
    Vhs = 13,
    MotionBlur = 14
}

public class CinematicBarsSettings
{
    public float Size { get; set; } = 12.5f;
    public float Rotation { get; set; }
    public float Offset { get; set; }
    public float ColorR { get; set; }
    public float ColorG { get; set; }
    public float ColorB { get; set; }

    public CinematicBarsSettings Clone() => (CinematicBarsSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("size", "Size (%)", 0f, 50f),
        ("rotation", "Rotation (degrees)", -180f, 180f),
        ("offset", "Offset (%)", -100f, 100f),
        ("color.r", "Color R", 0f, 1f),
        ("color.g", "Color G", 0f, 1f),
        ("color.b", "Color B", 0f, 1f)
    ];

    public float GetValue(string key) => key switch
    {
        "size" => Size,
        "rotation" => Rotation,
        "offset" => Offset,
        "color.r" => ColorR,
        "color.g" => ColorG,
        "color.b" => ColorB,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown cinematic bars control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Cinematic bars values must be finite.");
        switch (key)
        {
            case "size": Size = Math.Clamp(value, 0f, 50f); break;
            case "rotation": Rotation = Math.Clamp(value, -180f, 180f); break;
            case "offset": Offset = Math.Clamp(value, -100f, 100f); break;
            case "color.r": ColorR = Math.Clamp(value, 0f, 1f); break;
            case "color.g": ColorG = Math.Clamp(value, 0f, 1f); break;
            case "color.b": ColorB = Math.Clamp(value, 0f, 1f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown cinematic bars control.");
        }
    }
}

public class HeatDistortSettings
{
    public float Strength { get; set; } = 25f;
    public float Speed { get; set; } = 100f;
    public float Scale { get; set; } = 100f;

    public HeatDistortSettings Clone() => (HeatDistortSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("strength", "Strength (%)", 0f, 100f),
        ("speed", "Speed (%)", 0f, 1000f),
        ("scale", "Scale (%)", 1f, 1000f)
    ];

    public float GetValue(string key) => key switch
    {
        "strength" => Strength,
        "speed" => Speed,
        "scale" => Scale,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown heat distort control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Heat distort values must be finite.");
        switch (key)
        {
            case "strength": Strength = value; break;
            case "speed": Speed = value; break;
            case "scale": Scale = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown heat distort control.");
        }
    }
}

public class VhsSettings
{
    public float Distortion { get; set; } = 50f;
    public float Noise { get; set; } = 50f;
    public float Scanlines { get; set; } = 50f;
    public float ChromaShift { get; set; } = 50f;

    public VhsSettings Clone() => (VhsSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("distortion", "Distortion (%)", -100f, 100f),
        ("noise", "Noise (%)", -100f, 100f),
        ("scanlines", "Scanlines (%)", -100f, 100f),
        ("chroma_shift", "Chroma Shift (%)", -300f, 300f)
    ];

    public float GetValue(string key) => key switch
    {
        "distortion" => Distortion,
        "noise" => Noise,
        "scanlines" => Scanlines,
        "chroma_shift" => ChromaShift,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown VHS control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "VHS values must be finite.");
        switch (key)
        {
            case "distortion": Distortion = value; break;
            case "noise": Noise = value; break;
            case "scanlines": Scanlines = value; break;
            case "chroma_shift": ChromaShift = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown VHS control.");
        }
    }
}

public class PixelateSettings
{
    public float Size { get; set; } = 8f;

    public PixelateSettings Clone() => (PixelateSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("size", "Pixel Size (px)", 1f, 256f)
    ];

    public float GetValue(string key) => key switch
    {
        "size" => Size,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown pixelate control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Pixelate values must be finite.");
        switch (key)
        {
            case "size": Size = Math.Clamp(value, 1f, 256f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown pixelate control.");
        }
    }
}

public class OutlineSettings
{
    public float ColorR { get; set; }
    public float ColorG { get; set; }
    public float ColorB { get; set; }
    public float Strength { get; set; } = 100f;
    public float Radius { get; set; } = 1f;
    public float DepthThreshold { get; set; } = 0.02f;
    public float DepthFade { get; set; } = 0.01f;
    public bool NormalPass { get; set; }
    public float NormalThreshold { get; set; } = 0.2f;
    public float NormalFade { get; set; } = 0.1f;
    public BloomBlendMode BlendMode { get; set; }

    public OutlineSettings Clone() => (OutlineSettings)MemberwiseClone();

    internal void Validate()
    {
        foreach (var control in Controls)
        {
            float value = GetValue(control.Key);
            if (!float.IsFinite(value) || value < control.Min || value > control.Max)
                throw new InvalidDataException($"Outline {control.Key} is outside its supported range.");
        }
    }

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("color.r", "Color R", 0f, 1f),
        ("color.g", "Color G", 0f, 1f),
        ("color.b", "Color B", 0f, 1f),
        ("strength", "Strength (%)", 0f, 100f),
        ("radius", "Radius (px)", 0f, 32f),
        ("depth_threshold", "Depth Threshold", 0f, 1f),
        ("depth_fade", "Depth Fade", 0f, 1f),
        ("normal_pass", "Normal Pass", 0f, 1f),
        ("normal_threshold", "Normal Threshold", 0f, 1f),
        ("normal_fade", "Normal Fade", 0f, 1f),
        ("mode", "Blend Mode", 0f, 4f)
    ];

    public float GetValue(string key) => key switch
    {
        "color.r" => ColorR,
        "color.g" => ColorG,
        "color.b" => ColorB,
        "strength" => Strength,
        "radius" => Radius,
        "depth_threshold" => DepthThreshold,
        "depth_fade" => DepthFade,
        "normal_pass" => NormalPass ? 1f : 0f,
        "normal_threshold" => NormalThreshold,
        "normal_fade" => NormalFade,
        "mode" => (float)BlendMode,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown outline control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Outline values must be finite.");
        switch (key)
        {
            case "color.r": ColorR = Math.Clamp(value, 0f, 1f); break;
            case "color.g": ColorG = Math.Clamp(value, 0f, 1f); break;
            case "color.b": ColorB = Math.Clamp(value, 0f, 1f); break;
            case "strength": Strength = Math.Clamp(value, 0f, 100f); break;
            case "radius": Radius = Math.Clamp(value, 0f, 32f); break;
            case "depth_threshold": DepthThreshold = Math.Clamp(value, 0f, 1f); break;
            case "depth_fade": DepthFade = Math.Clamp(value, 0f, 1f); break;
            case "normal_pass": NormalPass = value >= 0.5f; break;
            case "normal_threshold": NormalThreshold = Math.Clamp(value, 0f, 1f); break;
            case "normal_fade": NormalFade = Math.Clamp(value, 0f, 1f); break;
            case "mode": BlendMode = (BloomBlendMode)MathF.Round(Math.Clamp(value, 0f, 4f)); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown outline control.");
        }
    }
}

public class DistortSettings
{
    public bool RepeatImage { get; set; }
    public float ZoomAmount { get; set; } = 100f;
    public float DistortAmount { get; set; }

    public DistortSettings Clone() => (DistortSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("repeat_image", "Repeat Image", 0f, 1f),
        ("zoom_amount", "Zoom Amount (%)", 1f, 1000f),
        ("distort_amount", "Distort Amount (%)", -100f, 100f)
    ];

    public float GetValue(string key) => key switch
    {
        "repeat_image" => RepeatImage ? 1f : 0f,
        "zoom_amount" => ZoomAmount,
        "distort_amount" => DistortAmount,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown distort control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Distort values must be finite.");
        switch (key)
        {
            case "repeat_image": RepeatImage = value >= 0.5f; break;
            case "zoom_amount": ZoomAmount = value; break;
            case "distort_amount": DistortAmount = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown distort control.");
        }
    }
}

public class ChromaticAberrationSettings
{
    public float BlurAmount { get; set; }
    public bool DistortRgb { get; set; } = true;
    public float RedOffset { get; set; } = 1f;
    public float GreenOffset { get; set; }
    public float BlueOffset { get; set; } = -1f;

    public ChromaticAberrationSettings Clone() => (ChromaticAberrationSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("blur_amount", "Blur Amount (%)", 0f, 100f),
        ("distort_rgb", "Distort RGB", 0f, 1f),
        ("red_offset", "Red Offset (%)", -100f, 100f),
        ("green_offset", "Green Offset (%)", -100f, 100f),
        ("blue_offset", "Blue Offset (%)", -100f, 100f)
    ];

    public float GetValue(string key) => key switch
    {
        "blur_amount" => BlurAmount,
        "distort_rgb" => DistortRgb ? 1f : 0f,
        "red_offset" => RedOffset,
        "green_offset" => GreenOffset,
        "blue_offset" => BlueOffset,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown chromatic aberration control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Chromatic aberration values must be finite.");
        switch (key)
        {
            case "blur_amount": BlurAmount = value; break;
            case "distort_rgb": DistortRgb = value >= 0.5f; break;
            case "red_offset": RedOffset = value; break;
            case "green_offset": GreenOffset = value; break;
            case "blue_offset": BlueOffset = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown chromatic aberration control.");
        }
    }
}

public class VignetteSettings
{
    public float Radius { get; set; } = 50f;
    public float Softness { get; set; } = 50f;
    public float Strength { get; set; } = 50f;
    public float ColorR { get; set; }
    public float ColorG { get; set; }
    public float ColorB { get; set; }

    public VignetteSettings Clone() => (VignetteSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("radius", "Radius (%)", 0f, 100f),
        ("softness", "Softness (%)", 0f, 100f),
        ("strength", "Strength (%)", 0f, 100f),
        ("color.r", "Color R", 0f, 1f),
        ("color.g", "Color G", 0f, 1f),
        ("color.b", "Color B", 0f, 1f)
    ];

    public float GetValue(string key) => key switch
    {
        "radius" => Radius,
        "softness" => Softness,
        "strength" => Strength,
        "color.r" => ColorR,
        "color.g" => ColorG,
        "color.b" => ColorB,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown vignette control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Vignette values must be finite.");
        switch (key)
        {
            case "radius": Radius = Math.Clamp(value, 0f, 100f); break;
            case "softness": Softness = Math.Clamp(value, 0f, 100f); break;
            case "strength": Strength = Math.Clamp(value, 0f, 100f); break;
            case "color.r": ColorR = Math.Clamp(value, 0f, 1f); break;
            case "color.g": ColorG = Math.Clamp(value, 0f, 1f); break;
            case "color.b": ColorB = Math.Clamp(value, 0f, 1f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown vignette control.");
        }
    }
}

public class LensDirtSettings
{
    public string TexturePath { get; set; } = "";
    public bool AffectedByBloom { get; set; } = true;
    public bool AffectedByGlow { get; set; } = true;
    public float Radius { get; set; } = 50f;
    public float Intensity { get; set; } = 100f;
    public float Power { get; set; } = 100f;

    public LensDirtSettings Clone() => (LensDirtSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("affected_by_bloom", "Affected by Bloom", 0f, 1f),
        ("affected_by_glow", "Affected by Glow", 0f, 1f),
        ("radius", "Radius (%)", 0f, 100f),
        ("intensity", "Intensity (%)", 0f, 1000f),
        ("power", "Power (%)", 1f, 1000f)
    ];

    public float GetValue(string key) => key switch
    {
        "affected_by_bloom" => AffectedByBloom ? 1f : 0f,
        "affected_by_glow" => AffectedByGlow ? 1f : 0f,
        "radius" => Radius,
        "intensity" => Intensity,
        "power" => Power,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown lens dirt control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Lens dirt values must be finite.");
        switch (key)
        {
            case "affected_by_bloom": AffectedByBloom = value >= 0.5f; break;
            case "affected_by_glow": AffectedByGlow = value >= 0.5f; break;
            case "radius": Radius = Math.Clamp(value, 0f, 100f); break;
            case "intensity": Intensity = Math.Clamp(value, 0f, 1000f); break;
            case "power": Power = Math.Clamp(value, 1f, 1000f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown lens dirt control.");
        }
    }
}

public enum BloomBlendMode
{
    Normal = 0,
    Add = 1,
    Screen = 2,
    Multiply = 3,
    Overlay = 4
}

public class BloomSettings
{
    public float Radius { get; set; } = 50f;
    public float Intensity { get; set; } = 100f;
    public float Threshold { get; set; } = 80f;
    public float AnamorphicRatio { get; set; } = 100f;
    public float BlendColorR { get; set; } = 1f;
    public float BlendColorG { get; set; } = 1f;
    public float BlendColorB { get; set; } = 1f;
    public BloomBlendMode BlendMode { get; set; } = BloomBlendMode.Add;

    public BloomSettings Clone() => (BloomSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("radius", "Radius (%)", 0f, 100f),
        ("intensity", "Intensity (%)", 0f, 1000f),
        ("threshold", "Threshold (%)", 0f, 100f),
        ("anamorphic_ratio", "Anamorphic Ratio (%)", 1f, 1000f),
        ("blend_color.r", "Blend Color R", 0f, 1f),
        ("blend_color.g", "Blend Color G", 0f, 1f),
        ("blend_color.b", "Blend Color B", 0f, 1f),
        ("mode", "Blend Mode", 0f, 4f)
    ];

    public float GetValue(string key) => key switch
    {
        "radius" => Radius,
        "intensity" => Intensity,
        "threshold" => Threshold,
        "anamorphic_ratio" => AnamorphicRatio,
        "blend_color.r" => BlendColorR,
        "blend_color.g" => BlendColorG,
        "blend_color.b" => BlendColorB,
        "mode" => (float)BlendMode,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown bloom control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Bloom values must be finite.");
        switch (key)
        {
            case "radius": Radius = value; break;
            case "intensity": Intensity = value; break;
            case "threshold": Threshold = value; break;
            case "anamorphic_ratio": AnamorphicRatio = MathF.Max(MathF.Abs(value), 0.001f); break;
            case "blend_color.r": BlendColorR = Math.Clamp(value, 0f, 1f); break;
            case "blend_color.g": BlendColorG = Math.Clamp(value, 0f, 1f); break;
            case "blend_color.b": BlendColorB = Math.Clamp(value, 0f, 1f); break;
            case "mode": BlendMode = (BloomBlendMode)MathF.Round(Math.Clamp(value, 0f, 4f)); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown bloom control.");
        }
    }
}

public class ColorCorrectionSettings
{
    public float Contrast { get; set; } = 100f;
    public float Brightness { get; set; } = 100f;
    public float Saturation { get; set; } = 100f;
    public float Vibrance { get; set; } = 0f;
    public float Hue { get; set; } = 0f;
    public bool Invert { get; set; } = false;
    public float InvertStrength { get; set; } = 100f;
    public float ColorBurn { get; set; } = 0f;
    public float BurnColorR { get; set; } = 1f;
    public float BurnColorG { get; set; } = 1f;
    public float BurnColorB { get; set; } = 1f;

    public ColorCorrectionSettings Clone() => (ColorCorrectionSettings)MemberwiseClone();

    // Suggested slider ranges only; typed percentage and hue values remain unrestricted.
    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("contrast", "Contrast (%)", 0f, 200f),
        ("brightness", "Brightness (%)", 0f, 200f),
        ("saturation", "Saturation (%)", 0f, 200f),
        ("vibrance", "Vibrance (%)", -100f, 100f),
        ("hue", "Hue (degrees)", -180f, 180f),
        ("invert", "Invert", 0f, 1f),
        ("invert_strength", "Invert Strength (%)", 0f, 100f),
        ("color_burn", "Color Burn (%)", 0f, 100f),
        ("burn_color.r", "Burn Color R", 0f, 1f),
        ("burn_color.g", "Burn Color G", 0f, 1f),
        ("burn_color.b", "Burn Color B", 0f, 1f)
    ];

    public float GetValue(string key) => key switch
    {
        "contrast" => Contrast,
        "brightness" => Brightness,
        "saturation" => Saturation,
        "vibrance" => Vibrance,
        "hue" => Hue,
        "invert" => Invert ? 1f : 0f,
        "invert_strength" => InvertStrength,
        "color_burn" => ColorBurn,
        "burn_color.r" => BurnColorR,
        "burn_color.g" => BurnColorG,
        "burn_color.b" => BurnColorB,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown color correction control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Color correction values must be finite.");

        switch (key)
        {
            case "contrast": Contrast = value; break;
            case "brightness": Brightness = value; break;
            case "saturation": Saturation = value; break;
            case "vibrance": Vibrance = value; break;
            case "hue": Hue = value; break;
            case "invert": Invert = value >= 0.5f; break;
            case "invert_strength": InvertStrength = Math.Clamp(value, 0f, 100f); break;
            case "color_burn": ColorBurn = Math.Clamp(value, 0f, 100f); break;
            case "burn_color.r": BurnColorR = Math.Clamp(value, 0f, 1f); break;
            case "burn_color.g": BurnColorG = Math.Clamp(value, 0f, 1f); break;
            case "burn_color.b": BurnColorB = Math.Clamp(value, 0f, 1f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown color correction control.");
        }
    }
}

public class FilmGrainSettings
{
    public float Strength = 0.15f;
    public float Saturation = 0.5f;
    public float Size = 1f;

    public float GetValue(string key) => key switch
    {
        "strength" => Strength,
        "saturation" => Saturation,
        "size" => Size,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown film grain control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Film grain values must be finite.");
        switch (key)
        {
            case "strength": Strength = value; break;
            case "saturation": Saturation = value; break;
            case "size": Size = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown film grain control.");
        }
    }
}

public class MotionBlurSettings
{
    public float ShutterAngle { get; set; } = 180f;

    public MotionBlurSettings Clone() => (MotionBlurSettings)MemberwiseClone();

    public static readonly (string Key, string Label, float Min, float Max)[] Controls =
    [
        ("shutter_angle", "Shutter Angle (degrees)", 0f, 360f)
    ];

    public float GetValue(string key) => key switch
    {
        "shutter_angle" => ShutterAngle,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown motion blur control.")
    };

    public void SetValue(string key, float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Motion blur values must be finite.");
        switch (key)
        {
            case "shutter_angle": ShutterAngle = Math.Clamp(value, 0f, 360f); break;
            default: throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown motion blur control.");
        }
    }
}

public enum CameraShakeMode
{
    Rotational = 0,
    Positional = 1,
    Both = 2
}

public class CameraShakeSettings
{
    public CameraShakeMode Mode = CameraShakeMode.Both;

    // Overall shake multiplier applied to all shake axes.
    public float Trauma = 1f;

    // For rotational shake these are radians. For positional shake these are world units.
    public vec3 Strength = new vec3(0.03f, 0.03f, 0.03f);

    // Per-axis angular/noise speed multipliers.
    public vec3 Speed = new vec3(3f, 3.5f, 2.5f);

    // Per-axis phase offsets for deterministic shake pattern variation.
    public vec3 Offset = vec3.Zero;
}

public class CameraEffect
{
    public bool Enabled = true;
    public CameraEffectType Type = CameraEffectType.CameraShake;
    public CameraShakeSettings Shake = new CameraShakeSettings();
    public FilmGrainSettings FilmGrain = new FilmGrainSettings();
    public DepthOfFieldSettings DepthOfField = new();
    public BloomSettings Bloom = new();
    public LensDirtSettings LensDirt = new();
    public VignetteSettings Vignette = new();
    public ChromaticAberrationSettings ChromaticAberration = new();
    public DistortSettings Distort = new();
    public PixelateSettings Pixelate = new();
    public HeatDistortSettings HeatDistort = new();
    public VhsSettings Vhs = new();
    public CinematicBarsSettings CinematicBars = new();
    public OutlineSettings Outline = new();
    public ColorCorrectionSettings ColorCorrection = new();
    public MotionBlurSettings MotionBlur = new();
}
