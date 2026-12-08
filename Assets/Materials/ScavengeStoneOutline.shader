// Constant-pixel screen-space silhouette outline for Scavenge (blue rocks) and Echolocation (red soldiers) (URP).
// Rendered in Transparent queue after ScavengeStoneBody on the depth-cleared vision overlay camera,
// ensuring targets remain clearly identifiable even at long distances and behind solid obstacles.
Shader "Ligaya/ScavengeStoneOutline"
{
    Properties
    {
        [HDR] _OutlineColor("Outline Color", Color) = (0.12, 0.56, 1.0, 0.98)
        _OutlineWidth("Outline Width (pixels)", Range(0.5, 8.0)) = 3.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ScavengeStoneOutline"
            Tags { "LightMode" = "UniversalForward" }

            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                half _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS     : POSITION;
                float3 normalOS       : NORMAL;
                float3 smoothNormalOS : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 n = dot(input.smoothNormalOS, input.smoothNormalOS) > 0.0001
                    ? input.smoothNormalOS
                    : input.normalOS;

                float4 positionCS = TransformObjectToHClip(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(n));
                float3 normalCS = mul((float3x3)UNITY_MATRIX_VP, normalWS);

                float2 dir = normalCS.xy * _ScreenParams.xy;
                float len = length(dir);
                dir = len > 1e-5 ? dir / len : float2(0.0, 1.0);
                positionCS.xy += dir * _OutlineWidth * positionCS.w * 2.0 / _ScreenParams.xy;

                // Slight depth push away from camera so the outline never overlaps the stone's front face.
                #if UNITY_REVERSED_Z
                    positionCS.z = max(0.0, positionCS.z - 0.0001 * positionCS.w);
                #else
                    positionCS.z = min(positionCS.w, positionCS.z + 0.0001 * positionCS.w);
                #endif

                output.positionCS = positionCS;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                return _OutlineColor;
            }
            ENDHLSL
        }
    }

    Fallback Off
}

