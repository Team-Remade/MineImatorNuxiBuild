namespace MineImatorSimplyRemade.core.graphics;

internal static class VeldridRasterShaderSources
{
    internal static IEnumerable<(string Name, string Vertex, string Fragment)> Sources(Func<string, string> load)
    {
        var imgui = ImGuiSources();
        yield return ("ImGui", imgui.Vertex, imgui.Fragment);
        var scene = SceneSources(load);
        yield return ("Scene", scene.Vertex, scene.Fragment);
        foreach (BuiltInRasterShader shader in BuiltInRasterShaderCatalog.RasterShaders)
        {
            if (shader.ExcludeShaderGraphs) continue; // Native scene shaders already exclude graphs.
            string vertexName = shader.VertexShader;
            string fragmentName = shader.FragmentShader;
            bool remapClipZ = vertexName is "billboard.vert" or "gizmo.vert" or "lightring.vert" or "pick.vert" or
                "simple.vert" or "shadow_depth.vert" or "point_shadow_depth.vert";
            foreach (bool flipClipY in new[] { false, true })
            {
                string vertexSource = load(vertexName);
                string fragmentSource = load(fragmentName);
                var program = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                    disableShaderGraphs: vertexName == "simple.vert");
                yield return ($"{vertexName}/{fragmentName} (flip Y: {flipClipY})", program.VertexSource, program.FragmentSource);
                if (vertexName == "simple.vert" && fragmentName == "simple.frag")
                {
                    var fastPreview = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_FAST_PREVIEW"]);
                    yield return ($"{vertexName}/{fragmentName} fast preview (flip Y: {flipClipY})",
                        fastPreview.VertexSource, fastPreview.FragmentSource);

                    var staticScene = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_STATIC_GEOMETRY"]);
                    yield return ($"{vertexName}/{fragmentName} static scene (flip Y: {flipClipY})",
                        staticScene.VertexSource, staticScene.FragmentSource);

                    var staticFastPreview = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_FAST_PREVIEW", "NX_VELDRID_STATIC_GEOMETRY"]);
                    yield return ($"{vertexName}/{fragmentName} static fast preview (flip Y: {flipClipY})",
                        staticFastPreview.VertexSource, staticFastPreview.FragmentSource);

                    var instanced = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_INSTANCED"]);
                    yield return ($"{vertexName}/{fragmentName} instanced (flip Y: {flipClipY})",
                        instanced.VertexSource, instanced.FragmentSource);

                    var instancedFastPreview = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_INSTANCED", "NX_VELDRID_FAST_PREVIEW"]);
                    yield return ($"{vertexName}/{fragmentName} instanced fast preview (flip Y: {flipClipY})",
                        instancedFastPreview.VertexSource, instancedFastPreview.FragmentSource);
                }
            }
        }
        foreach (var (vertexName, fragmentName) in NativeOnlyPrograms())
        {
            foreach (bool flipClipY in new[] { false, true })
            {
                var program = VeldridGlslAdapter.Adapt(load(vertexName), load(fragmentName), flipClipY,
                    remapClipZ: false);
                yield return ($"{vertexName}/{fragmentName} (flip Y: {flipClipY})", program.VertexSource, program.FragmentSource);
            }
        }
    }

    internal static (string Vertex, string Fragment) ImGuiSources()
    {
        const string vertex = """
            #version 450
            layout(set=0,binding=0) uniform Transform { vec4 scaleOffset; };
            layout(location=0) in vec2 Position;
            layout(location=1) in vec2 UV;
            layout(location=2) in vec4 Color;
            layout(location=0) out vec2 uv;
            layout(location=1) out vec4 color;
            void main() {
                gl_Position = vec4(Position * scaleOffset.xy + scaleOffset.zw, 0, 1);
                uv = UV; color = Color;
            }
            """;
        const string fragment = """
            #version 450
            layout(set=0,binding=1) uniform texture2D Image;
            layout(set=0,binding=2) uniform sampler Filter;
            layout(location=0) in vec2 uv;
            layout(location=1) in vec4 color;
            layout(location=0) out vec4 result;
            void main() { result = color * texture(sampler2D(Image, Filter), uv); }
            """;
        return (vertex, fragment);
    }

    internal static (string Vertex, string Fragment) SceneSources(Func<string, string> load)
    {
        const string uniforms = """
            layout(set = 0, binding = 0) uniform DrawData {
                mat4 Mvp;
                mat4 NormalMatrix;
                mat4 Model;
                vec4 Albedo;
                vec4 Blend;
                vec4 Mix;
                vec4 Emission;
                vec4 Ambient;
                vec4 LightColor;
                vec4 LightDirection;
                vec4 Options;
                vec4 MapOptions;
                vec4 WindParameters;
                vec4 WindOptions;
                vec4 UvTransform;
                vec4 UvAnimationMirror;
                vec4 PortalOptions;
                vec4 PortalCamera;
                vec4 MultiplyHsv;
                vec4 AddRgb;
                vec4 AddHsv;
                vec4 SubtractRgb;
                vec4 SubtractHsv;
                vec4 SunLightColor;
                vec4 SunLightDirection;
                vec4 MoonLightColor;
                vec4 MoonLightDirection;
                vec4 FogColorDistance;
                vec4 FogFadeHeight;
                vec4 HeightFogColorSize;
                vec4 HeightFogOffsetOptions;
                vec4 CameraPositionPointLights;
            };
            """;
        string wind = """
            #define WIND_CUSTOM_UNIFORMS
            #define uWindEnabled (WindOptions.w > 0.5)
            #define uWindKind int(WindOptions.z)
            #define uWindParameters WindParameters
            #define uWindDirection WindOptions.xy
            #define uWindModel Model
            #define uWindInverseModel inverse(Model)

            """ + load("wind.glsl");
        string vertex = "#version 450\n" + uniforms + "\n" + wind + "\n" + """
            layout(location = 0) in vec3 Position;
            layout(location = 1) in vec3 Normal;
            layout(location = 2) in vec2 TexCoord;
            layout(location = 0) out vec3 vNormal;
            layout(location = 1) out vec2 vUv;
            layout(location = 2) out vec3 vWorldPosition;
            void main() {
                vec4 position = vec4(Position, 1.0);
                vec3 normal = windNormal(position, Normal, TexCoord);
                position = windPosition(position, TexCoord);
                gl_Position = Mvp * position;
                if (Options.y > 0.5) gl_Position.z = (gl_Position.z + gl_Position.w) * 0.5;
                gl_Position.y *= Options.z;
                vNormal = mat3(NormalMatrix) * normal;
                vNormal = length(vNormal) > 0.00001 ? normalize(vNormal) : vec3(0, 1, 0);
                vec2 uv = vec2(TexCoord.x, TexCoord.y * UvAnimationMirror.x + UvAnimationMirror.y);
                uv *= UvTransform.zw;
                if (UvAnimationMirror.z > 0.5) uv.x = abs(fract(uv.x * 0.5) * 2.0 - 1.0);
                if (UvAnimationMirror.w > 0.5) uv.y = abs(fract(uv.y * 0.5) * 2.0 - 1.0);
                vUv = uv + UvTransform.xy;
                vWorldPosition = (Model * position).xyz;
            }
            """;
        string fragment = "#version 450\n" + uniforms + load("material_colors.glsl") + "\n" +
            load("end_portal.glsl") + "\n" + """
            layout(set = 0, binding = 1) uniform texture2D AlbedoTexture;
            layout(set = 0, binding = 2) uniform texture2D AlphaTexture;
            layout(set = 0, binding = 3) uniform texture2D NormalTexture;
            layout(set = 0, binding = 4) uniform texture2D EmissionTexture;
            layout(set = 0, binding = 5) uniform sampler SurfaceSampler;
            struct PointLight {
                vec4 PositionRange;
                vec4 ColorEnergy;
                vec4 DirectionOuterCos;
                vec4 IndirectInnerSpecular;
            };
            layout(set = 0, binding = 6, std430) readonly buffer PointLightBuffer {
                PointLight PointLights[];
            };
            layout(location = 0) in vec3 vNormal;
            layout(location = 1) in vec2 vUv;
            layout(location = 2) in vec3 vWorldPosition;
            layout(location = 0) out vec4 Color;
            vec3 safeDirection(vec3 direction, vec3 fallback) {
                float lengthSquared = dot(direction, direction);
                return lengthSquared > 0.00000001 ? direction * inversesqrt(lengthSquared) : fallback;
            }
            vec3 mappedNormal(vec3 normal) {
                if (MapOptions.x < 0.5) return normal;
                vec3 dpdx = dFdx(vWorldPosition);
                vec3 dpdy = dFdy(vWorldPosition);
                vec2 duvdx = dFdx(vUv);
                vec2 duvdy = dFdy(vUv);
                float determinant = duvdx.x * duvdy.y - duvdx.y * duvdy.x;
                float uvScale = sqrt(dot(duvdx, duvdx) * dot(duvdy, duvdy));
                if (abs(determinant) <= max(uvScale * 0.000001, 1e-20)) return normal;
                vec3 tangent = (dpdx * duvdy.y - dpdy * duvdx.y) / determinant;
                vec3 bitangent = (dpdy * duvdx.x - dpdx * duvdy.x) / determinant;
                tangent -= normal * dot(normal, tangent);
                if (dot(tangent, tangent) <= 1e-20 || dot(bitangent, bitangent) <= 1e-20) return normal;
                tangent = normalize(tangent);
                float handedness = dot(cross(normal, tangent), bitangent);
                if (abs(handedness) <= 1e-20) return normal;
                bitangent = cross(normal, tangent) * sign(handedness);
                vec3 sampleNormal = textureGrad(sampler2D(NormalTexture, SurfaceSampler), vUv, duvdx, duvdy).rgb * 2.0 - 1.0;
                vec3 mapped = mat3(tangent, bitangent, normal) * sampleNormal;
                return dot(mapped, mapped) > 1e-20 ? normalize(mapped) : normal;
            }
            void main() {
                vec4 texel = texture(sampler2D(AlbedoTexture, SurfaceSampler), vUv);
                if (PortalOptions.x > 0.5)
                    texel = vec4(endPortalColor(vWorldPosition, PortalCamera.xyz, vNormal, PortalOptions.y), 1.0);
                vec4 mask = texture(sampler2D(AlphaTexture, SurfaceSampler), vUv);
                vec3 base = texel.rgb * Albedo.rgb * Blend.rgb;
                base = applyMaterialColors(base, MultiplyHsv.xyz, AddRgb.xyz, AddHsv.xyz, SubtractRgb.xyz, SubtractHsv.xyz);
                base = mix(base, Mix.rgb, clamp(Mix.a, 0.0, 1.0));
                float alpha = texel.a * mask.a * Albedo.a * Blend.a;
                vec3 normal = length(vNormal) > 0.00001 ? normalize(vNormal) : vec3(0, 1, 0);
                normal = mappedNormal(normal);
                if (alpha <= (MapOptions.z > 0.5 ? MapOptions.w : 0.0)) discard;
                if (MapOptions.z > 0.5) alpha = 1.0;
                if (!gl_FrontFacing) normal = -normal;
                vec3 light = Ambient.rgb + LightColor.rgb
                    * max(dot(normal, safeDirection(LightDirection.xyz, normal)), 0.0);
                light += SunLightColor.rgb
                    * max(dot(normal, safeDirection(SunLightDirection.xyz, normal)), 0.0);
                light += MoonLightColor.rgb
                    * max(dot(normal, safeDirection(MoonLightDirection.xyz, normal)), 0.0);
                int pointLightCount = int(CameraPositionPointLights.w + 0.5);
                vec3 viewDirection = safeDirection(CameraPositionPointLights.xyz - vWorldPosition, normal);
                vec3 pointSpecular = vec3(0.0);
                for (int i = 0; i < pointLightCount; i++) {
                    PointLight point = PointLights[i];
                    vec3 toLight = point.PositionRange.xyz - vWorldPosition;
                    float distanceToLight = length(toLight);
                    float range = point.PositionRange.w;
                    if (distanceToLight >= range) continue;
                    vec3 lightDirection = toLight / max(distanceToLight, 0.0001);
                    float attenuation = 1.0 - distanceToLight / max(range, 0.0001);
                    attenuation *= attenuation;
                    float spot = 1.0;
                    if (point.DirectionOuterCos.w > 0.0) {
                        vec3 spotDirection = safeDirection(point.DirectionOuterCos.xyz, -lightDirection);
                        float cone = dot(-lightDirection, spotDirection);
                        if (cone <= point.IndirectInnerSpecular.y) continue;
                        if (cone < point.DirectionOuterCos.w) {
                            float t = (cone - point.IndirectInnerSpecular.y) /
                                max(point.DirectionOuterCos.w - point.IndirectInnerSpecular.y, 0.0001);
                            spot = smoothstep(0.0, 1.0, t);
                        }
                    }
                    float diffuse = max(dot(normal, lightDirection), 0.0);
                    vec3 radiance = point.ColorEnergy.rgb * point.ColorEnergy.w * attenuation * spot;
                    light += radiance * diffuse;
                    vec3 halfVector = safeDirection(viewDirection + lightDirection, normal);
                    float highlight = pow(max(dot(normal, halfVector), 0.0), 32.0)
                        * clamp(point.IndirectInnerSpecular.z, 0.0, 1.0);
                    pointSpecular += radiance * highlight;
                }
                vec3 emissionMask = MapOptions.y > 0.5
                    ? texture(sampler2D(EmissionTexture, SurfaceSampler), vUv).rgb : texel.rgb;
                vec3 result = Options.x > 0.5 || PortalOptions.x > 0.5
                    ? base : base * light + pointSpecular + Emission.rgb * emissionMask;
                if (PortalOptions.x > 0.5 && Options.x < 0.5) result += Emission.rgb * emissionMask;
                if (HeightFogOffsetOptions.w > 0.5) {
                    float distancePixels = distance(vWorldPosition, CameraPositionPointLights.xyz) * 64.0;
                    float distanceFog = smoothstep(
                        max(FogColorDistance.w - FogFadeHeight.x, 0.0),
                        max(FogColorDistance.w, 1.0), distancePixels);
                    result = mix(result, FogColorDistance.rgb, distanceFog);
                    if (HeightFogOffsetOptions.y > 0.5) {
                        float worldHeightPixels = vWorldPosition.y * 64.0;
                        float heightStart = FogFadeHeight.y + HeightFogOffsetOptions.x;
                        float heightFog = 1.0 - smoothstep(
                            heightStart, heightStart + max(HeightFogColorSize.w, 1.0), worldHeightPixels);
                        result = mix(result, HeightFogColorSize.rgb, heightFog);
                    }
                }
                if (Options.w > 0.5) result *= alpha;
                Color = vec4(result, alpha);
            }
            """;
        return (vertex, fragment);
    }

    private static IEnumerable<(string Vertex, string Fragment)> NativeOnlyPrograms()
    {
        yield return ("edge.vert", "focus_depth.frag");
        yield return ("edge.vert", "optics_snapshot.frag");
    }
}