vec3 waterWaveNormal(vec3 normal, vec3 world, vec4 waves)
{
    float blend = waves.x * smoothstep(0.8, 0.9, normal.y);
    if (blend <= 0.0) return normal;

    // World positions are in blocks; the reference waveform is in 16 units per block.
    vec2 position = world.xz * (16.0 / max(waves.z * 0.75, 0.01));
    vec2 slope = vec2(0.0);
    for (int i = 0; i < 8 && i < int(waves.w); ++i) {
        float octave = float(i);
        float angle = octave * 0.82;
        vec2 axis = vec2(cos(angle), sin(angle));
        vec2 across = vec2(-axis.y, axis.x);
        float frequency = 0.16 * pow(1.45, octave);
        float offset = octave * 2.4;
        float warp = dot(position, across) * frequency * 0.37 + offset * 1.618;
        float phase = dot(position, axis) * frequency + waves.y * 1.8 * pow(1.35, octave)
                    + offset + sin(warp) * 0.55;
        slope += (axis + across * (0.55 * 0.37 * cos(warp))) * (0.012 * pow(0.76, octave) * cos(phase));
    }
    return normalize(mix(normal, normalize(vec3(-slope.x, 1.0, -slope.y)), blend));
}
