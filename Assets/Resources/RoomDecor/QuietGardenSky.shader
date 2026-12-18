Shader "Sandplay/QuietGardenSky"
{
    Properties
    {
        _HorizonColor ("Horizon", Color) = (.49,.77,.98,1)
        _ZenithColor ("Zenith", Color) = (.11,.43,.85,1)
        _BelowColor ("Below horizon", Color) = (.62,.76,.57,1)
        _CloudTop ("Cloud highlights", Color) = (1,.99,.96,1)
        _CloudBase ("Cloud shadows", Color) = (.67,.81,.94,1)
        _SkyStyle ("Sky style", Float) = 0
        _EarthMap ("Earth surface", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 direction : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.direction = v.vertex.xyz;
                return o;
            }

            float4 _HorizonColor, _ZenithColor, _BelowColor, _CloudTop, _CloudBase;
            float _SkyStyle;
            sampler2D _EarthMap;

            float ellipse(float2 p, float2 c, float2 size)
            {
                return length((p-c)/size)-1.0;
            }

            // Smooth union keeps the hand-shaped cloud lobes rounded at
            // their joins. All cloud shapes are generated, not texture assets.
            float smoothJoin(float a, float b)
            {
                float h = saturate(.5+.5*(b-a)/.12);
                return lerp(b,a,h)-.12*h*(1-h);
            }

            float gardenCloud(float2 p, float variation)
            {
                float d = ellipse(p,float2(-.34,.015),float2(.32,.29));
                d = smoothJoin(d,ellipse(p,float2(-.12,.19+variation*.17),float2(.32,.34+variation*.10)));
                d = smoothJoin(d,ellipse(p,float2(.17,.10+(1.0-variation)*.18),float2(.29,.32)));
                d = smoothJoin(d,ellipse(p,float2(.40,.025),float2(.30,.27)));
                d = smoothJoin(d,ellipse(p,float2(.025,-.11),float2(.54,.20)));
                return max(d,-.30-p.y);
            }

            // Tall, sunlit tropical clouds have billowing towers and a
            // broader, softly shaded base near the sea horizon.
            float tropicalCloud(float2 p, float variation)
            {
                float d = ellipse(p,float2(-.37,-.08),float2(.48,.30));
                d = smoothJoin(d,ellipse(p,float2(.31,-.065),float2(.54,.35)));
                d = smoothJoin(d,ellipse(p,float2(-.26,.20),float2(.36,.46)));
                d = smoothJoin(d,ellipse(p,float2(.06,.38+variation*.24),float2(.34,.62)));
                d = smoothJoin(d,ellipse(p,float2(.37,.24),float2(.32,.42)));
                d = smoothJoin(d,ellipse(p,float2(-.16,.64+variation*.15),float2(.26,.40)));
                d = smoothJoin(d,ellipse(p,float2(.46,.03),float2(.36,.28)));
                d = smoothJoin(d,ellipse(p,float2(.05,-.19),float2(.71,.24)));
                return max(d,-.39-p.y);
            }

            // Dry desert skies have delicate stretched high-altitude wisps.
            float desertWisp(float2 p)
            {
                p.y += .14*sin(p.x*4.1) + .055*sin(p.x*8.3);
                float d = ellipse(p,float2(-.28,.04),float2(.75,.095));
                d = min(d,ellipse(p,float2(.10,-.10),float2(.62,.052)));
                d = min(d,ellipse(p,float2(.38,.14),float2(.48,.052)));
                return d;
            }

            // Long low cloud banks hang in the air below the floating islands.
            float skyBank(float2 p)
            {
                float d = ellipse(p,float2(-.60,-.035),float2(.57,.35));
                d = smoothJoin(d,ellipse(p,float2(-.30,.18),float2(.46,.46)));
                d = smoothJoin(d,ellipse(p,float2(.13,.08),float2(.63,.44)));
                d = smoothJoin(d,ellipse(p,float2(.60,-.03),float2(.57,.34)));
                d = smoothJoin(d,ellipse(p,float2(.04,-.17),float2(1.08,.30)));
                return d;
            }

            float cloudCell(float azimuth, float cells, float offset, out float variation)
            {
                float band=frac(azimuth+offset)*cells;
                variation=frac(sin(floor(band)*23.17+5.3+offset*51.0)*194.19);
                return frac(band)-.5;
            }

            float3 paintCloud(float3 sky, float distance, float height, float opacity, float softness)
            {
                float shape=1.0-smoothstep(-softness,softness,distance);
                float light=smoothstep(-.38,.42,height);
                // A warmer top and cooler underside make the silhouette feel
                // volumetric without a volumetric ray marcher or extra lights.
                float interior=smoothstep(.02,.52,-distance);
                float3 color=lerp(_CloudBase.rgb,_CloudTop.rgb,light*.87+.13);
                color=lerp(color,_CloudTop.rgb,interior*.18);
                return lerp(sky,color,shape*opacity);
            }

            // The Earth is projected onto the sky sphere using NASA's Blue Marble map.
            // Blue Marble data: Reto Stockli (NASA/GSFC), SVS visualization 2915.
            // https://science.nasa.gov/svs/blue-marble-a-seamless-image-mosaic-of-the-earth-wms/
            float3 distantEarth(float3 sky, float3 ray)
            {
                float3 direction=normalize(float3(.48,.005,.875));
                float3 right=normalize(cross(float3(0,1,0),direction));
                float3 up=cross(direction,right);
                float2 disk=float2(dot(ray,right),dot(ray,up))/.080;
                float r2=dot(disk,disk);
                if (dot(ray,direction)<0.0 || r2>1.30) return sky;
                float z=sqrt(saturate(1.0-r2));
                float2 tilted=float2(disk.x*.974-disk.y*.227,disk.x*.227+disk.y*.974);
                float3 normal=normalize(float3(tilted,z));
                float2 uv=float2(atan2(normal.x,normal.z)*.15915494+.54,
                    asin(clamp(normal.y,-1.0,1.0))*.31830989+.5);
                float3 planet=tex2D(_EarthMap,uv).rgb;
                float light=.66+.34*saturate(dot(float3(disk,z),normalize(float3(-.4,.45,.8))));
                planet=pow(saturate(planet),.77);
                float ocean=saturate((planet.b-max(planet.r,planet.g))*9.0)*
                    (1.0-smoothstep(.28,.45,max(planet.r,planet.g)));
                planet=lerp(planet,float3(.11,.31,.64),ocean*.63)*light;
                planet=lerp(planet,float3(.54,.81,1.0),pow(1.0-z,3.0)*.65);
                float glow=(1.0-smoothstep(1.01,1.30,r2))*.30;
                sky=lerp(sky,float3(.68,.86,1.0),glow);
                return lerp(sky,planet,1.0-smoothstep(.98,1.01,r2));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir=normalize(i.direction);
                float y=dir.y;
                float azimuth=frac(atan2(dir.x,dir.z)*.15915494+.5);
                float exponent = _SkyStyle == 1.0 ? .65 : .46;
                float3 sky=lerp(_HorizonColor.rgb,_ZenithColor.rgb,pow(saturate(y),exponent));
                sky=lerp(sky,_BelowColor.rgb,saturate(-y*(_SkyStyle==3.0?1.9:3.4)));
                float v,x;
                float maskAbove=smoothstep(.005,.035,y);

                if (_SkyStyle < .5)
                {
                    x=cloudCell(azimuth,10.0,.028,v);
                    float2 p=float2(x*(3.4+v*.95),(y-(.055+v*.12))*11.5);
                    sky=paintCloud(sky,gardenCloud(p,v),p.y,maskAbove*step(.12,v),.033);
                    x=cloudCell(azimuth,6.0,.097,v);
                    float2 high=float2(x*(4.0+v*1.3),(y-(.23+v*.20))*13.0);
                    sky=paintCloud(sky,gardenCloud(high,v),high.y,maskAbove*step(.42,v),.038);
                }
                else if (_SkyStyle < 1.5)
                {
                    x=cloudCell(azimuth,5.0,.19,v);
                    float2 p=float2(x*(2.4+v*.8),(y-(.14+v*.19))*13.0);
                    sky=paintCloud(sky,desertWisp(p),p.y,maskAbove*step(.32,v)*.72,.065);
                    // Warm sun glow, with no lens flare or distracting movement.
                    float sunlight=saturate(dot(dir,normalize(float3(.30,.048,.95))));
                    float halo=pow(sunlight,92.0)*.36;
                    float disc=smoothstep(.99940,.99968,sunlight);
                    sky=lerp(sky,float3(1.0,.85,.61),halo);
                    sky=lerp(sky,float3(1.0,.98,.79),disc);
                }
                else if (_SkyStyle < 2.5)
                {
                    x=cloudCell(azimuth,8.0,.062,v);
                    float2 p=float2(x*(3.5+v*.65),(y-(.072+v*.11))*(6.4+v*1.7));
                    sky=paintCloud(sky,tropicalCloud(p,v),p.y,maskAbove*step(.10,v),.040);
                    x=cloudCell(azimuth,5.0,.235,v);
                    float2 high=float2(x*3.5,(y-(.31+v*.24))*8.2);
                    sky=paintCloud(sky,tropicalCloud(high,v),high.y,maskAbove*step(.48,v)*.90,.045);
                }
                else if (_SkyStyle < 3.5)
                {
                    sky=distantEarth(sky,dir);
                    x=cloudCell(azimuth,8.0,.115,v);
                    float2 p=float2(x*3.0,(y-(.08+v*.22))*12.0);
                    sky=paintCloud(sky,skyBank(p),p.y,maskAbove*.75,.095);
                    // A broad, peach-lavender sea of clouds beneath the islands.
                    x=cloudCell(azimuth,6.0,.18,v);
                    float2 low=float2(x*2.45,(y+(.16+v*.12))*6.9);
                    sky=paintCloud(sky,skyBank(low),low.y,.63*(1.0-smoothstep(-.055,.025,y)),.095);
                    x=cloudCell(azimuth,4.0,.34,v);
                    float2 far=float2(x*2.50,(y+.42+v*.15)*5.9);
                    sky=paintCloud(sky,skyBank(far),far.y,.38,.13);
                }
                else
                {
                    // Soft, layered winter cloud banks give a calm overcast sky.
                    x=cloudCell(azimuth,5.0,.12,v);
                    float2 low=float2(x*2.65,(y-(.05+v*.14))*6.0);
                    sky=paintCloud(sky,skyBank(low),low.y,maskAbove*.79,.15);
                    x=cloudCell(azimuth,4.0,.38,v);
                    float2 high=float2(x*2.7,(y-(.30+v*.25))*4.5);
                    sky=paintCloud(sky,skyBank(high),high.y,maskAbove*.68,.18);
                }
                return fixed4(sky,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
