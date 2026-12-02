// Soft white outline + subtle rim glow for collectible mushrooms (URP).
// IMPORTANT: every pass uses ZTest LEqual with ZWrite Off, so the outline is depth-tested
// against the scene. It is NEVER drawn through walls, trees, terrain or any other obstacle
// (no X-ray effect).
Shader "Ligaya/MushroomOutline"
{
    Properties
    {
        [HDR] _OutlineColor("Outline Color", Color) = (1, 1, 1, 0.9)
        _OutlineWidth("Outline Width (pixels)", Range(0, 6)) = 2.0
        [HDR] _GlowColor("Rim Glow Color", Color) = (1, 1, 1, 1)
        _GlowStrength("Rim Glow Strength", Range(0, 1)) = 0.25
        _GlowPower("Rim Glow Power", Range(0.5, 8)) = 3.0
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

        // ------------------------------------------------------------------
        // Pass 1: silhouette outline (inverted hull, constant pixel width).
        // ------------------------------------------------------------------
        Pass
        {
            Name "MushroomOutlineHull"
            Tags { "LightMode" = "SRPDefaultUnlit" }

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
                half4 _GlowColor;
                half _GlowStrength;
                half _GlowPower;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float3 smoothNormalOS : TEXCOORD3; // averaged normals baked by MushroomPickup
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

                // Use the smoothed normal when available so hard edges do not split the outline.
                float3 n = dot(input.smoothNormalOS, input.smoothNormalOS) > 0.0001
                    ? input.smoothNormalOS
                    : input.normalOS;

                float4 positionCS = TransformObjectToHClip(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(n));
                float3 normalCS = mul((float3x3)UNITY_MATRIX_VP, normalWS);

                // Direction in pixel space, then offset by N pixels (perspective-correct via w).
                float2 dir = normalCS.xy * _ScreenParams.xy;
                float len = length(dir);
                dir = len > 1e-5 ? dir / len : float2(0, 0);
                positionCS.xy += dir * _OutlineWidth * positionCS.w * 2.0 / _ScreenParams.xy;

                output.positionCS = positionCS;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                return half4(_OutlineColor.rgb, _OutlineColor.a);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 2: very subtle fresnel rim glow on the visible surface.
        // ------------------------------------------------------------------
        Pass
        {
            Name "MushroomRimGlow"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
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
                half4 _GlowColor;
                half _GlowStrength;
                half _GlowPower;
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

                // Tiny depth bias toward the camera so the glow does not z-fight with the
                // mushroom's own surface. Far too small to ever reveal anything behind obstacles.
                #if UNITY_REVERSED_Z
                    output.positionCS.z += 0.00001 * output.positionCS.w;
                #else
                    output.positionCS.z -= 0.00001 * output.positionCS.w;
                #endif

                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                half fresnel = pow(saturate(1.0 - abs(dot(n, v))), _GlowPower);
                return half4(_GlowColor.rgb, saturate(fresnel * _GlowStrength));
            }
            ENDHLSL
        }
    }

    Fallback Off
}

