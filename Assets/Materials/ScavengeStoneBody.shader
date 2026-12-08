// Translucent body + bright rim fill for Scavenge (blue rocks) and Echolocation (red soldiers) (URP).
// Rendered on the dedicated vision overlay camera (depth cleared, post-processing disabled)
// so highlighted targets remain vivid through walls, terrain, and obstacles while the world is grayscale.
Shader "Ligaya/ScavengeStoneBody"
{
    Properties
    {
        [HDR] _CoreColor("Core Color", Color) = (0.08, 0.42, 0.98, 0.38)
        [HDR] _RimColor("Rim Color", Color) = (0.20, 0.65, 1.0, 0.94)
        _RimPower("Rim Power", Range(0.5, 6.0)) = 2.0
        _PulseSpeed("Pulse Speed", Range(0.0, 10.0)) = 4.5
        _PulseAmount("Pulse Amount", Range(0.0, 0.35)) = 0.08
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+50"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ScavengeStoneBody"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _RimColor;
                half _RimPower;
                half _PulseSpeed;
                half _PulseAmount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 viewDirWS  : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                half fresnel = pow(saturate(1.0 - abs(dot(n, v))), _RimPower);

                half pulse = 1.0 - _PulseAmount + _PulseAmount * (0.5 + 0.5 * sin(_Time.y * _PulseSpeed));
                half4 col = lerp(_CoreColor, _RimColor, fresnel);
                col.rgb *= pulse;
                col.a = saturate(col.a * pulse);
                return col;
            }
            ENDHLSL
        }
    }

    Fallback Off
}

