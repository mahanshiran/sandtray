using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Transform CreateOutdoorRoot()
        {
            _therapyRoom = new GameObject("TherapyRoom");
            _therapyRoom.transform.SetParent(_sandboxRoot.transform, false);
            return _therapyRoom.transform;
        }

        private void OutdoorSun(Transform parent, string name, Color color, float intensity, float pitch, float yaw)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.renderMode = LightRenderMode.ForcePixel;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = .54f;
            light.shadowBias = .05f;
            light.shadowNormalBias = .15f;
        }

        // A regular disc is the actual walkable floor of an island. Its
        // surrounding coastline/rock is decorative geometry outside the boundary.
        private GameObject IslandDisc(Transform parent, string name, Vector3 center, float radius,
            Material material, bool walkable = false)
        {
            const int sides = 48;
            var builder = new GardenMeshBuilder();
            var ring = RockRing(radius, 0f, sides, 0, 0f);
            for (int i = 0; i < sides; i++)
                builder.Facet(Vector3.zero, ring[(i + 1) % sides], ring[i]);
            var mesh = TrackGardenMesh(builder, name);
            var disc = GardenMeshObject(parent, name, mesh, material);
            disc.transform.localPosition = center;
            if (walkable) disc.AddComponent<MeshCollider>().sharedMesh = mesh;
            return disc;
        }

        // Rings share angular coordinates, making compact, continuous
        // faceted landforms with no imported terrain or rock assets.
        private static Vector3[] RockRing(float radius, float y, int sides, int seed, float roughness)
        {
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = i * Mathf.PI * 2f / sides;
                float noise = Mathf.Sin(i * 2.39f + seed) * .62f + Mathf.Cos(i * 1.7f + seed * .41f) * .38f;
                float r = radius * (1f + noise * roughness);
                ring[i] = new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
            }
            return ring;
        }

        private void RingSurface(Transform parent, string name, Vector3 center,
            Vector3[] upper, Vector3[] lower, Material material)
        {
            var builder = new GardenMeshBuilder();
            for (int i = 0; i < upper.Length; i++)
            {
                int next = (i + 1) % upper.Length;
                builder.Facet(upper[i], upper[next], lower[i]);
                builder.Facet(upper[next], lower[next], lower[i]);
            }
            var part = GardenMeshObject(parent, name, TrackGardenMesh(builder, name), material);
            part.transform.localPosition = center;
        }

        private void RockStack(Transform parent, string name, Vector3 basePosition, float radius,
            float height, Material[] stone, bool mesa = false)
        {
            const int sides = 9;
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = basePosition;
            float[] radii = mesa ? new[]{1f,.92f,.88f,.82f,.73f,.69f}
                : new[]{1f,.86f,.73f,.58f,.29f,.035f};
            float[] elevations = { 0f, .25f, .48f, .73f, .90f, 1f };
            int seed=Mathf.RoundToInt(basePosition.x*11f+basePosition.z*17f);
            Vector3 lean=new Vector3(Mathf.Sin(seed*.37f),0,Mathf.Cos(seed*.23f))*radius*.23f;
            var lower = RockRing(radius, 0, sides, seed, .18f);
            for (int i = 1; i < radii.Length; i++)
            {
                var upper = RockRing(radii[i] * radius, elevations[i] * height, sides, seed + i * 3, .19f);
                for (int j=0;j<upper.Length;j++) upper[j]+=lean*elevations[i];
                RingSurface(root, "Rock stratum", Vector3.zero, upper, lower,
                    stone[(i - 1) % stone.Length]);
                lower = upper;
            }
            if (mesa)
            {
                var cap = new GardenMeshBuilder();
                for (int i=0;i<lower.Length;i++)
                    cap.Facet(Vector3.up*height+lean,lower[(i+1)%lower.Length],lower[i]);
                GardenMeshObject(root,"Flat mesa top",TrackGardenMesh(cap,"Mesa cap"),stone[stone.Length-1]);
            }
        }

        private static Vector3 OutdoorPosition(float angle, float radius, float height)
        {
            angle *= Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(angle)*radius,height,Mathf.Sin(angle)*radius);
        }

        private Mesh[] CreateDesertCactus(int seed, int arms)
        {
            var cactus = new GardenMeshBuilder();
            var random = new System.Random(seed);
            var trunkEnd = new Vector3(GardenRandom(random,-.07f,.07f),.91f,GardenRandom(random,-.04f,.04f));
            cactus.Branch(Vector3.zero,trunkEnd,.087f,.068f);
            cactus.Lobe(trunkEnd,new Vector3(.073f,.085f,.073f),Quaternion.identity,10);
            for (int i = 0; i < arms; i++)
            {
                float angle = (i * 137f + GardenRandom(random,-18f,18f))*Mathf.Deg2Rad;
                Vector3 direction = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                float baseHeight=GardenRandom(random,.25f,.57f);
                float reach=GardenRandom(random,.16f,.30f);
                var start=Vector3.Lerp(Vector3.zero,trunkEnd,baseHeight/.91f);
                var joint=start+direction*reach*.7f+Vector3.up*.05f;
                var elbow=start+direction*reach+Vector3.up*.12f;
                var end=elbow+Vector3.up*GardenRandom(random,.14f,.30f);
                cactus.Branch(start,joint,.055f,.044f);
                cactus.Branch(joint,elbow,.044f,.042f);
                cactus.Branch(elbow,end,.042f,.035f);
                cactus.Lobe(end,new Vector3(.039f,.05f,.039f),Quaternion.identity,seed+i);
            }
            return new[] { TrackGardenMesh(cactus,"Saguaro cactus") };
        }

        private Mesh[] CreateAgave()
        {
            var builder = new GardenMeshBuilder();
            for (int i = 0; i < 10; i++)
            {
                float angle = i * Mathf.PI * 2f / 10f;
                Vector3 dir = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                Vector3 cross = new Vector3(-dir.z,0,dir.x);
                Vector3 mid = dir*.28f + Vector3.up*.21f;
                Vector3 tip = dir*.49f + Vector3.up*(.39f + (i%3)*.065f);
                Vector3 left = mid+cross*.105f, right = mid-cross*.105f;
                Vector3 ridge = mid+Vector3.up*.055f;
                builder.Facet(Vector3.zero,left,ridge);
                builder.Facet(Vector3.zero,ridge,right);
                builder.Facet(left,tip,ridge);
                builder.Facet(ridge,tip,right);
                builder.Facet(Vector3.zero,ridge,left);
                builder.Facet(Vector3.zero,right,ridge);
                builder.Facet(left,ridge,tip);
                builder.Facet(ridge,right,tip);
            }
            return new[] { TrackGardenMesh(builder,"Agave rosette") };
        }

        private void BuildDesertDunes(Transform parent, float span, float floorY, Material near, Material far)
        {
            const int cells = 45;
            float extent = span * 1.65f;
            var dunes = new GardenMeshBuilder();
            var distant = new GardenMeshBuilder();
            Vector3 Point(int x,int z)
            {
                float px = Mathf.Lerp(-extent,extent,x/(float)cells);
                float pz = Mathf.Lerp(-extent,extent,z/(float)cells);
                float edge = Mathf.Max(Mathf.Abs(px),Mathf.Abs(pz))/span;
                float rise = Mathf.SmoothStep(0,1,Mathf.Clamp01((edge-.50f)/.30f));
                float ripple = Mathf.Sin(px/span*12f + Mathf.Sin(pz/span*3.6f)*1.9f)*.5f+.5f;
                float swell = Mathf.PerlinNoise(px/span*2f+5.2f,pz/span*2f+7.1f);
                return new Vector3(px,floorY+span*rise*(.024f+.095f*ripple*swell),pz);
            }
            for (int z=0;z<cells;z++)
            for (int x=0;x<cells;x++)
            {
                var a=Point(x,z);var b=Point(x+1,z);var c=Point(x,z+1);var d=Point(x+1,z+1);
                var mid=(a+d)*.5f;
                var builder = Mathf.Max(Mathf.Abs(mid.x),Mathf.Abs(mid.z))>span?distant:dunes;
                builder.Facet(a,c,b);builder.Facet(b,c,d);
            }
            GardenMeshObject(parent,"Golden dunes",TrackGardenMesh(dunes,"Near dunes"),near);
            GardenMeshObject(parent,"Distant dunes",TrackGardenMesh(distant,"Far dunes"),far);
        }

        private void BuildDesert()
        {
            var root = CreateOutdoorRoot();
            float board = Mathf.Max(_config.SandboxWidth,_config.SandboxDepth);
            float span = Mathf.Max(80f,board*8f)*1.2f;
            float floorY=SandboxFrame.FloorYForEnvironment(_config.Environment);
            float clear = Mathf.Max(9f,board*.75f);
            var sand = GardenMaterial("Desert sand",new Color(.89f,.70f,.43f));
            var far = GardenMaterial("Sunlit distant sand",new Color(.91f,.74f,.52f));
            var limestone = GardenMaterial("Pale sandstone",new Color(1f,.84f,.66f),
                GardenGroundTexture(true), new Vector2(3f,3f));
            var ochre = GardenMaterial("Sandstone ochre",new Color(.76f,.45f,.28f));
            var red = GardenMaterial("Red canyon rock",new Color(.65f,.34f,.25f));
            var gold = GardenMaterial("Copper sandstone",new Color(.88f,.58f,.34f));
            var cactusGreen = GardenMaterial("Cactus green",new Color(.25f,.53f,.35f));
            var agaveGreen = GardenMaterial("Agave",new Color(.37f,.58f,.49f));
            var cacti = new[]{CreateDesertCactus(31,0),CreateDesertCactus(72,1),CreateDesertCactus(18,2),CreateDesertCactus(93,3)};
            var agave = CreateAgave();
            var rock = CreateGardenRock();

            GardenPrimitive(root,PrimitiveType.Cube,"Floor",new Vector3(0,floorY-.075f,0),
                new Vector3(span,.15f,span),sand,true).GetComponent<Renderer>().enabled=false;
            BuildDesertDunes(root,span,floorY,sand,far);
            // A pale stone platform gives the tray a quiet, shaded-looking base.
            GardenPrimitive(root,PrimitiveType.Cube,"Sandstone platform",new Vector3(0,floorY-.024f,0),
                new Vector3(_config.SandboxWidth+4.4f,.06f,_config.SandboxDepth+4.4f),limestone);

            var random = new System.Random(582);
            float platformRadius = new Vector2(_config.SandboxWidth+4.4f,_config.SandboxDepth+4.4f).magnitude*.5f;
            float inner = Mathf.Max(clear,platformRadius)+1.6f;
            float plantScale = Mathf.Max(1f,board/14f);

            // Small stands of saguaros separate stretches of bare sand.
            var cactusSites = new (float angle, float distance, float height, int variant)[]
            {
                (48,.08f,6.3f,3), (65,.10f,2.1f,0), (55,.25f,3.9f,2),
                (130,.44f,4.7f,1), (142,.57f,2.5f,0),
                (198,.14f,5.2f,2), (216,.20f,3.2f,1), (205,.34f,1.6f,0),
                (270,.04f,4.1f,2), (315,.30f,6.1f,3),
                (326,.35f,3.6f,1), (311,.46f,2.0f,0),
            };
            foreach (var site in cactusSites)
            {
                float r=Mathf.Lerp(inner,span*.43f,site.distance);
                var position=OutdoorPosition(site.angle,r,floorY);
                PlaceGardenVegetation(root,"Saguaro",position,site.height*plantScale,
                    GardenRandom(random,0,360),cacti[site.variant],ochre,cactusGreen);
            }

            // Agaves and loose stones occur in their own irregular patches.
            foreach (float angle in new[]{24f,78f,157f,212f,288f,338f})
            {
                float r=Mathf.Lerp(inner,span*.31f,GardenRandom(random,.02f,.78f));
                int count=random.Next(2,5);
                for (int i=0;i<count;i++)
                {
                    var position=OutdoorPosition(angle+GardenRandom(random,-8f,8f),
                        r+GardenRandom(random,0f,3.8f)*plantScale,floorY);
                    PlaceGardenVegetation(root,"Desert agave",position,
                        GardenRandom(random,.35f,1.65f)*plantScale,GardenRandom(random,0,360),
                        agave,ochre,agaveGreen);
                }
                var boulder=GardenMeshObject(root,"Sandstone boulder",rock,ochre);
                boulder.transform.localPosition=OutdoorPosition(angle+7f,r,floorY);
                float size=GardenRandom(random,.65f,2.8f)*plantScale;
                boulder.transform.localScale=new Vector3(size,size*GardenRandom(random,.45f,.85f),size*.78f);
                boulder.transform.localRotation=Quaternion.Euler(0,GardenRandom(random,0,360),0);
            }

            // Broad mesas, narrow spires and low rocky outcrops form several
            // uneven groups, leaving natural gaps in the desert skyline.
            var formations = new (float angle, float distance, float width, float height, bool mesa)[]
            {
                (19,.43f,.094f,.100f,true), (36,.46f,.028f,.17f,false), (46,.42f,.038f,.060f,false),
                (112,.46f,.046f,.21f,false),
                (151,.42f,.091f,.12f,true), (170,.45f,.031f,.16f,false),
                (224,.41f,.055f,.070f,true), (251,.38f,.026f,.12f,false),
                (310,.45f,.039f,.19f,false), (326,.48f,.075f,.09f,true),
            };
            foreach (var site in formations)
            {
                float rockRadius=span*site.width;
                float r=Mathf.Max(span*site.distance,inner+rockRadius*1.4f+4f);
                var position=OutdoorPosition(site.angle,r,floorY-.05f);
                RockStack(root,site.mesa?"Canyon mesa":"Canyon spire",position,rockRadius,
                    span*site.height,new[]{red,ochre,gold,ochre,gold},site.mesa);
                int count=random.Next(1,4);
                for (int i=0;i<count;i++)
                {
                    var offset=OutdoorPosition(GardenRandom(random,0,360),
                        rockRadius*GardenRandom(random,1.05f,1.48f),0);
                    var boulder=GardenMeshObject(root,"Weathered canyon boulder",rock,i%2==0?ochre:red);
                    boulder.transform.localPosition=position+offset;
                    float size=rockRadius*GardenRandom(random,.18f,.55f);
                    boulder.transform.localScale=new Vector3(size*1.15f,size*GardenRandom(random,.4f,.85f),size*.85f);
                    boulder.transform.localRotation=Quaternion.Euler(0,GardenRandom(random,0,360),0);
                }
            }
            OutdoorSun(root,"DesertSun",new Color(1f,.91f,.75f),1.05f,48f,135f);
            ApplyOutdoorLighting(BoardEnvironment.Desert);
        }

        private Mesh[] CreateIslandPalm(int seed, float lean, float spread, int fronds)
        {
            var trunk = new GardenMeshBuilder();
            var leaves = new GardenMeshBuilder();
            var random = new System.Random(seed);
            Vector3 a=Vector3.zero,b=new(lean*.18f,.36f,.01f),c=new(lean*.63f,.67f,.025f),
                crown=new(lean,.88f,.045f);
            trunk.Branch(a,b,.052f,.041f);trunk.Branch(b,c,.041f,.033f);trunk.Branch(c,crown,.033f,.026f);
            for(int frond=0;frond<fronds;frond++)
            {
                float angle=frond*Mathf.PI*2f/fronds+GardenRandom(random,-.20f,.20f);
                Vector3 dir=new(Mathf.Cos(angle),0,Mathf.Sin(angle));
                Vector3 side=new(-dir.z,0,dir.x);
                float length=GardenRandom(random,.32f,.48f)*spread;
                Vector3[] spine={crown,crown+dir*length*.25f+Vector3.up*.086f,
                    crown+dir*length*.56f+Vector3.up*.055f,crown+dir*length*.83f-Vector3.up*.06f,
                    crown+dir*length-Vector3.up*GardenRandom(random,.13f,.24f)};
                float[] width={.009f,.054f,.077f,.053f,.004f};
                for(int i=0;i<spine.Length-1;i++)
                {
                    for(int half=-1;half<=1;half+=2)
                    {
                        Vector3 edgeA=spine[i]+side*(half*width[i])-Vector3.up*.024f;
                        Vector3 edgeB=spine[i+1]+side*(half*width[i+1])-Vector3.up*.025f;
                        leaves.Facet(spine[i],edgeA,spine[i+1]);leaves.Facet(edgeA,edgeB,spine[i+1]);
                        leaves.Facet(spine[i],spine[i+1],edgeA);leaves.Facet(edgeA,spine[i+1],edgeB);
                    }
                }
                trunk.Lobe(crown+dir*.035f-Vector3.up*.035f,new Vector3(.043f,.055f,.043f),Quaternion.identity,frond,false);
            }
            return new[]{TrackGardenMesh(trunk,"Curved palm trunk"),TrackGardenMesh(leaves,"Palm fronds")};
        }

        private void BuildDistantTropicalIsland(Transform parent, Vector3 center, float radius, float height,
            float lengthRatio, int seed, Material sand, Material grass, Material highGrass)
        {
            var island = new GameObject("Distant tropical island").transform;
            island.SetParent(parent,false);
            island.localPosition = center;
            island.localScale = new Vector3(lengthRatio,1f,1f);

            // The shore crosses sea level and continues below it, so the
            // land meets the surrounding water without an exposed rock base.
            const int sides = 24;
            var lower = RockRing(radius*1.09f,-.5f,sides,seed,.025f);
            var shore = RockRing(radius,0f,sides,seed,.025f);
            var beach = RockRing(radius*.85f,.60f,sides,seed+2,.055f);
            var hill = RockRing(radius*.68f,height*.28f,sides,seed+3,.09f);
            var crest = RockRing(radius*.37f,height*.73f,sides,seed+7,.16f);
            RingSurface(island,"Submerged coast",Vector3.zero,shore,lower,sand);
            RingSurface(island,"Sandy shoreline",Vector3.zero,beach,shore,sand);
            RingSurface(island,"Coastal hills",Vector3.zero,hill,beach,grass);
            RingSurface(island,"Upper hills",Vector3.zero,crest,hill,highGrass);
            var cap = new GardenMeshBuilder();
            var peak = new Vector3(radius*.17f,height,-radius*.14f);
            for(int i=0;i<crest.Length;i++)
                cap.Facet(peak,crest[(i+1)%crest.Length],crest[i]);
            GardenMeshObject(island,"Island ridge",TrackGardenMesh(cap,"Island ridge"),highGrass);
        }

        private void BuildHawaiianIsland()
        {
            var root=CreateOutdoorRoot();
            float board=Mathf.Max(_config.SandboxWidth,_config.SandboxDepth);
            float diagonal=new Vector2(_config.SandboxWidth,_config.SandboxDepth).magnitude;
            float radius=Mathf.Max(19f,diagonal*.5f+10f);
            float floorY=SandboxFrame.FloorYForEnvironment(_config.Environment);
            Vector3 center=new(0,floorY,0);
            var beach=GardenMaterial("Coral beach",new Color(.92f,.81f,.59f));
            var coast=GardenMaterial("Wet beach",new Color(.87f,.71f,.46f));
            var grass=GardenMaterial("Tropical grass",new Color(.42f,.65f,.32f));
            var highGrass=GardenMaterial("Distant island foliage",new Color(.35f,.56f,.31f));
            var basalt=GardenMaterial("Volcanic rock",new Color(.32f,.34f,.33f));
            var teak=GardenMaterial("Island boardwalk",new Color(.68f,.48f,.29f));
            var palmTrunk=GardenMaterial("Palm bark",new Color(.53f,.37f,.23f));
            var palmLeaf=GardenMaterial("Palm green",new Color(.25f,.66f,.36f));
            var flowerStem=GardenMaterial("Tropical foliage",new Color(.23f,.61f,.32f));
            var flowersColors=new[]{
                GardenMaterial("Island hibiscus",new Color(.96f,.40f,.55f)),
                GardenMaterial("Island plumeria",new Color(1f,.94f,.77f)),
                GardenMaterial("Island golden blossom",new Color(1f,.78f,.30f))
            };
            var flowerGold=GardenMaterial("Flower center",new Color(1f,.80f,.27f));
            var palms=new[]{
                CreateIslandPalm(21,.08f,1.0f,9),
                CreateIslandPalm(32,.24f,.91f,8),
                CreateIslandPalm(55,-.15f,1.09f,10)
            };
            var flowers=CreateGardenWildflowers();
            var shrubs=new[]{CreateGardenShrub()};
            var agave=CreateAgave();
            var rock=CreateGardenRock();

            IslandDisc(root,"Floor",center,radius,beach,true);
            const int sides=48;
            var shoreTop=RockRing(radius,0,sides,0,0f);
            var shoreBottom=RockRing(radius+5f,-.88f,sides,11,.045f);
            RingSurface(root,"Sloping beach",center,shoreTop,shoreBottom,coast);

            // The water uses an opaque color/ripple shader instead of real-time
            // reflections. All of the sea is visible under a low mobile budget.
            var waterShader=Resources.Load<Shader>("RoomDecor/IslandWater");
            var water=waterShader!=null?new Material(waterShader):GardenMaterial("Ocean fallback",new Color(.18f,.65f,.81f));
            if(waterShader!=null)
            {
                _gardenMaterials.Add(water);
                water.SetFloat("_ShoreRadius",radius+4.2f);
                water.SetFloat("_IslandScale",radius);
            }
            const float waterThickness = .07f;
            float seaLevel = floorY-.78f+waterThickness*.5f;
            GardenPrimitive(root,PrimitiveType.Cube,"Pacific ocean",new Vector3(0,seaLevel-waterThickness*.5f,0),
                new Vector3(radius*70f,waterThickness,radius*70f),water);
            // A central timber platform and grassy palm patches keep the beach open.
            float platformW=_config.SandboxWidth+4.5f,platformD=_config.SandboxDepth+4.5f;
            for(int i=0;i<12;i++)
                GardenPrimitive(root,PrimitiveType.Cube,"Deck plank",new Vector3(0,floorY+.025f,
                    -platformD*.5f+(i+.5f)*platformD/12f),new Vector3(platformW,.065f,platformD/12f*.97f),teak);
            var random=new System.Random(784);
            float plantScale=Mathf.Max(1f,board/14f);
            float inner=new Vector2(platformW,platformD).magnitude*.5f+1.0f;
            float outer=radius-1.7f;
            Vector3 Site(float angle,float distance) =>
                OutdoorPosition(angle,Mathf.Lerp(inner,outer,distance),floorY);

            // Three small groves and a solitary palm leave broad open beach.
            var palmSites=new (float angle,float distance,float height,int variant)[]
            {
                (127,.78f,9.6f,1), (148,.30f,5.5f,0), (169,.86f,3.8f,2),
                (29,.52f,7.0f,2),
                (-32,.75f,9.1f,0), (-55,.37f,5.0f,1),
                (-135,.65f,7.8f,1), (-113,.33f,4.2f,2),
            };
            foreach (var site in palmSites)
                PlaceGardenVegetation(root,"Coconut palm",Site(site.angle,site.distance),site.height*plantScale,
                    GardenRandom(random,0,360),palms[site.variant],palmTrunk,palmLeaf);

            // Planting beds follow the groves rather than repeating under each trunk.
            var groves=new (float angle,float distance,float size)[]
            {
                (145,.59f,5.7f), (-43,.57f,4.6f), (-125,.50f,4.3f),
            };
            foreach (var grove in groves)
            {
                var position=Site(grove.angle,grove.distance);
                for (int i=0;i<3;i++)
                {
                    var patch=GardenMeshObject(root,"Tropical grass patch",rock,grass);
                    patch.transform.localPosition=position+OutdoorPosition(GardenRandom(random,0,360),
                        GardenRandom(random,.2f,1.3f)*plantScale,-.05f);
                    float size=grove.size*GardenRandom(random,.52f,.79f)*plantScale;
                    patch.transform.localScale=new Vector3(size,.19f,size*GardenRandom(random,.65f,1.05f));
                    patch.transform.localRotation=Quaternion.Euler(0,GardenRandom(random,0,360),0);
                }
                for (int i=0;i<4;i++)
                {
                    var spot=Site(grove.angle+GardenRandom(random,-12f,12f),
                        Mathf.Clamp01(grove.distance+GardenRandom(random,-.24f,.24f)));
                    if(i%2==0)
                        PlaceGardenVegetation(root,"Coastal shrub",spot,GardenRandom(random,.7f,1.8f)*plantScale,
                            GardenRandom(random,0,360),shrubs,palmTrunk,flowerStem);
                    else
                        PlaceGardenVegetation(root,"Tropical rosette",spot,GardenRandom(random,.6f,1.3f)*plantScale,
                            GardenRandom(random,0,360),agave,palmTrunk,palmLeaf);
                    PlaceGardenFlowerPatch(root,spot+OutdoorPosition(GardenRandom(random,0,360),.6f*plantScale,.05f),
                        GardenRandom(random,.7f,1.4f)*plantScale,GardenRandom(random,0,360),
                        flowers,flowerStem,flowersColors[random.Next(flowersColors.Length)],flowerGold);
                }
            }
            // Volcanic stones collect near a few shoreline points, independent of the palms.
            foreach(float angle in new[]{3f,77f,185f,249f,302f})
            {
                float r=GardenRandom(random,.59f,.97f);
                int count=random.Next(1,4);
                for (int i=0;i<count;i++)
                {
                    var boulder=GardenMeshObject(root,"Basalt rock",rock,basalt);
                    boulder.transform.localPosition=Site(angle+GardenRandom(random,-7f,7f),
                        Mathf.Clamp01(r+GardenRandom(random,-.14f,.13f)));
                    float size=GardenRandom(random,.55f,2.3f)*plantScale;
                    boulder.transform.localScale=new Vector3(size,size*GardenRandom(random,.38f,.80f),size*.85f);
                    boulder.transform.localRotation=Quaternion.Euler(0,GardenRandom(random,0,360),0);
                }
            }
            var distantIslands=new (float angle,float distance,float width,float height,float elongation)[]
            {
                (17,3.7f,.67f,.23f,1.25f), (104,3.0f,.39f,.16f,1.10f),
                (128,3.9f,.73f,.32f,1.20f), (265,3.4f,.47f,.13f,1.35f),
            };
            var shores = new Vector4[distantIslands.Length];
            for (int i=0;i<distantIslands.Length;i++)
            {
                var island = distantIslands[i];
                var location=OutdoorPosition(island.angle,radius*island.distance,seaLevel);
                float shoreRadius=radius*island.width;
                BuildDistantTropicalIsland(root,location,shoreRadius,radius*island.height,
                    island.elongation,71+i*23,coast,grass,highGrass);
                shores[i]=new Vector4(location.x,location.z,shoreRadius*island.elongation,shoreRadius);
            }
            if (waterShader!=null) water.SetVectorArray("_DistantShores",shores);
            OutdoorSun(root,"IslandSun",new Color(1f,.97f,.86f),1.13f,55f,145f);
            ApplyOutdoorLighting(BoardEnvironment.HawaiianIsland);
        }

        private Mesh[] CreateSkyFir()
        {
            var trunk=new GardenMeshBuilder();
            var foliage=new GardenMeshBuilder();
            trunk.Branch(Vector3.zero,new Vector3(0,.87f,0),.045f,.018f);
            const int sides=7;
            for(int tier=0;tier<3;tier++)
            {
                float y=.19f+tier*.22f;
                var ring=RockRing(.27f-tier*.055f,y,sides,4+tier,.07f);
                var peak=new Vector3(0,y+.43f,0);
                for(int i=0;i<sides;i++)
                {
                    int next=(i+1)%sides;
                    foliage.Facet(ring[i],peak,ring[next]);
                    foliage.Facet(Vector3.up*y,ring[i],ring[next]);
                }
            }
            return new[]{TrackGardenMesh(trunk,"Fir trunk"),TrackGardenMesh(foliage,"Fir foliage")};
        }

        private void FloatingLandform(Transform root,Vector3 center,float radius,Material top,Material[] rocks,
            bool main)
        {
            // The upper face is flat; a pink rock shell widens slightly below
            // it and then tapers to a faceted point, suspended in the sky.
            int sides=48;
            float topRadius=main?radius+3.4f:radius;
            var upper=RockRing(radius,0,sides,0,0);
            var rim=RockRing(topRadius,0,sides,21,.07f);
            if(main) RingSurface(root,"Island rim",center,upper,rim,top);
            else IslandDisc(root,"Floating rock top",center,radius,top);
            var shoulder=RockRing(topRadius*1.04f,-topRadius*.18f,sides,12,.11f);
            var middle=RockRing(topRadius*.66f,-topRadius*.52f,sides,6,.15f);
            var tip=RockRing(topRadius*.13f,-topRadius*.94f,sides,39,.22f);
            var point=RockRing(topRadius*.014f,-topRadius*1.07f,sides,17,.15f);
            RingSurface(root,"Rock shoulder",center,rim,shoulder,rocks[0]);
            RingSurface(root,"Rock facets",center,shoulder,middle,rocks[1]);
            RingSurface(root,"Tapered rock",center,middle,tip,rocks[2]);
            RingSurface(root,"Rock point",center,tip,point,rocks[1]);
        }

        private void QuartzPeak(Transform parent, Vector3 position, float radius, float height, int seed,
            Material pale, Material color)
        {
            const int sides = 7;
            var random = new System.Random(seed);
            var baseRing = RockRing(radius,0,sides,seed,.25f);
            var shoulder = RockRing(radius*.59f,height*.49f,sides,seed+3,.32f);
            var top = new Vector3(GardenRandom(random,-.38f,.38f)*radius,height,
                GardenRandom(random,-.36f,.36f)*radius);
            var light = new GardenMeshBuilder();
            var tinted = new GardenMeshBuilder();
            for(int i=0;i<sides;i++)
            {
                int next=(i+1)%sides;
                shoulder[i].y+=GardenRandom(random,-.16f,.14f)*height;
            }
            for(int i=0;i<sides;i++)
            {
                int next=(i+1)%sides;
                var builder=i%3==0?tinted:light;
                builder.Facet(shoulder[i],shoulder[next],baseRing[i]);
                builder.Facet(shoulder[next],baseRing[next],baseRing[i]);
                builder.Facet(shoulder[i],top,shoulder[next]);
            }
            var peak=new GameObject("Angular quartz peak");
            peak.transform.SetParent(parent,false);
            peak.transform.localPosition=position;
            GardenMeshObject(peak.transform,"Sunlit quartz",TrackGardenMesh(light,"Quartz facets"),pale);
            GardenMeshObject(peak.transform,"Rose quartz",TrackGardenMesh(tinted,"Quartz tinted facets"),color);
        }

        private void BuildSkyIsland()
        {
            var root=CreateOutdoorRoot();
            float board=Mathf.Max(_config.SandboxWidth,_config.SandboxDepth);
            float diagonal=new Vector2(_config.SandboxWidth,_config.SandboxDepth).magnitude;
            float radius=Mathf.Max(12.6f,diagonal*.5f+5.7f);
            float floorY=SandboxFrame.FloorYForEnvironment(_config.Environment);
            Vector3 center=new(0,floorY,0);
            var meadow=GardenMaterial("Rose meadow",new Color(.79f,.48f,.59f));
            var coral=GardenMaterial("Rose rock",new Color(.67f,.31f,.48f));
            var plum=GardenMaterial("Mauve cliff",new Color(.49f,.20f,.38f));
            var violet=GardenMaterial("Lavender rock face",new Color(.63f,.38f,.58f));
            var pale=GardenMaterial("Pale quartz",new Color(.92f,.83f,.82f));
            var lilac=GardenMaterial("Lilac peaks",new Color(.76f,.65f,.82f));
            var pink=GardenMaterial("Blush peaks",new Color(.85f,.65f,.72f));
            var firGreen=GardenMaterial("Emerald fir",new Color(.20f,.57f,.39f));
            var bark=GardenMaterial("Fir bark",new Color(.43f,.28f,.30f));
            var stones=new[]{coral,plum,violet};
            var fir=CreateSkyFir();
            IslandDisc(root,"Floor",center,radius,meadow,true);
            FloatingLandform(root,center,radius,meadow,stones,true);

            // The mountain cluster sits on the rim outside the walking disc.
            for(int i=0;i<5;i++)
            {
                float angle=.56f+i*.51f;
                float r=radius+1.45f;
                var position=new Vector3(Mathf.Cos(angle)*r,floorY,Mathf.Sin(angle)*r);
                float height=Mathf.Max(7.4f,board*.64f)*(i==2?1.65f:i%2==0?1.04f:.62f);
                float peakRadius=Mathf.Max(1.6f,board*.23f)*(i%2==0?1f:.78f);
                QuartzPeak(root,position,peakRadius,height,51+i*11,pale,i%2==0?lilac:pink);
                float bearing=angle+.17f;
                var foothill=new Vector3(Mathf.Cos(bearing)*r,floorY,Mathf.Sin(bearing)*r);
                QuartzPeak(root,foothill,peakRadius*.46f,height*.30f,91+i*13,pink,lilac);
            }
            for(int i=0;i<13;i++)
            {
                float angle=i*Mathf.PI*2f/13+.18f;
                // Small conifers form a gentle green ring around the rose rock.
                float r=radius+1.20f;
                var position=new Vector3(Mathf.Cos(angle)*r,floorY,Mathf.Sin(angle)*r);
                PlaceGardenVegetation(root,"Sky fir",position,Mathf.Max(1.3f,board*.13f)*(1f+(i%3)*.22f),
                    i*27f,fir,bark,firGreen);
            }

            // Smaller floating islands in the distance make the sky setting
            // recognizable even while the user is focused on the tray.
            for(int i=0;i<6;i++)
            {
                float angle=i*Mathf.PI*2f/6+.36f;
                float distance=radius*(2.8f+(i%2)*.55f);
                float size=radius*(.22f+(i%3)*.075f);
                var satellite=new Vector3(Mathf.Cos(angle)*distance,floorY+(i%3-1)*radius*.55f,Mathf.Sin(angle)*distance);
                FloatingLandform(root,satellite,size,meadow,stones,false);
                if(i%2==0)
                {
                    QuartzPeak(root,satellite,size*.52f,size*1.5f,63+i,pale,lilac);
                    PlaceGardenVegetation(root,"Distant fir",satellite+new Vector3(size*.62f,0,0),
                        size*.58f,i*57f,fir,bark,firGreen);
                }
            }
            var moonMesh=new GardenMeshBuilder();
            moonMesh.Lobe(Vector3.zero,Vector3.one*radius*.18f,Quaternion.Euler(10,22,6),76);
            var moon=GardenMeshObject(root,"Floating moon stone",TrackGardenMesh(moonMesh,"Moon facets"),pale);
            moon.transform.localPosition=new Vector3(-radius*1.6f,floorY+radius*1.45f,radius*2.4f);
            OutdoorSun(root,"SkySun",new Color(1f,.93f,.94f),1.10f,53f,130f);
            ApplyOutdoorLighting(BoardEnvironment.SkyIsland);
        }
    }
}
