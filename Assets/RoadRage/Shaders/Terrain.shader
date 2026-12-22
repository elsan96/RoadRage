// URP terrain whose cliff layer is laid on from the side as well as from above, so rock faces are not smeared downwards.
// All lighting comes from URP's own terrain passes; only the way layer 0 and layer 3 are read is replaced.
Shader "RoadRage/Terrain"
{
    Properties
    {
        [HideInInspector] [ToggleUI] _EnableHeightBlend("EnableHeightBlend", Float) = 0.0
        _HeightTransition("Height Transition", Range(0, 1.0)) = 0.0
        _TerrainMetres("Terrain width", Float) = 2300
        [HideInInspector] [PerRendererData] _NumLayersCount ("Total Layer Count", Float) = 1.0
        [HideInInspector] _Control("Control (RGBA)", 2D) = "red" {}
        [HideInInspector] _Splat3("Layer 3 (A)", 2D) = "grey" {}
        [HideInInspector] _Splat2("Layer 2 (B)", 2D) = "grey" {}
        [HideInInspector] _Splat1("Layer 1 (G)", 2D) = "grey" {}
        [HideInInspector] _Splat0("Layer 0 (R)", 2D) = "grey" {}
        [HideInInspector] _Normal3("Normal 3 (A)", 2D) = "bump" {}
        [HideInInspector] _Normal2("Normal 2 (B)", 2D) = "bump" {}
        [HideInInspector] _Normal1("Normal 1 (G)", 2D) = "bump" {}
        [HideInInspector] _Normal0("Normal 0 (R)", 2D) = "bump" {}
        [HideInInspector] _Mask3("Mask 3 (A)", 2D) = "grey" {}
        [HideInInspector] _Mask2("Mask 2 (B)", 2D) = "grey" {}
        [HideInInspector] _Mask1("Mask 1 (G)", 2D) = "grey" {}
        [HideInInspector] _Mask0("Mask 0 (R)", 2D) = "grey" {}
        [HideInInspector][Gamma] _Metallic0("Metallic 0", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic1("Metallic 1", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic2("Metallic 2", Range(0.0, 1.0)) = 0.0
        [HideInInspector][Gamma] _Metallic3("Metallic 3", Range(0.0, 1.0)) = 0.0
        [HideInInspector] _Smoothness0("Smoothness 0", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness1("Smoothness 1", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness2("Smoothness 2", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Smoothness3("Smoothness 3", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _MainTex("BaseMap (RGB)", 2D) = "grey" {}
        [HideInInspector] _BaseColor("Main Color", Color) = (1,1,1,1)
        [HideInInspector] _TerrainHolesTexture("Holes Map (RGB)", 2D) = "white" {}
        [ToggleUI] _EnableInstancedPerPixelNormal("Enable Instanced per-pixel normal", Float) = 1.0
    }

    SubShader
    {
        Tags { "Queue" = "Geometry-100" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Lit" "IgnoreProjector" = "False" "TerrainCompatible" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SplatmapVert
            #pragma fragment CliffFragment

            #define _METALLICSPECGLOSSMAP 1
            #define _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A 1

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap

            #pragma shader_feature_local_fragment _TERRAIN_BLEND_HEIGHT
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _MASKMAP
            #pragma shader_feature_local _TERRAIN_INSTANCED_PERPIXEL_NORMAL

            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float _TerrainMetres;
            static float3 rrPos;        // set once per pixel by CliffFragment
            static half3 rrNormal, rrTangent, rrBitangent, rrWeight;

            half4 Sides(Texture2D tex, SamplerState s, float2 top, float bias)
            {
                float k = _Splat3_ST.x / _TerrainMetres;
                return tex.SampleBias(s, top, bias) * rrWeight.y + tex.SampleBias(s, rrPos.zy * k, bias) * rrWeight.x + tex.SampleBias(s, rrPos.xy * k, bias) * rrWeight.z;
            }

            // Stand-ins that answer .Sample like a texture does
            struct CliffColour
            {
                half unused;
                half4 SampleBias(SamplerState s, float2 uv, float b) { return Sides(_Splat3, s, uv, b); }
                half4 Sample(SamplerState s, float2 uv) { return Sides(_Splat3, s, uv, 0); }
            };
            struct CliffMask
            {
                half unused;
                half4 SampleBias(SamplerState s, float2 uv, float b) { return Sides(_Mask3, s, uv, b); }
                half4 Sample(SamplerState s, float2 uv) { return Sides(_Mask3, s, uv, 0); }
            };
            struct CliffNormal
            {
                half unused;
                half4 SampleBias(SamplerState s, float2 uv, float b)
                {
                    float k = _Splat3_ST.x / _TerrainMetres;
                    half2 y = UnpackNormal(_Normal3.SampleBias(s, uv, b)).xy, x = UnpackNormal(_Normal3.SampleBias(s, rrPos.zy * k, b)).xy, z = UnpackNormal(_Normal3.SampleBias(s, rrPos.xy * k, b)).xy;
                    half3 w = half3(y.x, 0, y.y) * rrWeight.y + half3(0, x.y, x.x) * rrWeight.x + half3(z.x, z.y, 0) * rrWeight.z;
                    // back to a packed tangent-space normal, which is what the caller expects
                    half2 t = clamp(half2(dot(w, rrTangent), dot(w, rrBitangent)), -0.98, 0.98) * 0.5 + 0.5;
                    return half4(1, t.y, 1, t.x);
                }
                half4 Sample(SamplerState s, float2 uv) { return SampleBias(s, uv, 0); }
            };
            // Open ground: a second, larger copy hides the repeat
            struct OpenColour
            {
                half unused;
                half4 SampleBias(SamplerState s, float2 uv, float b)
                {
                    half4 a = _Splat0.SampleBias(s, uv, b), c = _Splat0.SampleBias(s, float2(-uv.y, uv.x) * 0.173 + 0.37, b);
                    return half4(lerp(a.rgb, c.rgb, 0.42), a.a);
                }
                half4 Sample(SamplerState s, float2 uv) { return SampleBias(s, uv, 0); }
            };
            static CliffColour rrCliffColour;
            static CliffMask rrCliffMask;
            static CliffNormal rrCliffNormal;
            static OpenColour rrOpenColour;

            #define rrOpenColour_ST _Splat0_ST
            #define rrCliffColour_ST _Splat3_ST
            #define _Splat0 rrOpenColour
            #define _Splat3 rrCliffColour
            #define _Mask3 rrCliffMask
            #define _Normal3 rrCliffNormal
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"
            #undef _Splat0
            #undef _Splat3
            #undef _Mask3
            #undef _Normal3

            void CliffFragment(Varyings IN, out half4 outColor : SV_Target0)
            {
                rrPos = IN.positionWS;
                #if defined(ENABLE_TERRAIN_PERPIXEL_NORMAL)
                    float2 at = (IN.uvMainAndLM.xy / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
                    rrNormal = normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, at).rgb * 2 - 1);
                #else
                    rrNormal = normalize(IN.normal.xyz);
                #endif
                half3 c = cross(half3(0, 0, 1), rrNormal);
                rrTangent = -c; rrBitangent = cross(rrNormal, c);
                half3 w = pow(abs(rrNormal), 5);
                rrWeight = w / (w.x + w.y + w.z);
                SplatmapFragment(IN, outColor);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Terrain/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Terrain/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Terrain/Lit/DEPTHNORMALS"
        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
    }
    Dependency "AddPassShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)"
    Dependency "BaseMapShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)"
    Dependency "BaseMapGenShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)"
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
