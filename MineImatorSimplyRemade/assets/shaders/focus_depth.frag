#version 330 core

uniform sampler2D uDepth;
uniform ivec2 uPoint;
uniform bool uPointOnly;
uniform bool uNearest;
out float FocusDepth;

void main()
{
    if (uPointOnly) {
        FocusDepth = texelFetch(uDepth, uPoint, 0).r;
        return;
    }

    ivec2 start = ivec2(gl_FragCoord.xy) * 4;
    ivec2 end = min(start + ivec2(4), textureSize(uDepth, 0));
    float result = 1.0; // Empty tiles stay empty on subsequent reduction passes.
    for (int y = start.y; y < end.y; ++y)
        for (int x = start.x; x < end.x; ++x) {
            float d = texelFetch(uDepth, ivec2(x, y), 0).r;
            if (d >= 0.0 && d < 1.0)
                result = result == 1.0 ? d : (uNearest ? min(result, d) : max(result, d));
        }
    FocusDepth = result;
}
