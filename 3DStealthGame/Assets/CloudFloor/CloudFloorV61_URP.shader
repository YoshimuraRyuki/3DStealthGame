Shader "CORE CARRY/Cloud Floor V6.1 (URP)"
{
    Properties
    {
        _UseCellColors ("Use generated connected floor colors", Range(0,1)) = 0
        _UseSolidColor ("Use single cloud color", Range(0,1)) = 0
        _SolidColor ("Cloud color", Color) = (0.965,0.957,1,1)
        _White ("Cloud white", Color) = (0.965,0.957,1,1)
        _Blue ("Pastel blue", Color) = (0.780,0.906,0.980,1)
        _Pink ("Pastel pink", Color) = (0.973,0.820,0.910,1)
        _Lilac ("Pastel lilac", Color) = (0.859,0.812,0.969,1)
        _TileSize ("Grid spacing", Float) = 1
        _ColorScale ("Color frequency", Range(0.1,3)) = 1
        _ColorStrength ("Color strength", Range(0,1)) = 0.86
        _AmbientGlow ("Subtle ambient fill", Range(0,0.25)) = 0.065
        _SideGlow ("Soft side glow", Range(0,0.5)) = 0.10
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _SolidColor, _White, _Blue, _Pink, _Lilac;
            float _UseCellColors, _UseSolidColor, _TileSize, _ColorScale, _ColorStrength, _AmbientGlow, _SideGlow;
        CBUFFER_END
        half3 CloudColor(float2 p)
        {
            float u=p.x+.28*sin(1.7*p.y+.5*p.x);
            float v=p.y+.24*sin(1.3*p.x-.6*p.y);
            float b=pow(.5+.5*sin(1.38*u+.77*v+.7),3);
            float k=pow(.5+.5*sin(-.93*u+1.24*v+2.6),3);
            float l=pow(.5+.5*sin(1.04*u-1.19*v+4.2),3);
            float w=.16+.28*pow(.5+.5*sin(.91*u+.88*v+1.7),2);
            return lerp(_White.rgb,(w*_White.rgb+b*_Blue.rgb+k*_Pink.rgb+l*_Lilac.rgb)/(w+b+k+l),_ColorStrength);
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; half3 normalWS:TEXCOORD1; half3 vertexLight:TEXCOORD2; half fog:TEXCOORD3; float4 shadowCoord:TEXCOORD4; half4 color:COLOR; };
            Varyings Vert(Attributes v)
            {
                Varyings o; VertexPositionInputs p=GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS=p.positionCS; o.positionWS=p.positionWS; o.normalWS=TransformObjectToWorldNormal(v.normalOS);
                o.vertexLight=VertexLighting(p.positionWS,o.normalWS); o.fog=ComputeFogFactor(p.positionCS.z); o.shadowCoord=GetShadowCoord(p); o.color=v.color; return o;
            }
            half3 DiffuseLight(Light l, half3 n) { return l.color*(saturate(dot(n,l.direction))*l.distanceAttenuation*l.shadowAttenuation); }
            half4 Frag(Varyings i):SV_Target
            {
                half3 n=normalize(i.normalWS);
                half3 c=CloudColor(i.positionWS.xz*_ColorScale/max(_TileSize,.001));
                c=lerp(c,_SolidColor.rgb,saturate(_UseSolidColor));
                c=lerp(c,i.color.rgb,saturate(_UseCellColors));
                Light main=GetMainLight(i.shadowCoord);
                half3 lighting=max(SampleSH(n),half3(.10,.10,.10))+DiffuseLight(main,n)+i.vertexLight;
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData=(InputData)0;
                    inputData.positionWS=i.positionWS;
                    inputData.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);
                    #if USE_FORWARD_PLUS
                    UNITY_LOOP for(uint li=0;li<min(URP_FP_DIRECTIONAL_LIGHTS_COUNT,MAX_VISIBLE_LIGHTS);li++)
                        lighting+=DiffuseLight(GetAdditionalLight(li,i.positionWS,half4(1,1,1,1)),n);
                    #endif
                    uint count=GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(count)
                        lighting+=DiffuseLight(GetAdditionalLight(lightIndex,i.positionWS,half4(1,1,1,1)),n);
                    LIGHT_LOOP_END
                #endif
                half side=pow(1-saturate(abs(n.y)),2);
                half3 final=c*(lighting+_AmbientGlow+_SideGlow*side);
                return half4(MixFog(final,i.fog),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection; float3 _LightPosition;
            struct A {float4 positionOS:POSITION;float3 normalOS:NORMAL;};
            float4 ShadowVert(A v):SV_POSITION
            {
                float3 p=TransformObjectToWorld(v.positionOS.xyz);float3 n=TransformObjectToWorldNormal(v.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 dir=normalize(_LightPosition-p);
                #else
                float3 dir=_LightDirection;
                #endif
                float4 h=TransformWorldToHClip(ApplyShadowBias(p,n,dir));
                #if UNITY_REVERSED_Z
                h.z=min(h.z,h.w*UNITY_NEAR_CLIP_VALUE);
                #else
                h.z=max(h.z,h.w*UNITY_NEAR_CLIP_VALUE);
                #endif
                return h;
            }
            half4 ShadowFrag():SV_Target{return 0;}
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            float4 DepthVert(float4 p:POSITION):SV_POSITION{return TransformObjectToHClip(p.xyz);}
            half4 DepthFrag():SV_Target{return 0;}
            ENDHLSL
        }
    }
}
