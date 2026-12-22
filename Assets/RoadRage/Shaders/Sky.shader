// A photographed sky, coloured for the map, that melts into the map's fog at the horizon and into its ground below.
Shader "RoadRage/Sky"
{
    Properties
    {
        [NoScaleOffset] _Tex("Sky", Cube) = "grey" {}
        [HDR] _Tint("Tint", Color) = (1, 1, 1, 1)
        [HDR] _Haze("Horizon haze", Color) = (0.5, 0.5, 0.5, 1)
        [HDR] _Ground("Ground", Color) = (0.2, 0.2, 0.2, 1)
        _Rotation("Rotation", Range(0, 360)) = 0
        _HazeHeight("Haze height", Range(0.01, 0.6)) = 0.16
        _Limit("Brightest value", Float) = 40
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            samplerCUBE _Tex;
            half4 _Tex_HDR, _Tint, _Haze, _Ground;
            float _Rotation, _HazeHeight, _Limit;

            struct V { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            V Vert(appdata_base v)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            half4 Frag(V i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float s, c;
                sincos(radians(_Rotation), s, c);
                float3 r = float3(c * d.x - s * d.z, max(d.y, 0.004), s * d.x + c * d.z);
                half3 sky = min(DecodeHDR(texCUBE(_Tex, r), _Tex_HDR), _Limit) * _Tint.rgb;
                float haze = 1 - smoothstep(-0.01, _HazeHeight, d.y);
                sky = lerp(sky, _Haze.rgb, haze * haze * _Haze.a);
                return half4(lerp(sky, _Ground.rgb, smoothstep(0.0, -0.22, d.y)), 1);
            }
            ENDHLSL
        }
    }
}
