#version 330 core
out vec4 FragColor;
uniform sampler2D uScene;
uniform vec2 uResolution;
uniform float uTime;
uniform float uDistortion;
uniform float uNoise;
uniform float uScanlines;
uniform float uChromaShift;

float random(vec2 co)
{
    return fract(sin(dot(co, vec2(12.9898, 78.233))) * 43758.5453);
}

void main()
{
    vec2 uv = gl_FragCoord.xy / uResolution;
    float time = uTime + 0.1;

    float wobble = sin(uv.y * 10.0 + time * 2.0) * uDistortion * 0.01;
    uv.x += wobble;

    float fractal = fract(uv.y * uResolution.y * 0.5 + time * 50.0);
    float lines = step(0.5, fractal);
    float trackingError = random(vec2(floor(uv.y * 10.0), floor(time * 3.0))) * lines * uDistortion * 0.05;
    uv.x += trackingError;

    vec2 halfTexel = 0.5 / uResolution;
    float shift = uChromaShift * 0.002;
    vec4 red = texture(uScene, clamp(vec2(uv.x + shift, uv.y), halfTexel, 1.0 - halfTexel));
    vec4 green = texture(uScene, clamp(uv, halfTexel, 1.0 - halfTexel));
    vec4 blue = texture(uScene, clamp(vec2(uv.x - shift, uv.y), halfTexel, 1.0 - halfTexel));
    vec4 color = vec4(red.r, green.g, blue.b, green.a);

    float scanline = sin(uv.y * 90.0 + time / 3.0 +
        sin(uv.x * 10.0 + time * 2.0) * uDistortion * 0.01) * 0.5 + 0.5;
    scanline = mix(1.0, scanline, uScanlines);
    color.rgb *= scanline;

    float noise = random(vec2(uv.y * time, time)) * uNoise;
    color.rgb += vec3(noise * 0.1);

    float damage = step(0.998, random(vec2(time * 0.5, floor(uv.y * 100.0)))) * uNoise;
    color.rgb = mix(color.rgb, vec3(random(uv + vec2(time))), damage);
    FragColor = vec4(clamp(color.rgb, 0.0, 1.0), color.a);
}