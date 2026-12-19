#version 330 core

in vec2 vTexCoord;

#ifdef NX_VELDRID
uniform int uPickId;
uniform vec2 uPickOrigin;
uniform bool uPickDepth;
#else
uniform vec3 uPickColor;
#endif
uniform vec4  uBlendColor;
uniform float uAlpha;
uniform bool  uAlphaClipEnabled;
uniform float uAlphaClipThreshold;
uniform bool  uAlphaHashed;

float alphaCutoff()
{
    if (!uAlphaClipEnabled) return 0.0;
    if (!uAlphaHashed) return uAlphaClipThreshold;
    vec2 pixel = gl_FragCoord.xy;
#ifdef NX_VELDRID
    // Hash the original viewport pixel, not the texel in the cursor-sized target.
    pixel += uPickOrigin;
#endif
    return fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
}
uniform sampler2D uTexture;
uniform bool  uUseTexture;
uniform sampler2D uAlphaMask;
uniform bool  uUseAlphaMask;
uniform bool  uForceOpaque;

#ifdef NX_VELDRID
out float PickSample;
#else
out vec4 FragColor;
#endif

void main() {
    float alpha = uForceOpaque ? 1.0 : (uAlpha * uBlendColor.a);

    if (!uForceOpaque && uUseTexture) {
        vec4 texSample = texture(uTexture, vTexCoord);
        alpha *= texSample.a;
    }
    if (!uForceOpaque && uUseAlphaMask)
        alpha *= texture(uAlphaMask, vTexCoord).a;

    if (alpha <= alphaCutoff())
        discard;

#ifdef NX_VELDRID
    // Float32 represents every 24-bit pick ID exactly. A color attachment also
    // permits partial copies on backends that cannot region-copy depth images.
    PickSample = uPickDepth ? gl_FragCoord.z : float(uPickId);
#else
    FragColor = vec4(uPickColor, 1.0);
#endif
}
