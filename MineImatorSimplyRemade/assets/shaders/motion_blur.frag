#version 330 core

out vec4 FragColor;
uniform sampler2D uScene;
uniform sampler2D uDepth;
uniform vec2 uResolution;
uniform vec2 uClip;
uniform vec4 uCameraLens; // current tan-half-FOV, previous tan-half-FOV, aspect, shutter fraction
uniform mat4 uCurrentInverseView;
uniform mat4 uPreviousView;

float linearDepth(float depth)
{
    return uClip.x / (1.0 - depth + depth * uClip.x / uClip.y);
}

void main()
{
    vec2 uv = gl_FragCoord.xy / uResolution;
    float depthSample = textureLod(uDepth, uv, 0.0).r;
    float depth = linearDepth(depthSample);
    vec2 ndc = uv * 2.0 - 1.0;
    vec3 currentDirection = normalize(vec3(ndc.x * uCameraLens.z * uCameraLens.x,
        ndc.y * uCameraLens.x, -1.0));
    bool sky = depthSample >= 0.999999;
    vec4 currentViewPosition = sky
        ? vec4(currentDirection, 0.0)
        : vec4(currentDirection * depth / max(-currentDirection.z, 0.00001), 1.0);
    vec4 previousViewPosition = uPreviousView * (uCurrentInverseView * currentViewPosition);
    if (previousViewPosition.z >= -uClip.x || previousViewPosition.z <= -uClip.y)
    {
        FragColor = textureLod(uScene, uv, 0.0);
        return;
    }

    float previousDepth = -previousViewPosition.z;
    vec2 previousNdc = vec2(previousViewPosition.x / (previousDepth * uCameraLens.y * uCameraLens.z),
        previousViewPosition.y / (previousDepth * uCameraLens.y));
    vec2 previousUv = previousNdc * 0.5 + 0.5;
    if (any(isnan(previousUv)) || any(isinf(previousUv)))
    {
        FragColor = textureLod(uScene, uv, 0.0);
        return;
    }

    vec2 motion = (previousUv - uv) * uCameraLens.w;
    float maxDistance = min(uResolution.x, uResolution.y) * 0.2;
    float motionPixels = length(motion * uResolution);
    if (motionPixels < 0.25)
    {
        FragColor = textureLod(uScene, uv, 0.0);
        return;
    }
    if (motionPixels > maxDistance)
        motion *= maxDistance / motionPixels;

    vec4 center = textureLod(uScene, uv, 0.0);
    vec3 premultiplied = center.rgb * center.a;
    float alpha = center.a;
    float weight = 1.0;
    const int sampleCount = 8;
    for (int i = 0; i < sampleCount; ++i)
    {
        vec2 sampleUv = uv + motion * (float(i + 1) / float(sampleCount));
        if (any(lessThan(sampleUv, vec2(0.0))) || any(greaterThan(sampleUv, vec2(1.0))))
            continue;

        float sampleDepth = linearDepth(textureLod(uDepth, sampleUv, 0.0).r);
        if (!sky && abs(sampleDepth - depth) > max(0.05, depth * 0.05))
            continue;
        vec4 sampleColor = textureLod(uScene, sampleUv, 0.0);
        premultiplied += sampleColor.rgb * sampleColor.a;
        alpha += sampleColor.a;
        weight += 1.0;
    }

    float outputAlpha = alpha / weight;
    FragColor = vec4(outputAlpha > 0.00001 ? premultiplied / alpha : vec3(0.0), outputAlpha);
}