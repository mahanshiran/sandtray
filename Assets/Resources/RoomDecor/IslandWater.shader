Shader "Sandplay/IslandWater"
{
    Properties
    {
        _ShoreRadius ("Shore radius", Float) = 24
        _IslandScale ("Island scale", Float) = 19
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; };
            float _ShoreRadius, _IslandScale;
            float4 _DistantShores[4];
            v2f vert(appdata v)
            {
                v2f o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                float2 p=i.world.xz;
                float scale=max(1,_IslandScale);
                float angle=atan2(p.y,p.x);
                float coast=_ShoreRadius+sin(angle*7.0)*scale*.025;
                float dist=length(p)-coast;
                // Each distant island has its own shallow coastal water and
                // breaking waves, measured from its elliptical shore.
                [unroll] for (int island=0;island<4;island++)
                {
                    float4 shore=_DistantShores[island];
                    float2 local=(p-shore.xy)/max(shore.zw,1.0);
                    float distanceFromShore=(length(local)-1.0)*min(shore.z,shore.w);
                    dist=min(dist,distanceFromShore);
                }
                float3 shallow=float3(.22,.82,.76);
                float3 sea=float3(.045,.49,.70);
                float3 deep=float3(.033,.28,.52);
                float3 color=lerp(shallow,sea,smoothstep(0,scale*.48,dist));
                color=lerp(color,deep,smoothstep(scale*.55,scale*2.3,dist));

                // Slow, layered wind ripples add visible surface texture even
                // when looking at the ocean from a wide camera angle.
                float slow=_Time.y*.40;
                float waveA=sin(p.y*.96+p.x*.27+sin(p.x*.17+p.y*.09)*2.1
                    +sin(p.x*.51-p.y*.12)*.55+slow);
                float waveB=sin(p.y*.47-p.x*.43+sin(p.x*.21+p.y*.14)*1.8-slow*.68);
                float ripple=waveA*.67+waveB*.33;
                color+=ripple*.019;
                float wind=smoothstep(-.3,.75,sin(p.x*.65+p.y*.21
                    +sin(p.y*.22-p.x*.14)*2.6));
                float glint=smoothstep(.8,.99,waveA)*wind*.10;
                color=lerp(color,float3(.70,.89,.94),glint);
                float breakUp=.5+.5*sin(p.x*.73+p.y*.51+slow);
                float foam=1.0-smoothstep(.04,.26,abs(dist-(.30+waveA*.18)));
                float second=1.0-smoothstep(.025,.20,abs(dist-(1.05+waveB*.28)));
                color=lerp(color,float3(.91,.98,.94),saturate(foam*(.40+.31*breakUp)+second*.18*breakUp));
                float haze=smoothstep(scale*5.0,scale*23.0,length(p));
                color=lerp(color,float3(.31,.62,.76),haze*.65);
                return fixed4(color,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
