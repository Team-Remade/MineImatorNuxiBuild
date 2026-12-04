#version 330 core

// Veldrid only: snapshots the scene drawn so far before a screen-space reflection or fog volume draws, because a
// draw cannot sample the depth and normal attachments it is rendering into. Each pixel takes the nearest source
// texel under its centre, as the OpenGL viewport's GL_NEAREST framebuffer blit does at reduced resolution.
uniform sampler2D uSceneDepth;
uniform sampler2D uSceneNormals;
uniform bool uCopyNormals;
uniform vec2 uSourceSize;
uniform vec2 uTargetSize;

layout(location = 0) out vec4 SnapshotDepth;
layout(location = 1) out vec4 SnapshotNormals;

void main()
{
    ivec2 texel = clamp(ivec2(floor(gl_FragCoord.xy * uSourceSize / uTargetSize)), ivec2(0), ivec2(uSourceSize) - 1);
    SnapshotDepth = vec4(texelFetch(uSceneDepth, texel, 0).r);
    SnapshotNormals = uCopyNormals ? texelFetch(uSceneNormals, texel, 0) : vec4(0.0);
}
