#version 330 core

#include "material_colors.glsl"

in vec3 vWorldPos;
in vec2 vTexCoord;

uniform vec3  uLightPos;
uniform float uFarPlane;
uniform sampler2D uTexture;
uniform sampler2D uAlphaMask;
uniform bool  uUseTexture;
uniform bool  uUseAlphaMask;
uniform float uAlpha;
uniform bool  uAlphaClipEnabled;
uniform float uAlphaClipThreshold;
uniform bool  uAlphaHashed;
uniform bool  uTransparentShadows;
uniform int   uShadowChannel;
uniform float uShadowNoiseSeed;
uniform vec3  uAlbedo;
uniform vec4  uBlendColor;
uniform vec4  uMixColor;
uniform bool  uPbrEnabled;
uniform float uTransmission;
uniform bool  uIsTextAlphaMask;
uniform vec4  uTextOutlineColor;
uniform vec3  uMultiplyHsv;
uniform vec3  uAddRgb;
uniform vec3  uAddHsv;
uniform vec3  uSubtractRgb;
uniform vec3  uSubtractHsv;

layout(location = 0) out vec4 FragColor;

float alphaCutoff()
{
    if (!uAlphaClipEnabled) return 0.0;
    if (!uAlphaHashed) return uAlphaClipThreshold;
    return fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
}

float randomCoverage()
{
    return fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(uShadowNoiseSeed),
        vec2(0.06711056, 0.00583715))));
}

void main()
{
    vec4 texel = uUseTexture ? texture(uTexture, vTexCoord) : vec4(1.0);
    float alpha = uAlpha * texel.a;
    float textFillWeight = 1.0;
    if (uTransparentShadows) {
        alpha *= uBlendColor.a;
        if (uUseAlphaMask) {
            vec4 mask = texture(uAlphaMask, vTexCoord);
            alpha *= mask.a;
            if (uIsTextAlphaMask && mask.a > 0.0)
                textFillWeight = clamp(mask.r / mask.a, 0.0, 1.0);
        }
    }

    if (alpha <= alphaCutoff())
        discard;

    if (uTransparentShadows) {
        vec3 tint = uPbrEnabled
            ? pow(max(texel.rgb, vec3(0.0)), vec3(2.2)) * pow(max(uAlbedo, vec3(0.0)), vec3(2.2))
            : texel.rgb * uAlbedo;
        tint *= uPbrEnabled ? pow(max(uBlendColor.rgb, vec3(0.0)), vec3(2.2)) : uBlendColor.rgb;
        if (hasMaterialColors(uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv))
        {
            vec3 displayTint = uPbrEnabled ? pow(max(tint, vec3(0.0)), vec3(1.0 / 2.2)) : tint;
            displayTint = applyMaterialColors(displayTint, uMultiplyHsv, uAddRgb, uAddHsv, uSubtractRgb, uSubtractHsv);
            tint = uPbrEnabled ? pow(max(displayTint, vec3(0.0)), vec3(2.2)) : displayTint;
        }
        vec3 mixColor = uPbrEnabled
            ? pow(max(uMixColor.rgb, vec3(0.0)), vec3(2.2))
            : uMixColor.rgb;
        tint = mix(tint, mixColor, clamp(uMixColor.a, 0.0, 1.0));
        if (uIsTextAlphaMask) {
            vec3 outline = uPbrEnabled
                ? pow(max(uTextOutlineColor.rgb, vec3(0.0)), vec3(2.2))
                : uTextOutlineColor.rgb;
            tint = mix(outline, tint, textFillWeight);
        }

        float opacity = uAlphaClipEnabled ? 1.0 : clamp(alpha, 0.0, 1.0);
        float channelTint = uShadowChannel == 0 ? tint.r : uShadowChannel == 1 ? tint.g : tint.b;
        float materialTransmission = uPbrEnabled ? clamp(uTransmission, 0.0, 1.0) : 0.0;
        float transmitted = (1.0 - opacity + opacity * materialTransmission) * clamp(channelTint, 0.0, 1.0);
        float blocked = 1.0 - transmitted;
        if (randomCoverage() >= blocked)
            discard;
    }

    float lightDistance = length(vWorldPos - uLightPos);
    gl_FragDepth = lightDistance / uFarPlane;
    if (uTransparentShadows)
        FragColor = vec4(vec3(lightDistance / uFarPlane), 1.0);
}