#version 330 core

out vec4 FragColor;

uniform sampler2D uDepth;
uniform float uNear;
uniform float uFar;
uniform float uRadius;
uniform float uStrength;
uniform vec3 uColor;
uniform float uRatio;
uniform float uRatioBalance;
uniform int uSampleCount;
uniform int uOutputMode;

float linearDepth(float depth)
{
    float z = depth * 2.0 - 1.0;
    return (2.0 * uNear * uFar) / (uFar + uNear - z * (uFar - uNear));
}

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    ivec2 lastPixel = textureSize(uDepth, 0) - 1;
    float rawCenter = texelFetch(uDepth, pixel, 0).r;
    if (rawCenter >= 0.999999 || uRadius <= 0.0 || uStrength <= 0.0) {
        if (uOutputMode == 1) {
            FragColor = vec4(0.0, 0.0, 0.0, 1.0);
            return;
        }
        discard;
    }

    float center = linearDepth(rawCenter);
    // Estimate local depth slope so flat/sloped surfaces do not self-occlude.
    // Explicit 2x2 differences: helper lanes after a depth discard and the native
    // rasterizer's quad orientation are not consistent across the graphics APIs.
    ivec2 paired = min(pixel ^ ivec2(1), lastPixel);
    float dzdx = (linearDepth(texelFetch(uDepth, ivec2(paired.x, pixel.y), 0).r) - center) *
        ((pixel.x & 1) == 0 ? 1.0 : -1.0);
    float dzdy = (linearDepth(texelFetch(uDepth, ivec2(pixel.x, paired.y), 0).r) - center) *
        ((pixel.y & 1) == 0 ? 1.0 : -1.0);
    float occlusion = 0.0;
    float weightSum = 0.0;
    int sampleCount = clamp(uSampleCount, 1, 128);
    const float goldenAngle = 2.39996323;
    const int maxSamples = 128;

    for (int i = 0; i < maxSamples; ++i)
    {
        if (i >= sampleCount)
            break;

        float t = (float(i) + 0.5) / float(sampleCount);
        float sampleRadius = uRadius * mix(sqrt(t), t, uRatioBalance);
        vec2 direction = vec2(cos(float(i) * goldenAngle), sin(float(i) * goldenAngle));
        vec2 pixelOffset = direction * sampleRadius;
        ivec2 samplePixel = clamp(pixel + ivec2(floor(pixelOffset + 0.5)), ivec2(0), lastPixel);
        float rawSample = texelFetch(uDepth, samplePixel, 0).r;
        if (rawSample >= 0.999999)
            continue;

        float sampleDepth = linearDepth(rawSample);
        float predicted = center + dzdx * pixelOffset.x + dzdy * pixelOffset.y;
        float delta = predicted - sampleDepth;
        float bias = max(0.0015, center * (0.0006 + uRatio * 0.0018));
        float rangeWeight = 1.0 - smoothstep(0.0, max(0.008, center * 0.06 + sampleRadius * 0.004), delta);
        float blocked = smoothstep(bias, bias * 5.0 + 0.001, delta);
        float weight = mix(1.0 - t, t, uRatioBalance) + 0.25;
        occlusion += blocked * rangeWeight * weight;
        weightSum += weight;
    }

    occlusion = clamp(occlusion / max(weightSum, 0.0001), 0.0, 1.0);
    occlusion = smoothstep(0.0, 1.0, occlusion);
    occlusion = pow(occlusion, mix(1.8, 0.55, uRatioBalance));

    float aoMask = clamp(occlusion * uStrength * 0.85, 0.0, 1.0);

    // Remove low-level baseline darkening so open/flat areas stay neutral.
    float floorAmount = mix(0.04, 0.01, uRatioBalance);
    aoMask = clamp((aoMask - floorAmount) / max(1.0 - floorAmount, 0.0001), 0.0, 1.0);
    if (uOutputMode == 1)
    {
        FragColor = vec4(vec3(aoMask), 1.0);
        return;
    }

    FragColor = vec4(clamp(uColor, 0.0, 1.0), aoMask);
}
