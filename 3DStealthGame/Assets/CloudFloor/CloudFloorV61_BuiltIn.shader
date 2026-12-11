Shader "CORE CARRY/Cloud Floor V6.1 (Built-in)"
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
        _Smoothness ("Smoothness", Range(0,1)) = 0.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard fullforwardshadows addshadow
        fixed4 _SolidColor, _White, _Blue, _Pink, _Lilac;
        half _UseCellColors, _UseSolidColor, _TileSize, _ColorScale, _ColorStrength, _AmbientGlow, _SideGlow, _Smoothness;
        struct Input { float3 worldPos; float3 worldNormal; fixed4 color:COLOR; };
        fixed3 cloudColor(float2 p)
        {
            float u=p.x+.28*sin(1.7*p.y+.5*p.x);
            float v=p.y+.24*sin(1.3*p.x-.6*p.y);
            float b=pow(.5+.5*sin(1.38*u+.77*v+.7),3);
            float k=pow(.5+.5*sin(-.93*u+1.24*v+2.6),3);
            float l=pow(.5+.5*sin(1.04*u-1.19*v+4.2),3);
            float w=.16+.28*pow(.5+.5*sin(.91*u+.88*v+1.7),2);
            return lerp(_White.rgb, (w*_White.rgb+b*_Blue.rgb+k*_Pink.rgb+l*_Lilac.rgb)/(w+b+k+l),_ColorStrength);
        }
        void surf(Input IN,inout SurfaceOutputStandard o)
        {
            fixed3 col=cloudColor(IN.worldPos.xz*_ColorScale/max(_TileSize,.001));
            col=lerp(col,_SolidColor.rgb,saturate(_UseSolidColor));
            col=lerp(col,IN.color.rgb,saturate(_UseCellColors));
            half side=pow(1-saturate(abs(normalize(IN.worldNormal).y)),2);
            o.Albedo=col; o.Metallic=0; o.Smoothness=_Smoothness;
            o.Emission=col*(_AmbientGlow+_SideGlow*side); o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
