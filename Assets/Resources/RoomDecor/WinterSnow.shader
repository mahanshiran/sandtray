Shader "Sandplay/WinterSnow"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.color=v.color;
                o.uv=v.uv;
                return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                float d=length(i.uv*2.0-1.0);
                float edge=1.0-smoothstep(.47,1.0,d);
                float3 color=lerp(i.color.rgb,float3(.72,.84,.98),smoothstep(.4,1.0,d)*.34);
                return fixed4(color,i.color.a*edge);
            }
            ENDCG
        }
    }
    Fallback Off
}
