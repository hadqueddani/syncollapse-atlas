Shader "Signal Harbor/Channel"
{
    Properties
    {
        _Coast ("Near", Color) = (0.05, 0.24, 0.35, 1)
        _Depth ("Deep", Color) = (0.038, 0.117, 0.22, 1)
        _Ripple ("Ripple", Range(0,0.18)) = 0.056
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0
        struct Input { float3 worldPos; };
        half3 _Coast, _Depth;
        half _Ripple;

        void surf(Input i, inout SurfaceOutputStandard surface)
        {
            float t = _Time.y;
            float2 p = i.worldPos.xz;
            float u = sin(dot(p, float2(1.32,3.24)) + t);
            float v = sin(dot(p, float2(-.87,8.09)) - 1.9*t + u*.88);
            float w = sin(dot(p, float2(1.75,17.64)) + 2.7*t + v*.4 + u*.1);
            float foam = smoothstep(1.65,1.98,v+w) * smoothstep(.17,.8,u);
            float depth = saturate(.65 - .025*abs(p.x) - .087*u - .05*v - .025*w);
            surface.Albedo = lerp(_Coast,_Depth,depth) + .16*foam;
            surface.Normal = normalize(float3(_Ripple*(v+.35*w),_Ripple*(u+.18*w),1));
            surface.Smoothness = .73 + .06*u;
            surface.Metallic = .075;
            surface.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
