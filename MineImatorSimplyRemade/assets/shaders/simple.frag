#version 330 core

in vec3 vNormal;
in vec3 vFragPos;
#ifndef NX_VELDRID_NO_SHADER_GRAPH
in vec3 vShaderPosition;
#endif
in vec2 vTexCoord;
in vec4 vShadowCoord;

uniform vec3  uAlbedo;
uniform vec4  uBlendColor;
uniform vec4  uMixColor;
uniform vec3 uMultiplyHsv;
uniform vec3 uAddRgb;
uniform vec3 uAddHsv;
uniform vec3 uSubtractRgb;
uniform vec3 uSubtractHsv;

#include "material_colors.glsl"
#include "water_waves.glsl"
uniform float uAlpha;
uniform bool  uPremultiplyBlend;
uniform bool  uAlphaClipEnabled;
uniform float uAlphaClipThreshold;
uniform bool  uAlphaHashed;

float alphaCutoff()
{
    if (!uAlphaClipEnabled) return 0.0;
    if (!uAlphaHashed) return uAlphaClipThreshold;
    return fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
}
uniform bool  uBendEnabled;
uniform bool  uBendSharp;
uniform bool  uEmissionEnabled;
uniform vec3  uEmissionColor;
uniform float uEmissionEnergy;
uniform bool  uEmissionIndirectOnly;
uniform float uMetallic;
uniform float uRoughness;
uniform float uReflection;
uniform float uTransmission;
uniform float uIor;
uniform float uSpecular;
uniform float uRefractionDepth;
uniform bool  uPbrEnabled;
uniform float uNormalStrength;
uniform float uOcclusionStrength;
uniform float uHeightScale;
uniform float uSSS;
uniform vec3  uSSSRadius;
uniform vec3  uSSSColor;
uniform float uSSSHighlight;
uniform float uSSSHighlightStrength;
uniform bool  uSSSEnabled;
uniform int   uSSSBlurSamples;
uniform float uSSSStrength;
uniform float uSSSDesaturation;
uniform float uSSSColorThreshold;
uniform vec3  uSSSGlobalRadius;
uniform float uSSSHighlightSize;
uniform float uSSSGlobalHighlightStrength;
uniform float uSSSHighlightSharpness;
uniform float uSSSHighlightDesaturation;
uniform float uSSSHighlightColorThreshold;
uniform float uSSSAbsorption;
uniform sampler2D uShadowMap;
uniform sampler2D uCustomFillShadowMap;
uniform bool uUseCustomFillShadows;
uniform bool  uUseShadowMap;
uniform bool  uTransparentShadows;
uniform float uShadowBlurStrength;

uniform bool  uIsUnlit;
uniform bool  uEndPortalSurface;
uniform float uEffectTime;
uniform bool uDefaultWaterMaterial;
uniform vec4 uWaterWaves;
#ifndef NX_VELDRID_NO_SHADER_GRAPH
uniform vec4 uRtxWaterOptics; // Linear transmission tint and transmission amount.
#endif
uniform sampler2D uGlintTexture;
uniform bool uUseEnchantmentGlint;
uniform float uGlintScale;
uniform float uGlintSpeed;
uniform float uGlintStrength;
#include "end_portal.glsl"
uniform vec3 uCameraPosition, uFogColor, uHeightFogColor;
uniform bool uFogEnabled, uHeightFogEnabled;
uniform float uFogDistance, uFogFadeSize, uFogHeight, uHeightFogSize, uHeightFogOffset;

layout(std140) uniform SceneData {
    mat4  uLightSpaceMatrix;
    vec3  uAmbient;
    float _pad0;
    vec3  uLightDir;
    float _pad1;
    vec3  uLightColor;
    float _pad2;
    vec3  uSunFillLightDir;
    float _pad3;
    vec3  uSunFillLightColor;
    float _pad4;
    vec3  uMoonFillLightDir;
    float _pad5;
    vec3  uMoonFillLightColor;
    float _pad6;
    int   uShadowDebugMode;
    int   uMainLightCastsShadows;
    int   uSunFillLightCastsShadows;
    int   uMoonFillLightCastsShadows;
    int   uCustomFillLightCount;
    int   uCustomFillShadowCount;
    vec4  uCustomFillLights[40];
    mat4  uCustomFillShadowMatrices[2];
};

uniform sampler2D uTexture;
uniform bool      uUseTexture;
uniform sampler2D uNormalTexture;
uniform bool      uUseNormalTexture;
uniform sampler2D uEmissionTexture;
uniform bool      uUseEmissionTexture;
uniform sampler2D uSurfaceTexture;
uniform bool      uUseSurfaceTexture;
uniform sampler2D uAlphaMask;
uniform bool      uUseAlphaMask;
uniform bool      uIsTextAlphaMask;
uniform vec4      uTextOutlineColor;

#define MAX_POINT_LIGHTS 32
#define MAX_POINT_SHADOWS 8

uniform int   uPointLightCount;
uniform vec3  uPointLightPos[MAX_POINT_LIGHTS];
uniform vec3  uPointLightColor[MAX_POINT_LIGHTS];
uniform float uPointLightRange[MAX_POINT_LIGHTS];
uniform float uPointLightEnergy[MAX_POINT_LIGHTS];
uniform float uPointLightIndirectEnergy[MAX_POINT_LIGHTS];
uniform float uPointLightSpecular[MAX_POINT_LIGHTS];
uniform int   uPointLightRealisticFalloff[MAX_POINT_LIGHTS];
uniform ivec4 uPointLightShadowIndices[8];
uniform vec3  uPointLightDir[MAX_POINT_LIGHTS];
uniform float uPointLightSpotCosOuter[MAX_POINT_LIGHTS];
uniform float uPointLightSpotCosInner[MAX_POINT_LIGHTS];
uniform samplerCube uPointShadowMaps[MAX_POINT_SHADOWS];
uniform bool  uIndirectWorldEnabled;
uniform float uIndirectWorldStrength;

int pointLightShadowIndex(int lightIndex)
{
    int group = lightIndex / 4;
    int lane = lightIndex - group * 4;
    if (group == 0) return uPointLightShadowIndices[0][lane];
    if (group == 1) return uPointLightShadowIndices[1][lane];
    if (group == 2) return uPointLightShadowIndices[2][lane];
    if (group == 3) return uPointLightShadowIndices[3][lane];
    if (group == 4) return uPointLightShadowIndices[4][lane];
    if (group == 5) return uPointLightShadowIndices[5][lane];
    if (group == 6) return uPointLightShadowIndices[6][lane];
    return uPointLightShadowIndices[7][lane];
}

layout(location = 0) out vec4 FragColor;
layout(location = 1) out vec4 GiAlbedo;
layout(location = 2) out vec4 GiRadiance;
layout(location = 3) out vec4 OutlineNormal;

#ifndef NX_VELDRID_NO_SHADER_GRAPH
#include "shader_graph.glsl"
#endif
// Copy of the scene drawn so far, captured before transmissive custom-shader surfaces.
#ifndef NX_VELDRID_NO_SHADER_GRAPH
uniform sampler2D uShaderGraphSceneColor;
uniform mat4 uViewProj;
uniform vec2 uOpticsViewportOrigin;
uniform vec4 uReflectionTraceSettings; // Step count, edge fade, thickness in blocks, bounce count.
#endif
uniform bool uShaderGraphSceneColorAvailable;
// Fog volumes: the range pass records near/far surface distances, the march pass uses them with the scene depth.
uniform bool uFogVolumeRangePass, uFogVolumeMarch, uFogInvertFaces;
uniform sampler2D uFogRange, uFogSceneDepth;
uniform vec2 uFogOrigin;
uniform mat4 uFogInverseViewProj;
// Set per fragment by custom shaders; the defaults reproduce the standard material.
float gDielectricF0 = 0.04;
float gDiffuseWeight = 1.0;

// Match the display-encoded scene / linear GI convention used by indirect_denoise.frag.
vec3 toLinear(vec3 color) { return pow(max(color, vec3(0.0)), vec3(2.2)); }
vec3 toDisplay(vec3 color) { return pow(max(color, vec3(0.0)), vec3(1.0 / 2.2)); }

vec3 safeDirection(vec3 direction, vec3 fallback)
{
    float lengthSquared = dot(direction, direction);
    return lengthSquared > 1e-20 ? direction * inversesqrt(lengthSquared) : fallback;
}

#ifndef NX_VELDRID_NO_SHADER_GRAPH
float reflectionEdgeFade(vec2 uv)
{
    float width = 0.5 * uReflectionTraceSettings.y;
    vec2 edge = min(uv, 1.0 - uv);
    return width > 0.0 ? smoothstep(0.0, width, min(edge.x, edge.y)) : 1.0;
}

bool reflectionDepthAt(vec4 clip, out vec2 uv, out float rayDepth, out float sceneDepth)
{
    if (clip.w <= 1e-6) return false;
    vec3 screen = clip.xyz / clip.w * 0.5 + 0.5;
    uv = screen.xy;
    rayDepth = screen.z;
    if (any(lessThan(screen, vec3(0.0))) || any(greaterThanEqual(screen, vec3(1.0)))) return false;
    sceneDepth = textureLod(uFogSceneDepth, uv, 0.0).r;
    return true;
}

bool traceReflection(mat4 viewProj, vec3 origin, vec3 direction, out vec2 hitUv, out vec3 hitPosition)
{
    vec4 start = viewProj * vec4(origin, 1.0);
    vec4 delta = viewProj * vec4(direction, 0.0);
    int steps = int(uReflectionTraceSettings.x);
    float previous = 0.0;
    bool wasInFront = true;
    for (int step = 1; step <= steps; ++step) {
        float fraction = float(step) / float(steps);
        float distance = 64.0 * fraction * fraction * fraction;
        vec2 uv;
        float rayDepth, sceneDepth;
        if (!reflectionDepthAt(start + distance * delta, uv, rayDepth, sceneDepth)) break;
        bool inFront = rayDepth < sceneDepth;
        if (wasInFront && !inFront) {
            float nearHit = previous, farHit = distance;
            for (int refine = 0; refine < 5; ++refine) {
                float middle = (nearHit + farHit) * 0.5;
                vec2 middleUv;
                float middleRay, middleScene;
                if (!reflectionDepthAt(start + middle * delta, middleUv, middleRay, middleScene) ||
                    middleRay < middleScene) {
                    nearHit = middle;
                } else {
                    farHit = middle;
                    uv = middleUv;
                    sceneDepth = middleScene;
                }
            }
            vec4 world = uFogInverseViewProj * vec4(uv * 2.0 - 1.0, sceneDepth * 2.0 - 1.0, 1.0);
            vec3 position = world.xyz / world.w;
            // A depth discontinuity can look like a hit even when the ray is far behind the surface.
            if (length(position - (origin + direction * farHit)) <= uReflectionTraceSettings.z &&
                length(position - origin) > 0.025) {
                hitUv = uv;
                hitPosition = position;
                return true;
            }
        }
        previous = distance;
        wasInFront = inFront;
    }
    return false;
}

vec3 readReflectionTap(vec2 uv, bool requireHit, vec3 center)
{
    if (requireHit && (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))))
        return center;
    return textureLod(uShaderGraphSceneColor, clamp(uv, 0.0, 1.0), 0.0).rgb;
}

vec3 readReflectionColor(vec2 uv, float blur, bool requireHit)
{
    vec3 center = textureLod(uShaderGraphSceneColor, clamp(uv, 0.0, 1.0), 0.0).rgb;
    if (blur <= 0.0) return center;
    vec2 size = vec2(textureSize(uShaderGraphSceneColor, 0));
    vec2 radius = (blur * blur * 0.02) * vec2(size.y / size.x, 1.0);
    vec3 taps = readReflectionTap(uv + vec2(radius.x, 0.0), requireHit, center)
              + readReflectionTap(uv - vec2(radius.x, 0.0), requireHit, center)
              + readReflectionTap(uv + vec2(0.0, radius.y), requireHit, center)
              + readReflectionTap(uv - vec2(0.0, radius.y), requireHit, center);
    return (center * 2.0 + taps) / 6.0;
}

float waterSampleDepth(ivec2 texel, vec2 size, vec3 surfaceNormal)
{
    float depth = texelFetch(uFogSceneDepth, texel, 0).r;
    if (depth >= 1.0) return 1.0;
    vec2 uv = (vec2(texel) + 0.5) / size;
    vec4 world = uFogInverseViewProj * vec4(uv * 2.0 - 1.0, depth * 2.0 - 1.0, 1.0);
    if (abs(world.w) < 1e-6) return 0.0;
    return dot(vFragPos - world.xyz / world.w, surfaceNormal);
}

vec4 sampleWaterTransmissionTexel(ivec2 texel, vec2 size, vec3 surfaceNormal, vec4 fallbackColor)
{
    // Validate before filtering so foreground texels cannot bleed into a valid refraction sample.
    float weight = smoothstep(0.0, 0.08, waterSampleDepth(texel, size, surfaceNormal));
    return mix(fallbackColor, texelFetch(uShaderGraphSceneColor, texel, 0), weight);
}

vec4 sampleWaterTransmissionTap(vec2 uv, vec2 size, vec3 surfaceNormal, vec4 fallbackColor)
{
    // At the viewport boundary, fade to the undistorted pixel instead of stretching the last row/column.
    vec2 edge = min(uv, 1.0 - uv) * size;
    float visibility = smoothstep(0.5, 2.5, min(edge.x, edge.y));
    if (visibility <= 0.0) return fallbackColor;

    vec2 samplePosition = uv * size - 0.5;
    ivec2 texel = ivec2(floor(samplePosition));
    vec2 frac = fract(samplePosition);
    vec4 lower = mix(sampleWaterTransmissionTexel(texel, size, surfaceNormal, fallbackColor),
        sampleWaterTransmissionTexel(texel + ivec2(1, 0), size, surfaceNormal, fallbackColor), frac.x);
    vec4 upper = mix(sampleWaterTransmissionTexel(texel + ivec2(0, 1), size, surfaceNormal, fallbackColor),
        sampleWaterTransmissionTexel(texel + ivec2(1, 1), size, surfaceNormal, fallbackColor), frac.x);
    return mix(fallbackColor, mix(lower, upper, frac.y), visibility);
}

vec4 sampleWaterTransmission(vec2 target, vec2 pixelUv, vec2 size, vec2 radius, vec3 surfaceNormal)
{
    vec4 fallbackColor = textureLod(uShaderGraphSceneColor, pixelUv, 0.0);
    if (uReflectionTraceSettings.w <= 0.0) return fallbackColor;
    // A fixed refraction offset overshoots shallow beds and leaves a detached strip along the shore.
    float depth = waterSampleDepth(ivec2(pixelUv * size), size, surfaceNormal);
    float distortion = smoothstep(0.0, 0.25, depth);
    if (distortion <= 0.0) return fallbackColor;
    target = mix(pixelUv, target, distortion);
    radius *= distortion;
    vec4 center = sampleWaterTransmissionTap(target, size, surfaceNormal, fallbackColor);
    if (all(lessThan(radius * size, vec2(0.5)))) return center;
    return (center * 2.0 +
        sampleWaterTransmissionTap(target + vec2(radius.x, 0.0), size, surfaceNormal, fallbackColor) +
        sampleWaterTransmissionTap(target - vec2(radius.x, 0.0), size, surfaceNormal, fallbackColor) +
        sampleWaterTransmissionTap(target + vec2(0.0, radius.y), size, surfaceNormal, fallbackColor) +
        sampleWaterTransmissionTap(target - vec2(0.0, radius.y), size, surfaceNormal, fallbackColor)) / 6.0;
}

vec3 sampleReflection(mat4 viewProj, vec3 position, vec3 normal, vec3 direction, vec2 fallbackUv, float blur,
                      bool requireHit, out float fade)
{
    vec2 uv;
    vec3 hit;
    int bounces = int(uReflectionTraceSettings.w);
    if (bounces == 0 || !traceReflection(viewProj, position + normal * 0.01, direction, uv, hit)) {
        if (requireHit) {
            fade = 0.0;
            return vec3(0.0);
        }
        fade = reflectionEdgeFade(fallbackUv);
        return readReflectionColor(fallbackUv, blur, false);
    }

    fade = reflectionEdgeFade(uv);
    vec3 previousColor = readReflectionColor(uv, blur, requireHit);
    vec3 color = previousColor;
    float weight = 1.0;
    for (int bounce = 1; bounce < bounces; ++bounce) {
        vec4 surface = textureLod(uFogRange, uv, 0.0);
        if (surface.a <= 1.0) break;
        vec3 n = safeDirection(surface.xyz * 2.0 - 1.0, -direction);
        float incidence = dot(-direction, n);
        if (incidence <= 0.0) break;
        direction = reflect(direction, n);
        vec3 nextHit;
        if (!traceReflection(viewProj, hit + n * 0.01, direction, uv, nextHit)) break;
        hit = nextHit;
        weight *= (surface.a - 1.0) * mix(0.04, 1.0, pow(1.0 - incidence, 5.0)) * reflectionEdgeFade(uv);
        vec3 nextColor = readReflectionColor(uv, blur, requireHit);
        color += weight * (nextColor - previousColor);
        previousColor = nextColor;
    }
    return color;
}
#endif

vec3 pbrLighting(vec3 normal, vec3 view, vec3 light, vec3 albedo, vec3 diffuseTint,
                 float roughness, float metallic, out vec3 diffuse)
{
    const float PI = 3.14159265359;
    float nDotL = max(dot(normal, light), 0.0);
    float nDotV = max(dot(normal, view), 0.0);
    diffuse = vec3(0.0);
    if (nDotL <= 0.0 || nDotV <= 0.0) return vec3(0.0);
    vec3 halfVector = safeDirection(view + light, normal);
    float nDotH = clamp(dot(normal, halfVector), 0.0, 1.0);
    float vDotH = clamp(dot(view, halfVector), 0.0, 1.0);
    vec3 f0 = mix(vec3(gDielectricF0), albedo, metallic);
    vec3 fresnel = f0 + (1.0 - f0) * pow(1.0 - vDotH, 5.0);
    float a = roughness * roughness;
    float a2 = a * a;
    // This form avoids cancellation at nDotH=1 with small roughness.
    float denominator = (1.0 - nDotH * nDotH) + nDotH * nDotH * a2;
    float distribution = a2 / max(PI * denominator * denominator, 1e-12);
    // Height-correlated Smith GGX visibility, already divided by 4*NdotL*NdotV.
    float smithV = nDotL * sqrt(nDotV * nDotV * (1.0 - a2) + a2);
    float smithL = nDotV * sqrt(nDotL * nDotL * (1.0 - a2) + a2);
    float visibility = 0.5 / max(smithV + smithL, 1e-6);
    diffuse = (1.0 - fresnel) * (1.0 - metallic) * gDiffuseWeight * albedo * diffuseTint * (nDotL / PI);
    return diffuse + distribution * visibility * fresnel * nDotL;
}

vec4 shadowBilinearWeights(vec2 fraction)
{
    return vec4((1.0 - fraction.x) * (1.0 - fraction.y),
                fraction.x * (1.0 - fraction.y),
                (1.0 - fraction.x) * fraction.y,
                fraction.x * fraction.y);
}

void directionalShadowDepths(vec2 uv, out vec3 d0, out vec3 d1, out vec3 d2, out vec3 d3, out vec4 weights)
{
    vec2 size = vec2(textureSize(uShadowMap, 0));
    vec2 texel = uv * size - 0.5;
    vec2 baseUv = (floor(texel) + 0.5) / size;
    vec2 stepUv = 1.0 / size;
    weights = shadowBilinearWeights(fract(texel));
    vec4 depth = textureLod(uShadowMap, baseUv, 0.0);
    d0 = uTransparentShadows ? depth.rgb : vec3(depth.r);
    depth = textureLod(uShadowMap, baseUv + vec2(stepUv.x, 0.0), 0.0);
    d1 = uTransparentShadows ? depth.rgb : vec3(depth.r);
    depth = textureLod(uShadowMap, baseUv + vec2(0.0, stepUv.y), 0.0);
    d2 = uTransparentShadows ? depth.rgb : vec3(depth.r);
    depth = textureLod(uShadowMap, baseUv + stepUv, 0.0);
    d3 = uTransparentShadows ? depth.rgb : vec3(depth.r);
}

vec3 directionalShadowColorAt(vec2 uv)
{
    vec4 depth = textureLod(uShadowMap, uv, 0.0);
    return uTransparentShadows ? depth.rgb : vec3(depth.r);
}

vec3 directionalShadowVisibility(vec2 uv, float compareDepth)
{
    vec2 size = vec2(textureSize(uShadowMap, 0));
    vec2 texel = uv * size - 0.5;
    vec2 baseUv = (floor(texel) + 0.5) / size;
    vec2 stepUv = 1.0 / size;
    vec4 weights = shadowBilinearWeights(fract(texel));
    vec3 threshold = vec3(compareDepth);
    vec3 visibility = vec3(lessThan(directionalShadowColorAt(baseUv), threshold)) * weights.x;
    visibility += vec3(lessThan(directionalShadowColorAt(baseUv + vec2(stepUv.x, 0.0)), threshold)) * weights.y;
    visibility += vec3(lessThan(directionalShadowColorAt(baseUv + vec2(0.0, stepUv.y)), threshold)) * weights.z;
    visibility += vec3(lessThan(directionalShadowColorAt(baseUv + stepUv), threshold)) * weights.w;
    return visibility;
}

vec3 calculateShadow(vec3 norm, vec3 lightDir) {
    if (!uUseShadowMap) return vec3(0.0);

    vec3 projCoords = vShadowCoord.xyz / max(vShadowCoord.w, 0.0001);
    projCoords = projCoords * 0.5 + 0.5;

    if (projCoords.z > 1.0 || projCoords.z < 0.0 || projCoords.x < 0.0 || projCoords.x > 1.0 || projCoords.y < 0.0 || projCoords.y > 1.0)
        return vec3(0.0);

    float currentDepth = projCoords.z;
    float bias = max(0.0025 * (1.0 - dot(norm, lightDir)), 0.0007);
    vec2 texelSize = 1.0 / vec2(textureSize(uShadowMap, 0));

    vec3 shadow = vec3(0.0);
    for (int x = -1; x <= 1; x++) {
        for (int y = -1; y <= 1; y++) {
            vec2 sampleUv = projCoords.xy + vec2(x, y) * texelSize * uShadowBlurStrength;
            if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0)
                continue;

            shadow += directionalShadowVisibility(sampleUv, currentDepth - bias);
        }
    }

    shadow /= 9.0;

    // Smoothly fade out shadow at the boundaries of the light space frustum
    vec2 edgeDist = min(projCoords.xy, vec2(1.0) - projCoords.xy);
    float edgeFade = clamp(min(edgeDist.x, edgeDist.y) * 20.0, 0.0, 1.0);
    return shadow * edgeFade;
}

vec3 customFillShadow(vec3 world, int slot, float bias, bool filterShadow)
{
    if (!uUseCustomFillShadows || slot <= 0 || slot > uCustomFillShadowCount)
        return vec3(0.0);
    vec4 clip = uCustomFillShadowMatrices[slot - 1] * vec4(world, 1.0);
    vec3 proj = clip.xyz / max(clip.w, 0.0001) * 0.5 + 0.5;
    if (any(lessThan(proj, vec3(0.0))) || any(greaterThan(proj, vec3(1.0))))
        return vec3(0.0);

    // Keep every tap in its own tile, even when the blur kernel crosses the seam.
    ivec2 atlasSize = textureSize(uCustomFillShadowMap, 0);
    ivec2 tileSize = ivec2(atlasSize.y);
    ivec2 origin = ivec2((slot - 1) * tileSize.x, 0);
    float depth = proj.z - bias;
    int radius = filterShadow ? 1 : 0;
    vec3 shadow = vec3(0.0);
    for (int y = -radius; y <= radius; y++) {
        for (int x = -radius; x <= radius; x++) {
            ivec2 texel = clamp(ivec2(floor(proj.xy * vec2(tileSize) + vec2(x, y) * uShadowBlurStrength)),
                ivec2(0), tileSize - 1);
            vec3 stored = texelFetch(uCustomFillShadowMap, origin + texel, 0).rgb;
            shadow += vec3(lessThan(uTransparentShadows ? stored : vec3(stored.r), vec3(depth)));
        }
    }

    vec2 edgeDist = min(proj.xy, vec2(1.0) - proj.xy);
    return shadow * clamp(min(edgeDist.x, edgeDist.y) * 20.0, 0.0, 1.0) / (filterShadow ? 9.0 : 1.0);
}

float customFillCoverage(int index, vec3 world)
{
    int offset = index * 5;
    if (uCustomFillLights[offset + 1].w < 0.5)
        return 1.0;
    vec4 positionWidth = uCustomFillLights[offset + 2];
    vec4 rightHeight = uCustomFillLights[offset + 3];
    vec4 upRange = uCustomFillLights[offset + 4];
    vec3 delta = world - positionWidth.xyz;
    float depth = dot(delta, -uCustomFillLights[offset].xyz);
    float range = upRange.w;
    if (depth < 0.0 || depth >= range)
        return 0.0;
    float edge = min(positionWidth.w - abs(dot(delta, rightHeight.xyz)),
                     rightHeight.w - abs(dot(delta, upRange.xyz)));
    float softness = max(min(positionWidth.w, rightHeight.w) * 0.08, 0.0005);
    float coverage = smoothstep(0.0, softness, edge);
    float rangeSoftness = max(min(range, min(positionWidth.w, rightHeight.w)), 0.001);
    return coverage * (1.0 - smoothstep(range - rangeSoftness, range, depth));
}

vec3 samplePointShadowCubeColor(int shadowIndex, vec3 lightToFrag)
{
    vec3 depth = vec3(1.0);
    if (shadowIndex == 0) depth = textureLod(uPointShadowMaps[0], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 1) depth = textureLod(uPointShadowMaps[1], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 2) depth = textureLod(uPointShadowMaps[2], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 3) depth = textureLod(uPointShadowMaps[3], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 4) depth = textureLod(uPointShadowMaps[4], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 5) depth = textureLod(uPointShadowMaps[5], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 6) depth = textureLod(uPointShadowMaps[6], lightToFrag, 0.0).rgb;
    else if (shadowIndex == 7) depth = textureLod(uPointShadowMaps[7], lightToFrag, 0.0).rgb;
    return uTransparentShadows ? depth : vec3(depth.r);
}

float pointShadowMapSize(int shadowIndex)
{
    if (shadowIndex == 0) return float(textureSize(uPointShadowMaps[0], 0).x);
    if (shadowIndex == 1) return float(textureSize(uPointShadowMaps[1], 0).x);
    if (shadowIndex == 2) return float(textureSize(uPointShadowMaps[2], 0).x);
    if (shadowIndex == 3) return float(textureSize(uPointShadowMaps[3], 0).x);
    if (shadowIndex == 4) return float(textureSize(uPointShadowMaps[4], 0).x);
    if (shadowIndex == 5) return float(textureSize(uPointShadowMaps[5], 0).x);
    if (shadowIndex == 6) return float(textureSize(uPointShadowMaps[6], 0).x);
    if (shadowIndex == 7) return float(textureSize(uPointShadowMaps[7], 0).x);
    return 1.0;
}

vec3 pointShadowFaceDirection(int face, vec2 uv)
{
    if (face == 0) return vec3(1.0, -uv.y, -uv.x);
    if (face == 1) return vec3(-1.0, -uv.y, uv.x);
    if (face == 2) return vec3(uv.x, 1.0, uv.y);
    if (face == 3) return vec3(uv.x, -1.0, -uv.y);
    if (face == 4) return vec3(uv.x, -uv.y, 1.0);
    return vec3(-uv.x, -uv.y, -1.0);
}

void pointShadowColorDepths(int shadowIndex, vec3 direction, float size, out vec3 d0, out vec3 d1,
                            out vec3 d2, out vec3 d3, out vec4 weights)
{
    vec3 magnitude = abs(direction);
    vec3 face = direction / max(max(magnitude.x, magnitude.y), magnitude.z);
    int faceIndex;
    vec2 faceUv;
    if (magnitude.x >= magnitude.y && magnitude.x >= magnitude.z) {
        faceIndex = direction.x >= 0.0 ? 0 : 1;
        faceUv = direction.x >= 0.0 ? vec2(-face.z, -face.y) : vec2(face.z, -face.y);
    } else if (magnitude.y >= magnitude.z) {
        faceIndex = direction.y >= 0.0 ? 2 : 3;
        faceUv = direction.y >= 0.0 ? vec2(face.x, face.z) : vec2(face.x, -face.z);
    } else {
        faceIndex = direction.z >= 0.0 ? 4 : 5;
        faceUv = direction.z >= 0.0 ? vec2(face.x, -face.y) : vec2(-face.x, -face.y);
    }
    vec2 texel = (faceUv * 0.5 + 0.5) * size - 0.5;
    vec2 center = (floor(texel) + 0.5) * (2.0 / size) - 1.0;
    vec2 step = vec2(2.0 / size);
    weights = shadowBilinearWeights(fract(texel));
    d0 = samplePointShadowCubeColor(shadowIndex, pointShadowFaceDirection(faceIndex, center));
    d1 = samplePointShadowCubeColor(shadowIndex, pointShadowFaceDirection(faceIndex, center + vec2(step.x, 0.0)));
    d2 = samplePointShadowCubeColor(shadowIndex, pointShadowFaceDirection(faceIndex, center + vec2(0.0, step.y)));
    d3 = samplePointShadowCubeColor(shadowIndex, pointShadowFaceDirection(faceIndex, center + step));
}

vec3 pointShadowSampleDirection(vec3 direction, int index, int sampleCount, float size)
{
    vec3 axis = abs(direction.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 tangent = normalize(cross(axis, direction));
    vec3 bitangent = cross(direction, tangent);
    float radius = sqrt(float(index) / float(sampleCount));
    float angle = float(index) * 2.399963;
    float spread = 2.0 * max(uShadowBlurStrength, 0.0) / size;
    return direction + (tangent * cos(angle) + bitangent * sin(angle)) * radius * spread;
}

vec3 calculatePointShadow(int shadowIndex, vec3 fragPos, vec3 lightPos, float farPlane, vec3 norm, vec3 lightDir)
{
    if (shadowIndex < 0 || shadowIndex >= MAX_POINT_SHADOWS) return vec3(0.0);

    vec3 lightToFrag = fragPos - lightPos;
    float currentDepth = length(lightToFrag);
    if (currentDepth <= 0.0001 || currentDepth >= farPlane) return vec3(0.0);

    float bias = max(0.05 * (1.0 - dot(norm, lightDir)), 0.02);
    float size = pointShadowMapSize(shadowIndex);
    vec3 direction = lightToFrag / currentDepth;
    vec3 shadow = vec3(0.0);
    for (int i = 0; i < 9; i++) {
        vec3 sampleDirection = pointShadowSampleDirection(direction, i, 9, size);
        vec4 weights;
        vec3 d0, d1, d2, d3;
        pointShadowColorDepths(shadowIndex, sampleDirection, size, d0, d1, d2, d3, weights);
        vec3 threshold = vec3((currentDepth - bias) / farPlane);
        shadow += vec3(lessThan(d0, threshold)) * weights.x;
        shadow += vec3(lessThan(d1, threshold)) * weights.y;
        shadow += vec3(lessThan(d2, threshold)) * weights.z;
        shadow += vec3(lessThan(d3, threshold)) * weights.w;
    }
    return shadow / 9.0;
}

float HGPhase(float cosTheta, float scatter)
{
    float g = clamp(scatter, 0.0, 0.99);
    float g2 = g * g;
    return (1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * cosTheta, 0.001), 1.5);
}

vec3 subsurfaceTransmission(vec3 thickness, float sss)
{
    // Mine-imator authors the radius in pixels, like imported positions (16 per block).
    vec3 radius = max(uSSSRadius * uSSSGlobalRadius * sss, vec3(0.001)) / 16.0;
    return exp(-max(thickness, vec3(0.0)) / radius);
}

vec3 filteredSubsurfaceTransmission(vec3 d0, vec3 d1, vec3 d2, vec3 d3, vec4 weights,
                                    float currentDepth, float depthRange, float sss)
{
    vec3 transmission = vec3(0.0);
    vec3 thickness = (vec3(currentDepth) - d0) * depthRange;
    transmission += subsurfaceTransmission(thickness, sss) * vec3(lessThan(d0, vec3(1.0))) * weights.x;
    thickness = (vec3(currentDepth) - d1) * depthRange;
    transmission += subsurfaceTransmission(thickness, sss) * vec3(lessThan(d1, vec3(1.0))) * weights.y;
    thickness = (vec3(currentDepth) - d2) * depthRange;
    transmission += subsurfaceTransmission(thickness, sss) * vec3(lessThan(d2, vec3(1.0))) * weights.z;
    thickness = (vec3(currentDepth) - d3) * depthRange;
    transmission += subsurfaceTransmission(thickness, sss) * vec3(lessThan(d3, vec3(1.0))) * weights.w;
    return transmission;
}

vec3 subsurfaceLighting(vec3 transmission, vec3 norm, vec3 lightDir, vec3 lightColor, vec3 viewDir)
{
    float backLighting = max(dot(-norm, lightDir), 0.0);
    float scatter = clamp((uSSSAbsorption + uSSSHighlight) * 0.5, 0.0, 0.99);
    scatter = pow(scatter, max(uSSSHighlightSize, 0.001));
    float phase = HGPhase(dot(viewDir, lightDir), scatter) / max(HGPhase(1.0, scatter), 0.001);
    phase = pow(clamp(phase, 0.0, 1.0), max(uSSSHighlightSharpness, 0.01));

    // Saturation controls must preserve light energy, especially for black lights.
    float lightLuma = dot(lightColor, vec3(0.299, 0.587, 0.114));
    vec3 tint = mix(lightColor, vec3(lightLuma), clamp(uSSSDesaturation, 0.0, 1.0));
    tint = mix(tint, vec3(lightLuma), clamp(uSSSColorThreshold, 0.0, 1.0));
    float highlightDesaturation = max(uSSSHighlightDesaturation, uSSSHighlightColorThreshold);
    tint = mix(tint, vec3(lightLuma), clamp(highlightDesaturation * phase, 0.0, 1.0));
    float strength = 1.25 * max(uSSSStrength, 0.0) * max(uSSSHighlightStrength, 0.0)
                   * max(uSSSGlobalHighlightStrength, 0.0);
    vec3 sssColor = uPbrEnabled && !uIsUnlit && !uIsTextAlphaMask ? toLinear(uSSSColor) : uSSSColor;
    return tint * sssColor * transmission * backLighting * phase * strength;
}

vec3 estimateDirectionalSubsurface(float sss)
{
    if (!uUseShadowMap || sss <= 0.0)
        return vec3(0.0);

    vec3 projCoords = vShadowCoord.xyz / max(vShadowCoord.w, 0.0001);
    projCoords = projCoords * 0.5 + 0.5;

    if (projCoords.z < 0.0 || projCoords.z > 1.0 || projCoords.x < 0.0 || projCoords.x > 1.0 || projCoords.y < 0.0 || projCoords.y > 1.0)
        return vec3(0.0);

    float currentDepth = projCoords.z;
    vec2 texelSize = 1.0 / vec2(textureSize(uShadowMap, 0));
    int sampleCount = clamp(uSSSBlurSamples, 0, 32);
    if (sampleCount <= 0)
        sampleCount = 1;

    // Orthographic shadow depths are normalized; recover the actual world distance.
    vec3 depthRow = vec3(uLightSpaceMatrix[0][2], uLightSpaceMatrix[1][2], uLightSpaceMatrix[2][2]);
    float depthRange = 2.0 / max(length(depthRow), 0.000001);
    vec3 transmission = vec3(0.0);
    float weightSum = 0.0;
    for (int i = 0; i < 32; i++) {
        if (i >= sampleCount)
            break;

        float fi = float(i);
        float radius = sampleCount == 1 ? 0.0 : sqrt(fi / float(sampleCount));
        float theta = fi * 2.399963;
        vec2 disk = vec2(cos(theta), sin(theta));
        vec2 offset = disk * radius * texelSize * max(uShadowBlurStrength, 0.0001);
        vec2 sampleUv = projCoords.xy + offset;
        if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0)
            continue;

        float w = 1.0 - radius;
        vec4 weights;
        vec3 d0, d1, d2, d3;
        directionalShadowDepths(sampleUv, d0, d1, d2, d3, weights);
        transmission += filteredSubsurfaceTransmission(d0, d1, d2, d3, weights,
            currentDepth, depthRange, sss) * w;
        weightSum += w;
    }
    return transmission / max(weightSum, 0.0001);
}

vec3 estimatePointSubsurface(
    vec3 fragPos,
    vec3 lightPos,
    float farPlane,
    int shadowIndex,
    float sss)
{
    if (shadowIndex < 0 || shadowIndex >= MAX_POINT_SHADOWS || sss <= 0.0)
        return vec3(0.0);

    vec3 lightToFrag = fragPos - lightPos;
    float currentDepth = length(lightToFrag);
    if (currentDepth <= 0.0001 || currentDepth >= farPlane)
        return vec3(0.0);

    float size = pointShadowMapSize(shadowIndex);
    vec3 direction = lightToFrag / currentDepth;
    int sampleCount = clamp(uSSSBlurSamples, 1, 32);
    vec3 transmission = vec3(0.0);
    float weightSum = 0.0;
    for (int i = 0; i < 32; i++) {
        if (i >= sampleCount)
            break;
        vec3 sampleDirection = pointShadowSampleDirection(direction, i, sampleCount, size);
        vec4 weights;
        vec3 d0, d1, d2, d3;
        pointShadowColorDepths(shadowIndex, sampleDirection, size, d0, d1, d2, d3, weights);
        float w = 1.0 - sqrt(float(i) / float(sampleCount));
        transmission += filteredSubsurfaceTransmission(d0, d1, d2, d3, weights,
            currentDepth / farPlane, farPlane, sss) * w;
        weightSum += w;
    }
    return transmission / max(weightSum, 0.0001);
}

bool materialFrame(vec3 normal, out mat3 frame)
{
    frame = mat3(1.0);
    vec3 dpdx = dFdx(vFragPos);
    vec3 dpdy = dFdy(vFragPos);
    vec2 duvdx = dFdx(vTexCoord);
    vec2 duvdy = dFdy(vTexCoord);
    float determinant = duvdx.x * duvdy.y - duvdx.y * duvdy.x;
    // Missing/collinear UVs cannot define a tangent frame.
    float uvScale = sqrt(dot(duvdx, duvdx) * dot(duvdy, duvdy));
    if (abs(determinant) <= max(uvScale * 0.000001, 1e-20)) return false;
    vec3 tangent = (dpdx * duvdy.y - dpdy * duvdx.y) / determinant;
    vec3 bitangent = (dpdy * duvdx.x - dpdx * duvdy.x) / determinant;
    tangent -= normal * dot(normal, tangent);
    if (dot(tangent, tangent) <= 1e-20 || dot(bitangent, bitangent) <= 1e-20) return false;
    tangent = normalize(tangent);
    float handedness = dot(cross(normal, tangent), bitangent);
    if (abs(handedness) <= 1e-20) return false;
    bitangent = cross(normal, tangent) * sign(handedness);
    frame = mat3(tangent, bitangent, normal);
    return true;
}

vec2 materialUv(vec3 normal, vec2 uvDx, vec2 uvDy)
{
    if (!uPbrEnabled || uIsUnlit || uIsTextAlphaMask || !uUseSurfaceTexture || uHeightScale == 0.0)
        return vTexCoord;
    mat3 frame;
    if (!materialFrame(normal, frame)) return vTexCoord;
    vec3 view = transpose(frame) * safeDirection(uCameraPosition - vFragPos, normal);
    float height = textureGrad(uSurfaceTexture, vTexCoord, uvDx, uvDy).a - 0.5;
    // Fade at grazing angles and bound the offset even for malformed/extreme input.
    float grazingFade = smoothstep(0.05, 0.25, abs(view.z));
    vec2 offset = view.xy / max(abs(view.z), 0.2) * height * clamp(uHeightScale, -0.1, 0.1) * grazingFade;
    float offsetLength = length(offset);
    offset *= min(1.0, 0.05 / max(offsetLength, 1e-6));
    return vTexCoord - offset;
}

vec3 mappedNormal(vec3 normal, vec2 uv, vec2 uvDx, vec2 uvDy)
{
    if (!uUseNormalTexture) return normal;
    mat3 frame;
    if (!materialFrame(normal, frame)) return normal;
    vec3 sampleNormal = textureGrad(uNormalTexture, uv, uvDx, uvDy).rgb * 2.0 - 1.0;
    if (uNormalStrength <= 0.0) return normal;
    if (uNormalStrength != 1.0) {
        sampleNormal.xy *= min(uNormalStrength, 8.0);
        sampleNormal.z = max(sampleNormal.z, 0.0001);
    }
    vec3 mapped = frame * sampleNormal;
    return dot(mapped, mapped) > 1e-20 ? normalize(mapped) : normal;
}

// ── Fog volumes ──────────────────────────────────────────────────────────────
//
// The viewport draws a fog volume twice. The range pass writes, per pixel, the distance to the nearest
// outward-facing surface (alpha, blended with min) and to the farthest inward-facing one (red, blended with
// max). The march pass then lets exactly one fragment per pixel run: the nearest outward-facing surface, or
// the farthest inward-facing one when the camera is inside. It marches from the entry (or camera) to the exit
// or the scene depth, whichever is nearer, running the fog graph per step like the NuxT path tracer does.
// Light is ambient plus every directional and (up to FOG_MAX_POINT_LIGHTS) point light with their shadows;
// the result is premultiplied light plus the opacity of the medium for One / OneMinusSrcAlpha blending.
// Veldrid compiles surface-only variants with NX_VELDRID_NO_FOG_VOLUME, leaving the march out of their shaders.
#if !defined(NX_VELDRID_NO_SHADER_GRAPH) && !defined(NX_VELDRID_NO_FOG_VOLUME)
#define FOG_STEP_SIZE 0.25
#define FOG_MAX_STEPS 64
#define FOG_MAX_POINT_LIGHTS 8

struct FogSample {
    float sigmaScatter;
    vec3 sigmaTotal;
    vec3 albedo;
    vec3 emission;
    float anisotropy;
    float softness;
};

// Henyey-Greenstein scaled so an isotropic medium has phase 1. Lights are then divided by pi in fogIncidentLight, like
// the Lambert term of the PBR surfaces drawn next to the fog, so fog and surfaces light consistently.
float fogPhase(float cosine, float g)
{
    float g2 = g * g;
    return (1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * cosine, 1e-4), 1.5);
}

// Centre of the voxel containing p. Randomness merges whole blocks of 2x2x2 or 4x4x4 voxels.
vec3 fogSnapToVoxel(vec3 p, float size, float randomness)
{
    vec3 cell = floor(p / size);
    if (randomness > 0.0) {
        vec3 large = floor(cell * 0.25);
        if (graphHash(large + 17.0).x < randomness * 0.25)
            return (large * 4.0 + 2.0) * size;
        vec3 medium = floor(cell * 0.5);
        if (graphHash(medium + 41.0).x < randomness * 0.5)
            return (medium * 2.0 + 1.0) * size;
    }
    return (cell + 0.5) * size;
}

// Runs the graph at an object-space point. The coefficients exclude the per-step edge and cutoff factors.
// positionScale is 1, or the object's scale when the volume ignores it: the graph then sees a position measured in
// world blocks along the object's axes and Generated coordinates grow outward from the bounds' centre.
FogSample fogEvaluate(vec3 local, vec3 direction, vec3 positionScale)
{
    vec3 world = (uModel * vec4(local, 1.0)).xyz;
    vec3 generated = graphGeneratedCoordinates(local, positionScale);
    gGraphPositionScale = positionScale;
    runShaderGraph(local * positionScale, generated.xz, world, vec3(0.0, 1.0, 0.0), -direction, false, uEffectTime);
    gGraphPositionScale = vec3(1.0);
    NodeVolume volume = readShaderGraphVolume();
    float sigma = volume.density * volume.pathVisibility * GRAPH_VOLUME_DENSITY;
    FogSample result;
    result.sigmaScatter = sigma * volume.scattering;
    result.sigmaTotal = vec3(result.sigmaScatter) +
        sigma * volume.absorption * (vec3(1.0) - toLinear(volume.extinctionColor));
    result.albedo = toLinear(volume.color);
    result.emission = (toLinear(min(volume.emission, vec3(1.0))) + max(volume.emission - 1.0, vec3(0.0))) *
        (volume.emissionStrength * volume.density * volume.pathVisibility);
    result.anisotropy = volume.anisotropy;
    result.softness = volume.softness;
    return result;
}

// Fades density towards the surfaces the ray entered and left through, and below the top cutoff plane.
float fogStepFactor(vec4 settings, float softness, float height, float t, float segmentLength,
                    bool entryBoundary, bool exitBoundary)
{
    float edgeDistance = min(entryBoundary ? t : 1e30, exitBoundary ? segmentLength - t : 1e30);
    float width = min(softness, 0.5 * segmentLength);
    float edge = width > 1e-4 ? smoothstep(0.0, width, edgeDistance) : 1.0;
    float cutoff = 1.0;
    if (settings.z < 1.0) {
        float plane = uShaderGraphBoundsMin.y + settings.z * uShaderGraphBoundsSize.y;
        cutoff = softness > 1e-4 ? 1.0 - smoothstep(plane - softness, plane, height) : (height <= plane ? 1.0 : 0.0);
    }
    return edge * cutoff;
}

vec3 fogDirectionalShadow(vec3 world)
{
    if (!uUseShadowMap) return vec3(0.0);
    vec4 clip = uLightSpaceMatrix * vec4(world, 1.0);
    vec3 projCoords = clip.xyz / max(clip.w, 0.0001) * 0.5 + 0.5;
    if (projCoords.z > 1.0 || projCoords.z < 0.0 || projCoords.x < 0.0 || projCoords.x > 1.0 ||
        projCoords.y < 0.0 || projCoords.y > 1.0)
        return vec3(0.0);
    vec3 shadow = directionalShadowVisibility(projCoords.xy, projCoords.z - 0.002);
    vec2 edgeDist = min(projCoords.xy, vec2(1.0) - projCoords.xy);
    return shadow * clamp(min(edgeDist.x, edgeDist.y) * 20.0, 0.0, 1.0);
}

vec3 fogPointShadow(int shadowIndex, vec3 world, vec3 lightPos, float range)
{
    if (shadowIndex < 0 || shadowIndex >= MAX_POINT_SHADOWS) return vec3(0.0);
    vec3 lightToPoint = world - lightPos;
    float currentDepth = length(lightToPoint);
    if (currentDepth <= 0.0001 || currentDepth >= range) return vec3(0.0);
    vec3 stored = samplePointShadowCubeColor(shadowIndex, lightToPoint / currentDepth) * range;
    return vec3(lessThan(stored, vec3(currentDepth - 0.05)));
}

// Light arriving at a point of the medium, before the albedo and scattering coefficient are applied.
vec3 fogIncidentLight(vec3 world, vec3 rayDirection, float anisotropy)
{
    vec3 lights = vec3(0.0);
    bool shadowed = uMainLightCastsShadows != 0 || uSunFillLightCastsShadows != 0 || uMoonFillLightCastsShadows != 0;
    vec3 shadow = shadowed ? fogDirectionalShadow(world) : vec3(0.0);
    lights += max(uLightColor, vec3(0.0)) * (uMainLightCastsShadows != 0 ? vec3(1.0) - shadow : vec3(1.0)) *
        fogPhase(dot(safeDirection(uLightDir, vec3(0.0, 1.0, 0.0)), rayDirection), anisotropy);
    lights += max(uSunFillLightColor, vec3(0.0)) * (uSunFillLightCastsShadows != 0 ? vec3(1.0) - shadow : vec3(1.0)) *
        fogPhase(dot(safeDirection(uSunFillLightDir, vec3(0.0, 1.0, 0.0)), rayDirection), anisotropy);
    lights += max(uMoonFillLightColor, vec3(0.0)) * (uMoonFillLightCastsShadows != 0 ? vec3(1.0) - shadow : vec3(1.0)) *
        fogPhase(dot(safeDirection(uMoonFillLightDir, vec3(0.0, 1.0, 0.0)), rayDirection), anisotropy);

    for (int i = 0; i < uCustomFillLightCount; i++) {
        int offset = 5 * i;
        vec4 direction = uCustomFillLights[offset];
        float coverage = customFillCoverage(i, world);
        vec3 visibility = vec3(1.0) - customFillShadow(world, int(direction.w), 0.002, false);
        lights += uCustomFillLights[offset + 1].xyz * coverage * visibility *
            fogPhase(dot(direction.xyz, rayDirection), anisotropy);
    }

    for (int i = 0; i < uPointLightCount && i < FOG_MAX_POINT_LIGHTS; i++) {
        vec3 toLight = uPointLightPos[i] - world;
        float dist = length(toLight);
        float range = uPointLightRange[i];
        if (range <= 0.0 || dist >= range || dist < 0.0001) continue;
        float attenuation = clamp(1.0 - (dist / range), 0.0, 1.0);
        attenuation *= attenuation;
        if (uPointLightRealisticFalloff[i] > 0) {
            float distanceRatio = dist / max(range, 0.0001);
            float distanceRatio2 = distanceRatio * distanceRatio;
            float window = clamp(1.0 - distanceRatio2 * distanceRatio2, 0.0, 1.0);
            attenuation = window * window / (dist * dist + 1.0);
        }
        vec3 lightDir = toLight / dist;
        float spot = 1.0;
        if (uPointLightSpotCosOuter[i] > 0.0) {
            float cosToPoint = dot(-lightDir, uPointLightDir[i]);
            if (cosToPoint <= uPointLightSpotCosInner[i]) continue;
            if (cosToPoint < uPointLightSpotCosOuter[i]) {
                float t = (cosToPoint - uPointLightSpotCosInner[i])
                        / max(uPointLightSpotCosOuter[i] - uPointLightSpotCosInner[i], 0.0001);
                spot = smoothstep(0.0, 1.0, t);
            }
        }
        vec3 pointShadow = fogPointShadow(pointLightShadowIndex(i), world, uPointLightPos[i], range);
        lights += max(uPointLightColor[i], vec3(0.0)) * max(uPointLightEnergy[i], 0.0) * attenuation * spot *
            (vec3(1.0) - pointShadow) * fogPhase(dot(lightDir, rayDirection), anisotropy);
    }
    return max(uAmbient, vec3(0.0)) + lights / 3.14159265;
}

void fogVolumeMarch()
{
    GiAlbedo = vec4(0.0);
    GiRadiance = vec4(0.0);
    OutlineNormal = vec4(0.0);
    vec3 toFragment = vFragPos - uCameraPosition;
    float fragmentDistance = length(toFragment);
    vec3 direction = toFragment / max(fragmentDistance, 1e-6);

    ivec2 texel = ivec2(gl_FragCoord.xy - uFogOrigin);
    vec4 range = texelFetch(uFogRange, texel, 0);
    bool hasFront = range.a < 1e29;
    bool hasBack = range.r > 0.0;
    bool outward = gl_FrontFacing != uFogInvertFaces;
    float tolerance = 1e-3 * max(fragmentDistance, 1.0);
    // Exactly one fragment per pixel marches. With a front surface that is the nearest outward-facing one; without
    // one the camera is inside, the farthest inward-facing surface owns the pixel and the march starts at the eye.
    float entryDistance = hasFront ? range.a : 0.0;
    float exitDistance = range.r;
    bool owner = hasFront
        ? outward && hasBack && abs(fragmentDistance - range.a) <= tolerance
        : !outward && hasBack && abs(fragmentDistance - range.r) <= tolerance;
    // One discard only: several discards inside nested branches drop whole triangle-shaped pixel groups on some drivers.
    if (!owner) discard;

    float sceneDistance = 1e30;
    float sceneDepth = texelFetch(uFogSceneDepth, texel, 0).r;
    if (sceneDepth < 1.0) {
        vec2 size = vec2(textureSize(uFogSceneDepth, 0));
        vec4 scenePoint = uFogInverseViewProj * vec4((vec2(texel) + 0.5) / size * 2.0 - 1.0, sceneDepth * 2.0 - 1.0, 1.0);
        sceneDistance = length(scenePoint.xyz / scenePoint.w - uCameraPosition);
    }
    bool exitBoundary = exitDistance <= sceneDistance;
    float segmentLength = min(exitDistance, sceneDistance) - entryDistance;
    if (segmentLength <= 1e-4) discard;

    mat4 inverseModel = inverse(uModel);
    vec4 settings = readShaderGraphVolumeSettings();
    vec3 positionScale = settings.w > 0.5 ? graphMatrixScale(uModel) : vec3(1.0);
    int steps = clamp(int(ceil(segmentLength / FOG_STEP_SIZE)), 1, FOG_MAX_STEPS);
    float stepLength = segmentLength / float(steps);
    // Screen-space dither hides the stepping; it is a pure function of the pixel, so frames repeat exactly.
    float jitter = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    vec3 throughput = vec3(1.0);
    vec3 radiance = vec3(0.0);
    vec3 cachedCenter = vec3(1e30);
    FogSample volume = FogSample(0.0, vec3(0.0), vec3(1.0), vec3(0.0), 0.0, 0.0);
    for (int i = 0; i < FOG_MAX_STEPS; i++) {
        if (i >= steps) break;
        float t = (float(i) + jitter) * stepLength;
        vec3 point = uCameraPosition + direction * (entryDistance + t);
        vec3 rawLocal = (inverseModel * vec4(point, 1.0)).xyz;
        vec3 center = settings.x > 1e-4
            ? fogSnapToVoxel(rawLocal * positionScale, settings.x, settings.y) / positionScale : rawLocal;
        // Density is constant inside a voxel, so consecutive steps in one voxel share the graph evaluation.
        if (any(notEqual(center, cachedCenter))) {
            volume = fogEvaluate(center, direction, positionScale);
            cachedCenter = center;
        }
        float factor = fogStepFactor(settings, volume.softness, rawLocal.y, t, segmentLength, hasFront, exitBoundary);
        vec3 sigmaTotal = volume.sigmaTotal * factor;
        float sigmaScatter = volume.sigmaScatter * factor;
        vec3 source = volume.emission * factor;
        if (sigmaScatter > 1e-6)
            source += sigmaScatter * volume.albedo * fogIncidentLight(point, direction, volume.anisotropy);
        vec3 stepTransmittance = exp(-sigmaTotal * stepLength);
        vec3 weight = mix(vec3(stepLength), (vec3(1.0) - stepTransmittance) / max(sigmaTotal, vec3(1e-6)),
                          step(vec3(1e-6), sigmaTotal));
        radiance += throughput * source * weight;
        throughput *= stepTransmittance;
        if (max(throughput.r, max(throughput.g, throughput.b)) < 0.003) {
            throughput = vec3(0.0);
            break;
        }
    }

    // Distance and height fog hide the medium the same way they hide surfaces.
    if (uFogEnabled) {
        vec3 middle = uCameraPosition + direction * (entryDistance + 0.5 * segmentLength);
        float distanceFog = smoothstep(max(uFogDistance - uFogFadeSize, 0.0), max(uFogDistance, 1.0),
                                       (entryDistance + 0.5 * segmentLength) * 64.0);
        float visible = 1.0 - distanceFog;
        if (uHeightFogEnabled) {
            float heightStart = uFogHeight + uHeightFogOffset;
            visible *= smoothstep(heightStart, heightStart + max(uHeightFogSize, 1.0), middle.y * 64.0);
        }
        radiance *= visible;
        throughput = mix(vec3(1.0), throughput, visible);
    }

    // The scene is display-encoded, so the transmittance is applied in that space (exact for a power curve).
    vec3 displayTransmittance = pow(max(throughput, vec3(0.0)), vec3(1.0 / 2.2));
    float minTransmittance = min(displayTransmittance.r, min(displayTransmittance.g, displayTransmittance.b));
    vec3 premultiplied = toDisplay(radiance);
    // Blending scales the scene behind by the least absorbed channel; coloured extinction adds the remainder.
    if (uShaderGraphSceneColorAvailable)
        premultiplied += (displayTransmittance - minTransmittance) * texelFetch(uShaderGraphSceneColor, texel, 0).rgb;
    FragColor = vec4(premultiplied, 1.0 - minTransmittance);
}
#endif

void main() {
#ifdef NX_VELDRID_FAST_PREVIEW
    vec4 texel = uUseTexture ? texture(uTexture, vTexCoord) : vec4(1.0);
    vec4 textMask = uUseAlphaMask ? texture(uAlphaMask, vTexCoord) : vec4(1.0);
    float alpha = uEndPortalSurface ? 1.0 : texel.a * textMask.a * uAlpha * uBlendColor.a;
    if (alpha <= alphaCutoff()) discard;

    float textFillWeight = 1.0;
    if (uIsTextAlphaMask && textMask.a > 0.0)
        textFillWeight = clamp(textMask.r / textMask.a, 0.0, 1.0);

    vec3 normal = normalize(gl_FrontFacing ? vNormal : -vNormal);
    vec3 baseColor = uEndPortalSurface
        ? endPortalColor(vFragPos, uCameraPosition, normal, uEffectTime) * uAlbedo
        : texel.rgb * uAlbedo * uBlendColor.rgb;
    if (!uEndPortalSurface && hasMaterialColors(uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv))
        baseColor = applyMaterialColors(baseColor, uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv);
    if (!uEndPortalSurface) baseColor = mix(baseColor, uMixColor.rgb, clamp(uMixColor.a, 0.0, 1.0));

    vec3 lighting = uIsUnlit || uEndPortalSurface ? vec3(1.0) :
        max(uAmbient, vec3(0.0)) + max(dot(normal, normalize(uLightDir)), 0.0) * uLightColor;
    vec3 result = baseColor * lighting;
    if (uEmissionEnabled && !uIsUnlit && !uEmissionIndirectOnly) {
        vec3 emissionMask = uEndPortalSurface ? baseColor : uUseTexture ? texel.rgb : vec3(1.0);
        if (uUseEmissionTexture) emissionMask = texture(uEmissionTexture, vTexCoord).rgb;
        result += uEmissionColor * emissionMask * max(uEmissionEnergy, 0.0);
    }
    if (uFogEnabled) {
        float distancePixels = length(vFragPos - uCameraPosition) * 64.0;
        float distanceFog = smoothstep(max(uFogDistance - uFogFadeSize, 0.0),
            max(uFogDistance, 1.0), distancePixels);
        result = mix(result, uFogColor, distanceFog);
        if (uHeightFogEnabled) {
            float heightStart = uFogHeight + uHeightFogOffset;
            float heightFog = 1.0 - smoothstep(heightStart, heightStart + max(uHeightFogSize, 1.0),
                vFragPos.y * 64.0);
            result = mix(result, uHeightFogColor, heightFog);
        }
    }
    if (uIsTextAlphaMask) result = mix(uTextOutlineColor.rgb, result, textFillWeight);
    FragColor = vec4(result, uAlphaClipEnabled ? 1.0 : alpha);
    if (uPremultiplyBlend) FragColor.rgb *= FragColor.a;
#else
#if !defined(NX_VELDRID_NO_SHADER_GRAPH) && !defined(NX_VELDRID_NO_FOG_VOLUME)
    if (uShaderGraphEnabled != 0 && uFogVolumeRangePass) {
        float surfaceDistance = length(vFragPos - uCameraPosition);
        bool outward = gl_FrontFacing != uFogInvertFaces;
        FragColor = outward ? vec4(0.0, 0.0, 0.0, surfaceDistance) : vec4(surfaceDistance, 0.0, 0.0, 1e30);
        return;
    }
#endif
    GiAlbedo = vec4(0.0);
    GiRadiance = vec4(0.0);
    OutlineNormal = vec4(0.0);
    if (uShadowDebugMode == 2) {
        float alpha = 1.0;
        if (uUseTexture) {
            alpha = texture(uTexture, vTexCoord).a;
        }
        if (uUseAlphaMask) {
            alpha *= texture(uAlphaMask, vTexCoord).a;
        }
        alpha *= uAlpha * uBlendColor.a;
        if (alpha <= alphaCutoff()) discard;

        vec3 n = normalize(vNormal);
        vec3 solidCol;
        if (abs(n.x) >= abs(n.y) && abs(n.x) >= abs(n.z)) {
            solidCol = n.x > 0.0 ? vec3(1.0, 0.25, 0.25) : vec3(0.2, 0.85, 0.95);
        } else if (abs(n.y) >= abs(n.z)) {
            solidCol = n.y > 0.0 ? vec3(0.25, 0.95, 0.25) : vec3(0.95, 0.25, 0.85);
        } else {
            solidCol = n.z > 0.0 ? vec3(0.25, 0.45, 1.0) : vec3(1.0, 0.95, 0.25);
        }
        FragColor = vec4(solidCol, 1.0);
        return;
    }
#ifndef NX_VELDRID_NO_SHADER_GRAPH
#ifndef NX_VELDRID_NO_FOG_VOLUME
    if (uShaderGraphEnabled != 0 && uFogVolumeMarch && (uShaderGraphFlags & GRAPH_VOLUME) != 0) {
        fogVolumeMarch();
        return;
    }
#endif

    bool custom = uShaderGraphEnabled != 0 && !uIsTextAlphaMask && !uEndPortalSurface;
#else
    bool custom = false;
#endif
    bool water = uDefaultWaterMaterial && !custom && !uIsUnlit;
    bool pbr = (uPbrEnabled || custom || water) && !uIsUnlit && !uIsTextAlphaMask && !uEndPortalSurface;
    // Derivatives must be evaluated before the alpha discard, including for cutouts.
    vec3 vertexNormal = pbr ? safeDirection(vNormal, vec3(0.0, 1.0, 0.0)) : normalize(vNormal);
#ifndef NX_VELDRID_NO_SHADER_GRAPH
    vec3 surfaceNormal = vertexNormal;
    if (water && uRtxWaterOptics.w > 0.0) {
        surfaceNormal = safeDirection(cross(dFdx(vFragPos), dFdy(vFragPos)), vertexNormal);
        if (dot(surfaceNormal, uCameraPosition - vFragPos) < 0.0) surfaceNormal = -surfaceNormal;
    }
#endif
    if (!uIsUnlit && uBendEnabled && uBendSharp) {
        vec3 flatNormal = cross(dFdx(vFragPos), dFdy(vFragPos));
        flatNormal = pbr ? safeDirection(flatNormal, vertexNormal) : normalize(flatNormal);
        if (dot(flatNormal, vertexNormal) < 0.0) flatNormal = -flatNormal;
        vertexNormal = flatNormal;
    }
    vec2 uvDx = dFdx(vTexCoord);
    vec2 uvDy = dFdy(vTexCoord);
    vec2 uv = custom ? vTexCoord : materialUv(gl_FrontFacing ? vertexNormal : -vertexNormal, uvDx, uvDy);
    vec3  baseColor = pbr ? toLinear(uAlbedo) : uAlbedo;
    vec3  emissionMask = vec3(1.0);
    float alpha     = 1.0;
    float textFillWeight = 1.0;

#ifndef NX_VELDRID_NO_SHADER_GRAPH
    if (custom) {
        if (uUseTexture) alpha = texture(uTexture, vTexCoord).a;
    } else if (uUseTexture) {
#else
    if (uUseTexture) {
#endif
        vec4 texSample = pbr ? textureGrad(uTexture, uv, uvDx, uvDy) : texture(uTexture, vTexCoord);
        emissionMask = texSample.rgb;
        baseColor = pbr ? toLinear(texSample.rgb) * toLinear(uAlbedo) : texSample.rgb * uAlbedo;
        // Parallax changes material shading only, not coverage, depth or silhouettes.
        alpha     = pbr && uHeightScale != 0.0 ? texture(uTexture, vTexCoord).a : texSample.a;
    }
    if (!custom && uUseEmissionTexture)
        emissionMask = pbr ? textureGrad(uEmissionTexture, uv, uvDx, uvDy).rgb : texture(uEmissionTexture, vTexCoord).rgb;
    if (uEndPortalSurface) {
        baseColor = endPortalColor(vFragPos, uCameraPosition, vertexNormal, uEffectTime) * uAlbedo;
        emissionMask = baseColor;
        alpha = 1.0;
    }
    if (uUseAlphaMask) {
        vec4 textMask = texture(uAlphaMask, vTexCoord);
        if (uIsTextAlphaMask && textMask.a > 0.0) {
            // R stores glyph-fill coverage while A stores fill + outline.
            // Composite the material texture over the independently coloured
            // outline instead of tinting the outline with the material.
            textFillWeight = clamp(textMask.r / textMask.a, 0.0, 1.0);
        }
        alpha *= textMask.a;
    }

    if (!custom) {
        baseColor *= pbr ? toLinear(uBlendColor.rgb) : uBlendColor.rgb;
        if (hasMaterialColors(uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv)) {
            vec3 displayColor = pbr ? pow(max(baseColor, vec3(0.0)), vec3(1.0 / 2.2)) : baseColor;
            displayColor = applyMaterialColors(displayColor, uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv);
            baseColor = pbr ? toLinear(displayColor) : displayColor;
        }
        baseColor = mix(baseColor, pbr ? toLinear(uMixColor.rgb) : uMixColor.rgb, clamp(uMixColor.a, 0.0, 1.0));
        if (pbr) baseColor = clamp(baseColor, 0.0, 1.0);
    }
    alpha *= uAlpha * uBlendColor.a;

    if (water) vertexNormal = waterWaveNormal(vertexNormal, vFragPos, uWaterWaves);
    else if (!custom && !uIsUnlit) vertexNormal = mappedNormal(vertexNormal, uv, uvDx, uvDy);

    // With no map the scalar sliders still work; their defaults give roughness=1, metallic=0.
    vec4 surface = !custom && pbr && uUseSurfaceTexture ? textureGrad(uSurfaceTexture, uv, uvDx, uvDy) : vec4(1.0, 1.0, 1.0, 0.5);
    float roughness = clamp(uRoughness * surface.g, 0.045, 1.0);
    float metallic = water ? 0.0 : clamp(uMetallic * surface.b, 0.0, 1.0);
    float occlusion = pbr ? mix(1.0, clamp(surface.r, 0.0, 1.0), clamp(uOcclusionStrength, 0.0, 1.0)) : 1.0;
    vec3 graphEmission = vec3(0.0);
    float graphTransmission = 0.0, graphIor = 1.45, graphRefractionDepth = 0.0, graphReflection = 0.0;
#ifndef NX_VELDRID_NO_SHADER_GRAPH
    if (custom) {
        vec3 facingNormal = gl_FrontFacing ? vertexNormal : -vertexNormal;
        vec3 incoming = safeDirection(uCameraPosition - vFragPos, facingNormal);
        NodeSurface material = evaluateShaderGraph(vShaderPosition, vTexCoord, vFragPos, facingNormal, incoming,
                                                   !gl_FrontFacing, uEffectTime);
        baseColor = pbr ? toLinear(material.color) : material.color;
        roughness = material.roughness;
        metallic = material.metallic;
        graphEmission = pbr ? toLinear(min(material.emission, 1.0)) + max(material.emission - 1.0, 0.0) : material.emission;
        alpha *= material.alpha;
        gDielectricF0 = graphDielectricF0(material.ior, material.specular);
        graphTransmission = material.transmission * (1.0 - metallic);
        gDiffuseWeight = 1.0 - graphTransmission;
        graphIor = material.ior;
        graphRefractionDepth = material.refractionDepth;
        graphReflection = material.reflection;
        if (pbr && (uShaderGraphFlags & GRAPH_BUMP_LINKED) != 0)
            vertexNormal = graphBump(vertexNormal, vFragPos, material.height * material.bumpStrength);
    }
#endif
    float waterTransmission = 0.0;
#ifndef NX_VELDRID_NO_SHADER_GRAPH
    if (water) waterTransmission = uRtxWaterOptics.w;
#endif
    bool rtxWater = waterTransmission > 0.0;
    float opticalTransmission = custom ? graphTransmission : water ? waterTransmission : clamp(uTransmission, 0.0, 1.0) * (1.0 - metallic);
    float opticalIor = custom ? graphIor : clamp(uIor, 1.0, 4.0);
    float opticalDepth = custom ? graphRefractionDepth : rtxWater ? 0.55 : clamp(uRefractionDepth, 0.0, 16.0);
    float opticalReflection = custom ? graphReflection : water ? 1.0 : clamp(uReflection, 0.0, 1.0);
    if (!custom) {
        float dielectricRatio = (opticalIor - 1.0) / (opticalIor + 1.0);
        gDielectricF0 = water ? 0.02 : (uIor == 1.45 && uSpecular == 0.5) ? 0.04 :
            clamp(dielectricRatio * dielectricRatio * 2.0 * clamp(uSpecular, 0.0, 1.0), 0.0, 1.0);
        gDiffuseWeight = 1.0 - opticalTransmission;
    }

    // Modelbench discards only completely transparent fragments. Even very low
    // non-zero alpha must survive so it can write depth for render-depth masks.
    if (alpha <= alphaCutoff()) discard;

    // Alpha zero marks an empty normal; alpha above one stores reflectivity for secondary rays.
    OutlineNormal = vec4((gl_FrontFacing ? vertexNormal : -vertexNormal) * 0.5 + 0.5, 1.0 + opticalReflection);
    vec3 result = baseColor;
    vec3 linearAlbedo = pbr ? baseColor : pow(max(baseColor, 0.0), vec3(2.2));
    vec3 bounceSource = vec3(0.0);
    float giVisibility = uIsUnlit ? 0.0 : 1.0 - clamp(uMetallic, 0.0, 1.0);
    if (pbr) giVisibility = (1.0 - metallic) * occlusion * gDiffuseWeight;

    if (!uIsUnlit && !uEndPortalSurface) {
    vec3 norm    = gl_FrontFacing ? vertexNormal : -vertexNormal;
    vec3 sunDir  = pbr ? safeDirection(uLightDir, norm) : normalize(uLightDir);
    float diff   = max(dot(norm, sunDir), 0.0);
    vec3 diffuse = diff * uLightColor;
    float sssAmount = uSSSEnabled && !custom ? max(uSSS, 0.0) : 0.0;
    vec3 viewDir = pbr ? -safeDirection(uCameraPosition - vFragPos, norm) : normalize(vFragPos - uCameraPosition);
    vec3 sssDirectTint = mix(vec3(1.0), uSSSColor, clamp(sssAmount, 0.0, 1.0));
    vec3 pbrView = safeDirection(uCameraPosition - vFragPos, norm);
    if (pbr) {
        sssDirectTint = mix(vec3(1.0), toLinear(uSSSColor), clamp(sssAmount, 0.0, 1.0));
        viewDir = -pbrView;
    }

    vec3 pointLightSum = vec3(0.0);
    vec3 pointSpecularSum = vec3(0.0);
    vec3 pointBounceSum = vec3(0.0);
    vec3 pointIndirectSum = vec3(0.0);
    for (int i = 0; i < uPointLightCount; i++) {
        vec3  toLight   = uPointLightPos[i] - vFragPos;
        float dist      = length(toLight);
        float range     = uPointLightRange[i];

        if (dist >= range || (pbr && range <= 0.0)) continue;

        float attenuation = clamp(1.0 - (dist / range), 0.0, 1.0);
        attenuation *= attenuation;
        if (uPointLightRealisticFalloff[i] > 0) {
            float distanceRatio = dist / max(range, 0.0001);
            float distanceRatio2 = distanceRatio * distanceRatio;
            float window = clamp(1.0 - distanceRatio2 * distanceRatio2, 0.0, 1.0);
            const float referenceDistance2 = 1.0; // Mine-imator's 16-unit reference distance is one block
            attenuation = window * window * referenceDistance2 / (dist * dist + referenceDistance2);
        }

        float spot = 1.0;
        if (uPointLightSpotCosOuter[i] > 0.0) {
            vec3  toFragDir   = toLight / max(dist, 0.0001);
            float cosToFrag   = dot(-toFragDir, uPointLightDir[i]);
            if (cosToFrag <= uPointLightSpotCosInner[i]) {
                continue;
            }
            if (cosToFrag < uPointLightSpotCosOuter[i]) {
                float t = (cosToFrag - uPointLightSpotCosInner[i])
                        / max(uPointLightSpotCosOuter[i] - uPointLightSpotCosInner[i], 0.0001);
                spot = smoothstep(0.0, 1.0, t);
            }
        }

        vec3 lightDir  = pbr ? safeDirection(toLight, norm) : normalize(toLight);
        float diffFact = max(dot(norm, lightDir), 0.0);
        int shadowIndex = pointLightShadowIndex(i);
        vec3 pointShadow = calculatePointShadow(shadowIndex, vFragPos, uPointLightPos[i], range, norm, lightDir);

        vec3 pointVisibility = vec3(1.0) - pointShadow;
        vec3 pointDirect = uPointLightColor[i] * diffFact * attenuation * spot * uPointLightEnergy[i] * pointVisibility;
        vec3 pointDiffuse = vec3(0.0);
        float specularStrength = clamp(uPointLightSpecular[i], 0.0, 1.0);
        if (pbr) {
            vec3 radiance = max(uPointLightColor[i], vec3(0.0)) * attenuation * spot
                          * max(uPointLightEnergy[i], 0.0) * pointVisibility;
            pointDirect = pbrLighting(norm, pbrView, lightDir, linearAlbedo, sssDirectTint, roughness, metallic, pointDiffuse) * radiance;
            pointDiffuse *= radiance;
            // Preserve the existing BRDF at the default light specular of 0.5.
            pointDirect = pointDiffuse + (pointDirect - pointDiffuse) * (2.0 * specularStrength);
        } else if (diffFact > 0.0 && dot(norm, pbrView) > 0.0) {
            vec3 halfVector = safeDirection(pbrView + lightDir, norm);
            float highlight = pow(max(dot(norm, halfVector), 0.0), 32.0) * specularStrength;
            pointSpecularSum += uPointLightColor[i] * highlight * attenuation * spot
                              * max(uPointLightEnergy[i], 0.0) * pointVisibility;
        }

        if (sssAmount > 0.0) {
            vec3 pointSubsurf = estimatePointSubsurface(
                vFragPos,
                uPointLightPos[i],
                range,
                shadowIndex,
                sssAmount);
            vec3 scatter = subsurfaceLighting(pointSubsurf, norm, lightDir, uPointLightColor[i], viewDir)
                         * attenuation * spot * max(uPointLightEnergy[i], 0.0);
            scatter *= pointVisibility;
            if (pbr) {
                scatter *= linearAlbedo * sssDirectTint * (1.0 - metallic);
                pointDiffuse += scatter;
            }
            pointDirect += scatter;
        }
        pointLightSum += pbr ? pointDirect : pointDirect * sssDirectTint;
        pointBounceSum += (pbr ? pointDiffuse : pointDirect * sssDirectTint) * max(uPointLightIndirectEnergy[i], 0.0);

        if (uIndirectWorldEnabled) {
            float indirectEnergy = max(uPointLightIndirectEnergy[i], 0.0);
            float diffuseWrap = max(dot(norm, lightDir) * 0.5 + 0.5, 0.0);
            vec3 shadowVisibility = vec3(1.0) - (pointShadow * 0.5);
            pointIndirectSum += uPointLightColor[i] * indirectEnergy * attenuation * spot * diffuseWrap * shadowVisibility;
        }
    }

    vec3 shadowLightDir = uMoonFillLightCastsShadows != 0 ? normalize(uMoonFillLightDir)
                        : uSunFillLightCastsShadows  != 0 ? normalize(uSunFillLightDir)
                        : sunDir;
    if (pbr) shadowLightDir = uMoonFillLightCastsShadows != 0 ? safeDirection(uMoonFillLightDir, norm)
                            : uSunFillLightCastsShadows != 0 ? safeDirection(uSunFillLightDir, norm) : sunDir;
    vec3 shadow = calculateShadow(norm, shadowLightDir);

    if (uShadowDebugMode == 1) {
        for (int i = 0; i < uCustomFillLightCount; i++) {
            vec4 fill = uCustomFillLights[5 * i];
            shadow = max(shadow, customFillShadow(vFragPos, int(fill.w),
                max(0.0025 * (1.0 - dot(norm, fill.xyz)), 0.0007), true));
        }
        FragColor = uUseShadowMap
            ? vec4(shadow, 1.0)
            : vec4(1.0, 0.0, 1.0, 1.0);
        return;
    }

    float sunFillDiffuse = max(dot(norm, normalize(uSunFillLightDir)), 0.0);
    float moonFillDiffuse = max(dot(norm, normalize(uMoonFillLightDir)), 0.0);
    vec3 mainVisibility = uMainLightCastsShadows != 0 ? (vec3(1.0) - shadow) : vec3(1.0);
    vec3 sunVisibility = uSunFillLightCastsShadows != 0 ? (vec3(1.0) - shadow) : vec3(1.0);
    vec3 moonVisibility = uMoonFillLightCastsShadows != 0 ? (vec3(1.0) - shadow) : vec3(1.0);
    vec3 directionalLight = diffuse * mainVisibility + uSunFillLightColor * sunFillDiffuse * sunVisibility
                          + uMoonFillLightColor * moonFillDiffuse * moonVisibility;
    vec3 directionalDiffuse = vec3(0.0);
    if (pbr) {
        vec3 lightDiffuse;
        directionalLight = pbrLighting(norm, pbrView, sunDir, linearAlbedo, sssDirectTint, roughness, metallic, lightDiffuse)
                         * max(uLightColor, vec3(0.0)) * mainVisibility;
        directionalDiffuse += lightDiffuse * max(uLightColor, vec3(0.0)) * mainVisibility;
        directionalLight += pbrLighting(norm, pbrView, safeDirection(uSunFillLightDir, norm), linearAlbedo, sssDirectTint, roughness, metallic, lightDiffuse)
                          * max(uSunFillLightColor, vec3(0.0)) * sunVisibility;
        directionalDiffuse += lightDiffuse * max(uSunFillLightColor, vec3(0.0)) * sunVisibility;
        directionalLight += pbrLighting(norm, pbrView, safeDirection(uMoonFillLightDir, norm), linearAlbedo, sssDirectTint, roughness, metallic, lightDiffuse)
                          * max(uMoonFillLightColor, vec3(0.0)) * moonVisibility;
        directionalDiffuse += lightDiffuse * max(uMoonFillLightColor, vec3(0.0)) * moonVisibility;
    }

    for (int i = 0; i < uCustomFillLightCount; i++) {
        int offset = 5 * i;
        vec4 fill = uCustomFillLights[offset];
        vec3 direction = fill.xyz;
        float bias = max(0.0025 * (1.0 - dot(norm, direction)), 0.0007);
        float coverage = customFillCoverage(i, vFragPos);
        vec3 radiance = uCustomFillLights[offset + 1].xyz * coverage *
            (vec3(1.0) - customFillShadow(vFragPos, int(fill.w), bias, true));
        if (pbr) {
            vec3 lightDiffuse;
            directionalLight += pbrLighting(norm, pbrView, direction, linearAlbedo, sssDirectTint, roughness, metallic, lightDiffuse) * radiance;
            directionalDiffuse += lightDiffuse * radiance;
        } else {
            directionalLight += radiance * max(dot(norm, direction), 0.0);
        }
    }

    if (sssAmount > 0.0) {
        vec3 subsurf = estimateDirectionalSubsurface(sssAmount);
        vec3 scatter = vec3(0.0);
        // There is one directional depth map. Never use it for a different light.
        if (uMoonFillLightCastsShadows != 0)
            scatter = subsurfaceLighting(subsurf, norm, shadowLightDir, uMoonFillLightColor, viewDir);
        else if (uSunFillLightCastsShadows != 0)
            scatter = subsurfaceLighting(subsurf, norm, shadowLightDir, uSunFillLightColor, viewDir);
        else if (uMainLightCastsShadows != 0)
            scatter = subsurfaceLighting(subsurf, norm, shadowLightDir, uLightColor, viewDir);
        vec3 scatterVisibility = uMoonFillLightCastsShadows != 0 ? moonVisibility
            : uSunFillLightCastsShadows != 0 ? sunVisibility : mainVisibility;
        scatter *= scatterVisibility;
        if (pbr) {
            scatter *= linearAlbedo * sssDirectTint * (1.0 - metallic);
            directionalDiffuse += scatter;
        }
        directionalLight += scatter;
    }
    if (!pbr)
        pointSpecularSum *= 2.0 * clamp(uSpecular, 0.0, 1.0);
    result = pbr ? max(uAmbient, vec3(0.0)) * linearAlbedo * (1.0 - metallic) * occlusion * gDiffuseWeight + directionalLight + pointLightSum
                 : (uAmbient + directionalLight * sssDirectTint + pointLightSum) * baseColor + pointSpecularSum;
    // GI transports outgoing diffuse light, not ambient, fog or post-processing.
    bounceSource = pbr ? directionalDiffuse + pointBounceSum
                      : (directionalLight * sssDirectTint + pointBounceSum) * linearAlbedo * giVisibility;

    if (uIndirectWorldEnabled) {
        result += baseColor * pointIndirectSum * max(uIndirectWorldStrength, 0.0) * (pbr ? (1.0 - metallic) * occlusion * gDiffuseWeight : 1.0);
    }
    }
#ifndef NX_VELDRID_NO_SHADER_GRAPH
    if (opticalTransmission > 0.0 || opticalReflection > 0.0) {
        if (!pbr && opticalTransmission > 0.0) result *= 1.0 - opticalTransmission;
        vec3 n = gl_FrontFacing ? vertexNormal : -vertexNormal;
        vec3 v = safeDirection(uCameraPosition - vFragPos, n);
        float fresnel = graphFresnelDielectric(dot(v, n), gl_FrontFacing ? opticalIor : 1.0 / opticalIor);
        float transmitted = opticalTransmission * (1.0 - fresnel);
        if (uShaderGraphSceneColorAvailable) {
            mat4 viewProj = custom ? uShaderGraphViewProj : uViewProj;
            vec2 size = vec2(textureSize(uShaderGraphSceneColor, 0));
            vec2 pixelUv = (gl_FragCoord.xy - uOpticsViewportOrigin) / size;
            if (opticalTransmission > 0.0) {
                vec3 direction = refract(-v, n, gl_FrontFacing ? 1.0 / opticalIor : opticalIor);
                if (dot(direction, direction) <= 0.0) direction = reflect(-v, n);
                vec4 clip = viewProj * vec4(vFragPos + direction * opticalDepth, 1.0);
                vec2 target = clip.w > 1e-6 ? clip.xy / clip.w * 0.5 + 0.5 : pixelUv;
                vec2 radius = vec2(roughness * roughness * 0.02) * vec2(size.y / size.x, 1.0);
                vec4 behind;
                if (rtxWater) {
                    behind = sampleWaterTransmission(target, pixelUv, size, radius, surfaceNormal);
                } else {
                    behind = texture(uShaderGraphSceneColor, clamp(target, 0.0, 1.0)) * 2.0;
                    behind += texture(uShaderGraphSceneColor, clamp(target + vec2(radius.x, 0.0), 0.0, 1.0));
                    behind += texture(uShaderGraphSceneColor, clamp(target - vec2(radius.x, 0.0), 0.0, 1.0));
                    behind += texture(uShaderGraphSceneColor, clamp(target + vec2(0.0, radius.y), 0.0, 1.0));
                    behind += texture(uShaderGraphSceneColor, clamp(target - vec2(0.0, radius.y), 0.0, 1.0));
                    behind /= 6.0;
                }
                float coverage = clamp(behind.a, 0.0, 1.0);
                if (rtxWater) {
                    // The captured backdrop is already behind this pixel. Do not blend it in a second time.
                    result += toLinear(behind.rgb) * uRtxWaterOptics.rgb * opticalTransmission;
                    alpha = mix(alpha * (1.0 - transmitted), 1.0, coverage);
                } else {
                    result += (pbr ? toLinear(behind.rgb) : behind.rgb) * baseColor * transmitted;
                    alpha *= 1.0 - transmitted * (1.0 - coverage);
                }
            }
            if (opticalReflection > 0.0) {
                vec3 reflectionView = v;
                if (uReflectionTraceSettings.w > 0.0 && viewProj[0].w == 0.0 && viewProj[1].w == 0.0 && viewProj[2].w == 0.0)
                    reflectionView = safeDirection(-uFogInverseViewProj[2].xyz, v);
                vec3 reflectedDirection = reflect(-reflectionView, n);
                vec4 reflectedClip = viewProj * vec4(vFragPos + reflectedDirection * opticalDepth, 1.0);
                vec2 reflectedUv = reflectedClip.w > 1e-6
                    ? reflectedClip.xy / reflectedClip.w * 0.5 + 0.5 : pixelUv;
                float fade;
                vec3 reflected = sampleReflection(viewProj, vFragPos, n, reflectedDirection, reflectedUv,
                    water ? uRoughness : 0.0, rtxWater, fade);
                float reflectionFresnel = rtxWater ? fresnel :
                    mix(gDielectricF0, 1.0, pow(1.0 - clamp(dot(reflectionView, n), 0.0, 1.0), 5.0));
                float reflectionWeight = opticalReflection * reflectionFresnel * fade;
                vec3 reflectedColor = pbr ? toLinear(reflected) : reflected;
                result = mix(result, reflectedColor, reflectionWeight);
            }
        } else {
            if (opticalTransmission > 0.0) alpha *= 1.0 - transmitted;
        }
    }
#endif
    if (uEndPortalSurface) bounceSource = toLinear(baseColor);
#ifndef NX_VELDRID_NO_SHADER_GRAPH
    if (custom) {
        result += graphEmission;
        bounceSource += pbr ? graphEmission : pow(graphEmission, vec3(2.2));
    } else if (uEmissionEnabled && !water) {
#else
    if (uEmissionEnabled && !water) {
#endif
        vec3 emission = (uEmissionColor * emissionMask) * max(uEmissionEnergy, 0.0);
        if (pbr) emission = toLinear(uEmissionColor) * toLinear(emissionMask) * max(uEmissionEnergy, 0.0);
        if (!uIsUnlit && !uEmissionIndirectOnly) result += emission;
        bounceSource += pbr ? emission : pow(max(uEmissionColor * emissionMask, 0.0), vec3(2.2)) * max(uEmissionEnergy, 0.0);
    }
    if (uFogEnabled) {
        float distancePixels = length(vFragPos - uCameraPosition) * 64.0;
        float distanceFog = smoothstep(max(uFogDistance - uFogFadeSize, 0.0), max(uFogDistance, 1.0), distancePixels);
        result = mix(result, pbr ? toLinear(uFogColor) : uFogColor, distanceFog);
        giVisibility *= 1.0 - distanceFog;
        if (uHeightFogEnabled) {
            float worldHeightPixels = vFragPos.y * 64.0;
            float heightStart = uFogHeight + uHeightFogOffset;
            float heightFog = 1.0 - smoothstep(heightStart, heightStart + max(uHeightFogSize, 1.0), worldHeightPixels);
            result = mix(result, pbr ? toLinear(uHeightFogColor) : uHeightFogColor, heightFog);
            giVisibility *= 1.0 - heightFog;
        }
    }
    // Apply the outline last so material textures, tint/mix, lighting and
    // emission affect only the glyph fill and cannot overwrite its colour.
    if (uIsTextAlphaMask)
        result = mix(uTextOutlineColor.rgb, result, textFillWeight);
    GiAlbedo = vec4(linearAlbedo, giVisibility * textFillWeight * alpha);
    GiRadiance = vec4(bounceSource * textFillWeight * alpha, alpha);
    if (uUseEnchantmentGlint && alpha > 0.0 && !uEndPortalSurface) {
        vec2 glintUv = fract(uv * max(uGlintScale, 0.001) + vec2(uEffectTime * uGlintSpeed * 0.05));
        vec4 glintSample = texture(uGlintTexture, glintUv);
        float glintWeight = clamp(max(max(glintSample.r, glintSample.g), glintSample.b) * glintSample.a
                                  * max(uGlintStrength, 0.0) * alpha, 0.0, 1.0);
        vec3 glintColor = pbr ? toLinear(glintSample.rgb) : glintSample.rgb;
        result = mix(result, glintColor, glintWeight);
    }
    // Leave HDR range intact; downstream scene effects own exposure/tone mapping.
    FragColor   = vec4(pbr ? toDisplay(result) : result, uAlphaClipEnabled ? 1.0 : alpha);
    // Multiply and screen use opacity-weighted source RGB in framebuffer blending.
    if (uPremultiplyBlend) FragColor.rgb *= FragColor.a;
#endif
}
