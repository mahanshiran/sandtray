using UnityEngine;
using UnityEngine.Rendering;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private Texture2D WinterSnowTexture()
        {
            const int resolution = 128;
            var texture = new Texture2D(resolution, resolution, TextureFormat.RGB24, true)
            {
                name = "Winter snow",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            var pixels = new Color32[resolution * resolution];
            for (int y = 0; y < resolution; y++)
            for (int x = 0; x < resolution; x++)
            {
                float swell = Mathf.PerlinNoise(x * .055f, y * .055f);
                float grain = Mathf.PerlinNoise(x * .64f + 17f, y * .64f + 7f);
                float tone = .91f + swell * .05f + grain * .025f;
                pixels[y * resolution + x] = new Color(tone, tone, tone, 1);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            _gardenMaterials.Add(texture);
            return texture;
        }

        private Mesh[] CreateWinterFir(int seed, float spread)
        {
            var trunk = new GardenMeshBuilder();
            var branches = new GardenMeshBuilder();
            var snow = new GardenMeshBuilder();
            trunk.Branch(Vector3.zero, Vector3.up * .91f, .045f, .019f);
            const int sides = 9;
            for (int tier = 0; tier < 3; tier++)
            {
                float y = .17f + tier * .22f;
                float radius = (.30f - tier * .07f) * spread;
                var ring = RockRing(radius, y, sides, seed + tier, .12f);
                var peak = Vector3.up * (y + .40f);
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    branches.Facet(ring[i], peak, ring[next]);
                    branches.Facet(Vector3.up * y, ring[i], ring[next]);
                    // Snow drapes over the upper portion of each evergreen tier.
                    float coverageA = .18f + .085f * Mathf.Sin(seed + tier * 2.3f + i * 1.45f);
                    float coverageB = .18f + .085f * Mathf.Sin(seed + tier * 2.3f + next * 1.45f);
                    Vector3 a = Vector3.Lerp(ring[i], peak, coverageA) + Vector3.up * .012f;
                    Vector3 b = Vector3.Lerp(ring[next], peak, coverageB) + Vector3.up * .012f;
                    snow.Facet(a, peak + Vector3.up * .012f, b);
                }
            }
            return new[] {
                TrackGardenMesh(trunk, "Winter fir trunk"),
                TrackGardenMesh(branches, "Winter fir foliage"),
                TrackGardenMesh(snow, "Snow covered branches")
            };
        }

        private void BuildWinterForest()
        {
            var root = CreateOutdoorRoot();
            float board = Mathf.Max(_config.SandboxWidth, _config.SandboxDepth);
            float span = Mathf.Max(80f, board * 8f) * 1.2f;
            float floorY = SandboxFrame.FloorYForEnvironment(_config.Environment);
            var snow = GardenMaterial("Snowy meadow", new Color(.94f,.97f,1f),
                WinterSnowTexture(), Vector2.one * span / 9f);
            var powder = GardenMaterial("Fresh snow", new Color(.95f,.98f,1f));
            var distant = GardenMaterial("Distant ice blue hills", new Color(.68f,.79f,.91f));
            var evergreen = GardenMaterial("Winter pine needles", new Color(.19f,.40f,.36f));
            var bark = GardenMaterial("Winter bark", new Color(.37f,.30f,.26f));
            var slate = GardenMaterial("Cold granite", new Color(.44f,.51f,.61f));
            var deck = GardenMaterial("Winter timber", new Color(.59f,.48f,.38f));
            var rock = CreateGardenRock();
            var trees = new[]{CreateWinterFir(31, .92f), CreateWinterFir(72, 1.12f)};

            // The walkable surface remains flat under the continuous snowy terrain.
            GardenPrimitive(root, PrimitiveType.Cube, "Floor", new Vector3(0,floorY-.075f,0),
                new Vector3(span,.15f,span),snow,true).GetComponent<Renderer>().enabled = false;
            BuildGardenHills(root, span, floorY, snow, distant);

            float deckWidth = _config.SandboxWidth + 4.6f;
            float deckDepth = _config.SandboxDepth + 4.6f;
            for (int i = 0; i < 10; i++)
                GardenPrimitive(root, PrimitiveType.Cube, "Winter deck plank",
                    new Vector3(0,floorY+.025f,-deckDepth*.5f+(i+.5f)*deckDepth/10f),
                    new Vector3(deckWidth,.065f,deckDepth/10f*.97f),deck);

            float inner = new Vector2(deckWidth,deckDepth).magnitude*.5f + 3f;
            float scale = Mathf.Max(1f, board/14f);
            var random = new System.Random(1965);
            var sites = new (float angle,float distance,float height)[]
            {
                (18,.28f,7.5f), (35,.47f,10.5f), (52,.52f,5.9f),
                (91,.78f,8.8f), (118,.24f,6.9f), (138,.50f,11.2f),
                (151,.61f,5.3f), (185,.82f,9.3f), (222,.32f,7.2f),
                (242,.51f,10.2f), (255,.65f,4.7f), (291,.78f,7.5f),
                (315,.25f,6.4f), (332,.51f,9.6f), (346,.64f,5.0f)
            };
            for (int i = 0; i < sites.Length; i++)
            {
                var site=sites[i];
                var position=OutdoorPosition(site.angle,Mathf.Lerp(inner,span*.44f,site.distance),floorY);
                var tree=new GameObject("Snow covered fir").transform;
                tree.SetParent(root,false);
                tree.localPosition=position;
                tree.localRotation=Quaternion.Euler(0,GardenRandom(random,0,360),0);
                tree.localScale=Vector3.one*(site.height*scale);
                var meshes=trees[i%trees.Length];
                GardenMeshObject(tree,"Trunk",meshes[0],bark);
                GardenMeshObject(tree,"Evergreen branches",meshes[1],evergreen);
                GardenMeshObject(tree,"Snow caps",meshes[2],powder);
            }

            // A few stones emerge from the snow, with white caps on their tops.
            for (int i = 0; i < 9; i++)
            {
                float angle = i*137.5f + GardenRandom(random,-18f,18f);
                float r = Mathf.Lerp(inner, span*.36f, GardenRandom(random,.04f,.90f));
                var position = OutdoorPosition(angle,r,floorY);
                float size = GardenRandom(random,.8f,2.9f)*scale;
                var boulder = GardenMeshObject(root,"Snowy boulder",rock,slate);
                boulder.transform.localPosition=position;
                boulder.transform.localScale=new Vector3(size,size*.60f,size*.85f);
                var cap=GardenMeshObject(root,"Snow on boulder",rock,powder);
                cap.transform.localPosition=position+Vector3.up*size*.19f;
                cap.transform.localScale=new Vector3(size*.86f,size*.26f,size*.72f);
            }

            // A distant alpine ridge frames the clearing.
            foreach(var peak in new (float angle,float distance,float width,float height)[]
            {
                (30,.79f,.14f,.23f), (49,.85f,.19f,.28f),
                (134,.81f,.17f,.22f), (154,.85f,.12f,.17f),
                (240,.78f,.17f,.22f), (312,.86f,.13f,.24f)
            })
            {
                var position=OutdoorPosition(peak.angle,span*peak.distance,floorY+span*.012f);
                QuartzPeak(root,position,span*peak.width,span*peak.height,
                    Mathf.RoundToInt(peak.angle),powder,distant);
            }

            OutdoorSun(root,"Winter daylight",new Color(.86f,.93f,1f),.86f,48f,142f);
            ApplyOutdoorLighting(BoardEnvironment.WinterForest);
            CreateWinterSnowfall(root,board,floorY);
        }

        private void CreateWinterSnowfall(Transform parent, float board, float floorY)
        {
            var shader=Resources.Load<Shader>("RoomDecor/WinterSnow");
            if (shader == null) return;

            var flakes=new GameObject("Winter snowfall");
            flakes.SetActive(false);
            flakes.transform.SetParent(parent,false);
            flakes.layer=LayerMask.NameToLayer("Ignore Raycast");
            flakes.transform.localPosition=new Vector3(0,floorY+22f,0);

            var particles=flakes.AddComponent<ParticleSystem>();
            particles.useAutoRandomSeed=false;
            particles.randomSeed=159;
            var main=particles.main;
            main.loop=true;
            main.duration=10f;
            main.prewarm=true;
            main.playOnAwake=true;
            main.simulationSpace=ParticleSystemSimulationSpace.Local;
            main.startLifetime=new ParticleSystem.MinMaxCurve(9f,13f);
            main.startSpeed=0f;
            main.startSize=new ParticleSystem.MinMaxCurve(.09f,.20f);
            main.startColor=new Color(.97f,.99f,1f,.88f);
            main.maxParticles=680;

            var emission=particles.emission;
            emission.rateOverTime=57f;
            var shape=particles.shape;
            shape.shapeType=ParticleSystemShapeType.Box;
            float width=Mathf.Max(38f, board+18f);
            shape.scale=new Vector3(width,2f,width);

            var velocity=particles.velocityOverLifetime;
            velocity.enabled=true;
            velocity.space=ParticleSystemSimulationSpace.Local;
            velocity.x=new ParticleSystem.MinMaxCurve(-.18f,.48f);
            velocity.y=new ParticleSystem.MinMaxCurve(-2.1f,-1.55f);
            velocity.z=new ParticleSystem.MinMaxCurve(-.25f,.25f);

            var color=particles.colorOverLifetime;
            color.enabled=true;
            var fade=new Gradient();
            fade.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(0,0),new GradientAlphaKey(1,.08f),
                    new GradientAlphaKey(1,.82f),new GradientAlphaKey(0,1)});
            color.color=fade;

            var material=new Material(shader){name="Snowflake material"};
            _gardenMaterials.Add(material);
            var renderer=flakes.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=material;
            renderer.renderMode=ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;

            flakes.SetActive(true);
            particles.Play();
        }
    }
}
