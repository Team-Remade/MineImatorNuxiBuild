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

float estimateDepthSlope(ivec2 pixel, float rawCenter, ivec2 axis, ivec2 lastPixel)
{
    float bestError = 3.402823e38;
    float bestSlope = 0.0;
    for (int direction = -1; direction <= 1; direction += 2)
    {
        ivec2 nearPixel = pixel + axis * direction;
        ivec2 farPixel = pixel + axis * (direction * 2);
        if (any(lessThan(nearPixel, ivec2(0))) || any(greaterThan(nearPixel, lastPixel)) ||
            any(lessThan(farPixel, ivec2(0))) || any(greaterThan(farPixel, lastPixel)))
            continue;

        float rawNear = texelFetch(uDepth, nearPixel, 0).r;
        float rawFar = texelFetch(uDepth, farPixel, 0).r;
        if (rawNear >= 0.999999 || rawFar >= 0.999999)
            continue;

        float firstStep = rawNear - rawCenter;
        float nextStep = rawFar - rawNear;
        float error = abs(firstStep - nextStep);
        if (error < bestError)
        {
            bestError = error;
            bestSlope = (rawFar - rawCenter) / (2.0 * float(direction));
        }
    }

    return bestError <= 0.000002 ? bestSlope : 0.0;
}

float depthDiscontinuity(ivec2 pixel, float rawCenter, float dzdx, float dzdy, ivec2 lastPixel, float center)
{
    float mismatch = 0.0;
    for (int axis = 0; axis < 2; ++axis)
    {
        ivec2 axisStep = axis == 0 ? ivec2(1, 0) : ivec2(0, 1);
        float slope = axis == 0 ? dzdx : dzdy;
        for (int direction = -1; direction <= 1; direction += 2)
        {
            ivec2 neighborPixel = pixel + axisStep * direction;
            if (any(lessThan(neighborPixel, ivec2(0))) || any(greaterThan(neighborPixel, lastPixel)))
                continue;

            float rawNeighbor = texelFetch(uDepth, neighborPixel, 0).r;
            if (rawNeighbor >= 0.999999)
            {
                mismatch = max(mismatch, center);
                continue;
            }

            float predictedRaw = clamp(rawCenter + slope * float(direction), 0.0, 0.999999);
            mismatch = max(mismatch, abs(linearDepth(rawNeighbor) - linearDepth(predictedRaw)));
        }
    }
    return mismatch;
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
    // Device depth is affine across a projected plane. Prefer a one-sided slope
    // whose next texel continues the same plane, rather than crossing a face edge.
    float dzdx = estimateDepthSlope(pixel, rawCenter, ivec2(1, 0), lastPixel);
    float dzdy = estimateDepthSlope(pixel, rawCenter, ivec2(0, 1), lastPixel);
    float edgeMismatch = depthDiscontinuity(pixel, rawCenter, dzdx, dzdy, lastPixel, center);
    float edgeThreshold = max(0.008, center * 0.004);
    float edgeWeight = 1.0 - smoothstep(edgeThreshold, edgeThreshold * 4.0, edgeMismatch);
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
        ivec2 samplePixel = pixel + ivec2(floor(pixelOffset + 0.5));
        if (any(lessThan(samplePixel, ivec2(0))) || any(greaterThan(samplePixel, lastPixel)))
            continue;
        ivec2 sampleOffset = samplePixel - pixel;
        if (all(equal(sampleOffset, ivec2(0))))
            continue;

        float rawSample = texelFetch(uDepth, samplePixel, 0).r;
        if (rawSample >= 0.999999)
            continue;

        float sampleDepth = linearDepth(rawSample);
        float predictedRaw = clamp(rawCenter + dzdx * float(sampleOffset.x) + dzdy * float(sampleOffset.y), 0.0, 0.999999);
        float predicted = linearDepth(predictedRaw);
        float delta = predicted - sampleDepth;
        float bias = max(0.0015, center * (0.0006 + uRatio * 0.0018));
        float sampleDistance = length(vec2(sampleOffset));
        float rangeWeight = 1.0 - smoothstep(0.0, max(0.008, center * 0.06 + sampleDistance * 0.004), delta);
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
    aoMask = clamp((aoMask - floorAmount) / max(1.0 - floorAmount, 0.0001), 0.0, 1.0) * edgeWeight;
    if (uOutputMode == 1)
    {
        FragColor = vec4(vec3(aoMask), 1.0);
        return;
    }

    FragColor = vec4(clamp(uColor, 0.0, 1.0), aoMask);
}
