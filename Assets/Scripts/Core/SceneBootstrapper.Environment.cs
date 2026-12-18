using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Sandplay.Data;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private GameObject _roomEnvironmentRoot;
        private GameObject _outdoorEnvironmentRoot;
        private BoardEnvironment _cachedOutdoorEnvironment;
        private Vector2 _environmentBoardSize;
        private readonly List<UnityEngine.Object> _gardenMaterials = new();
        private Material _gardenSky;
        private TMP_Dropdown _environmentDropdown;

        private static string[] EnvironmentNames() => new[]
        {
            Localization.Get("environment.room"), Localization.Get("environment.garden"),
            Localization.Get("environment.desert"), Localization.Get("environment.hawaii"), Localization.Get("environment.sky"),
            Localization.Get("environment.winter")
        };

        // All board entry paths, including full-state sync, replay and scheduled
        // observation, use the same environment application without touching the tray.
        public static void ApplyEnvironmentState(BoardEnvironment environment)
        {
            var config = GameManager.Instance?.Config;
            if (config == null) return;
            config.Environment = GameConfig.NormalizeEnvironment(environment);
            var bootstrapper = FindAnyObjectByType<SceneBootstrapper>();
            bootstrapper?.RefreshBoardEnvironment();
        }

        private bool CanChooseEnvironment()
        {
            var network = NetworkBootstrapper.Instance;
            if (_sandboxRoot == null || !_sandboxRoot.activeInHierarchy ||
                _testReviewChrome != null || SessionPlayer.IsReplayActive) return false;
            if (network != null && network.IsOnline) return network.IsHost;
            return GameManager.Instance == null || !GameManager.Instance.IsObserver;
        }

        private void ChooseBoardEnvironment(BoardEnvironment environment)
        {
            environment = GameConfig.NormalizeEnvironment(environment);
            if (!CanChooseEnvironment() || _config.Environment == environment)
            {
                RefreshEnvironmentSelector();
                return;
            }

            ApplyEnvironmentState(environment);
            NetworkBootstrapper.Instance?.SendEnvironmentChange(_config.Environment);
            var manager = SessionManager.Instance;
            if (manager != null && !manager.IsRestoringNetworkObjects) manager.TrySaveCurrentBoard();
            RefreshEnvironmentSelector();
        }

        private void RefreshEnvironmentSelector()
        {
            if (_environmentDialog != null && !CanChooseEnvironment())
            {
                RemoveEntryView((RectTransform)_environmentDialog.transform);
                _environmentDialog = null;
            }
            if (_environmentDropdown == null || _config == null) return;
            _environmentDropdown.SetValueWithoutNotify((int)GameConfig.NormalizeEnvironment(_config.Environment));
            _environmentDropdown.interactable = CanChooseEnvironment();
        }

        private RectTransform CreateEnvironmentChoices(Transform parent, out Func<BoardEnvironment> selectedEnvironment,
            BoardEnvironment initial = BoardEnvironment.TherapyRoom, Action<BoardEnvironment> changed = null)
        {
            var row = ClientRect(parent, "EnvironmentChoices", .07f, .13f, .86f, .14f);
            var selected = GameConfig.NormalizeEnvironment(initial);
            var names = EnvironmentNames();
            var buttons = new Button[names.Length];
            var previews = new RawImage[names.Length];
            for (int index = 0; index < buttons.Length; index++)
            {
                var choice = (BoardEnvironment)index;
                var button = CreateMenuButton(row, "Environment_" + choice, names[index],
                    Vector2.zero, Vector2.one, HomeChromeButton);
                StyleWorkspaceAction(button);
                buttons[index] = button;

                var preview = ClientRect(button.transform, "EnvironmentThumbnail", 0, 0, 1, 1)
                    .gameObject.AddComponent<RawImage>();
                preview.texture = Resources.Load<Texture2D>("UI/Environments/" + choice);
                preview.raycastTarget = false;
                preview.enabled = preview.texture != null;
                previews[index] = preview;
                var label = button.GetComponentInChildren<TMP_Text>();
                label.enableWordWrapping = true;
                label.fontSizeMax = 14;
                label.fontSizeMin = 9;
                label.alignment = TextAlignmentOptions.Center;
                button.onClick.AddListener(() =>
                {
                    selected = choice;
                    RefreshSelection();
                    changed?.Invoke(choice);
                });
            }

            Sandplay.UI.WorkspaceLayout.Track(row, size =>
            {
                // Five cards in a wide dialog; two centered rows in a compact sheet.
                bool stacked = size.x < 520 || size.y > size.x * .28f;
                int columns = stacked ? 3 : buttons.Length;
                float gap = Mathf.Min(8f, size.x * .025f);
                float width = (size.x - (columns - 1) * gap) / columns;
                float height = stacked ? (size.y - gap) * .5f : size.y;
                float labelHeight = Mathf.Min(28f, height * .34f);
                float inset = Mathf.Min(4f, height * .06f);
                float imageHeight = Mathf.Max(1f, height - labelHeight - inset * 2f);
                for (int index = 0; index < buttons.Length; index++)
                {
                    int line = index / columns;
                    int remaining = Mathf.Min(columns, buttons.Length - line * columns);
                    float lineWidth = remaining * width + (remaining - 1) * gap;
                    float x = (size.x - lineWidth) * .5f + (index % columns) * (width + gap);
                    var card = (RectTransform)buttons[index].transform;
                    card.anchorMin = card.anchorMax = card.pivot = Vector2.up;
                    card.sizeDelta = new Vector2(width, height);
                    card.anchoredPosition = new Vector2(x, -line * (height + gap));
                    var preview = previews[index];
                    Sandplay.UI.WorkspaceLayout.Top(preview.transform, 0, 1, inset, imageHeight, inset, inset);
                    if (preview.texture != null)
                    {
                        float sourceAspect = (float)preview.texture.width / preview.texture.height;
                        float targetAspect = Mathf.Max(1f, width - inset * 2f) / imageHeight;
                        float cropWidth = Mathf.Min(1f, targetAspect / sourceAspect);
                        float cropHeight = Mathf.Min(1f, sourceAspect / targetAspect);
                        preview.uvRect = new Rect((1f - cropWidth) * .5f, (1f - cropHeight) * .5f, cropWidth, cropHeight);
                    }
                    Sandplay.UI.WorkspaceLayout.Top(buttons[index].GetComponentInChildren<TMP_Text>().transform,
                        0, 1, height - labelHeight, labelHeight, inset, inset);
                }
            });

            void RefreshSelection()
            {
                for (int index = 0; index < buttons.Length; index++)
                {
                    bool active = (int)selected == index;
                    var button = buttons[index];
                    button.GetComponent<Image>().color = active ? WorkspaceSelection : WorkspaceCard;
                    button.GetComponent<Outline>().effectColor = active ? WorkspaceAccent : WorkspaceBorder;
                    var label = button.GetComponentInChildren<TextMeshProUGUI>();
                    label.color = EntryInk;
                    label.fontStyle = active ? FontStyles.Bold : FontStyles.Normal;
                }
            }
            RefreshSelection();
            selectedEnvironment = () => selected;
            return row;
        }

        private GameObject _environmentDialog;

        private void ShowEnvironmentChooser()
        {
            if (!CanChooseEnvironment() || _safeArea == null) return;
            if (_environmentDialog != null) return;
            var overlay = new GameObject("EnvironmentDialog", typeof(RectTransform), typeof(Image));
            _environmentDialog = overlay;
            overlay.transform.SetParent(_safeArea.transform, false);
            StretchFull(overlay);
            var shade = overlay.GetComponent<Image>();
            shade.color = new Color(0, 0, 0, HomeIsLight ? .42f : .68f);
            Sandplay.UI.DialogBackdrop.Apply(shade);

            var box = ClientRect(overlay.transform, "DialogBox", .5f, .5f, 0, 0);
            PlaceWorkspaceDialog(box, 790, CompactWorkspace ? 300 : 235, centerOnPhone: true);
            StylePopupSurface(box.gameObject.AddComponent<Image>());
            var title = ClientText(box, Localization.Get("settings.environment"), 21, .07f, .73f, .73f, .19f, EntryInk);
            title.fontStyle = FontStyles.Bold;

            void Close()
            {
                if (_environmentDialog != overlay) return;
                _environmentDialog = null;
                RemoveEntryView((RectTransform)overlay.transform);
            }

            var close = ClientButton(box, "×", .83f, .73f, .12f, .19f, Close);
            StyleWorkspaceAction(close);
            var row = CreateEnvironmentChoices(box, out _, _config.Environment, choice =>
            {
                ChooseBoardEnvironment(choice);
                Close();
            });
            row.anchorMin = new Vector2(.07f, .09f);
            row.anchorMax = new Vector2(.93f, .68f);
            row.offsetMin = row.offsetMax = Vector2.zero;
            overlay.AddComponent<Sandplay.UI.KeyboardFocusScope>().Configure(true, Close);
        }

        private void RefreshBoardEnvironment()
        {
            if (_sandboxRoot == null || _config == null) return;
            _config.Environment = GameConfig.NormalizeEnvironment(_config.Environment);
            float previousFloorY = SandboxFrame.FloorYForEnvironment(_config.Environment);
            if (_therapyRoom != null)
            {
                var previousFloor = _therapyRoom.transform.Find("Floor")?.GetComponent<Collider>();
                if (previousFloor != null && previousFloor.gameObject.activeInHierarchy)
                    previousFloorY = previousFloor.bounds.max.y;
            }
            _sandboxRoot.GetComponentInChildren<SandboxFrame>(true)?.RefreshLegHeight();
            var dimensions = new Vector2(_config.SandboxWidth, _config.SandboxDepth);
            if (_environmentBoardSize != dimensions)
            {
                DiscardEnvironment(_roomEnvironmentRoot);
                DiscardEnvironment(_outdoorEnvironmentRoot);
                _roomEnvironmentRoot = _outdoorEnvironmentRoot = _therapyRoom = null;
                ReleaseGardenMaterials();
                _environmentBoardSize = dimensions;
            }

            var environment = _config.Environment;
            bool outdoor = environment != BoardEnvironment.TherapyRoom;
            var target = outdoor && _cachedOutdoorEnvironment == environment ? _outdoorEnvironmentRoot
                : outdoor ? null : _roomEnvironmentRoot;
            if (target != null && target == _therapyRoom && target.activeSelf) return;

            // Reuse the room and most recent outdoor setting, keeping mobile
            // memory bounded even when all five environments are used.
            if (_therapyRoom != null)
            {
                _therapyRoom.SetActive(false);
                _therapyRoom.name = "InactiveEnvironment";
                _therapyRoom = null;
            }

            if (outdoor && _cachedOutdoorEnvironment != environment)
            {
                DiscardEnvironment(_outdoorEnvironmentRoot);
                _outdoorEnvironmentRoot = null;
                ReleaseGardenMaterials();
            }

            if (target == null)
            {
                if (outdoor)
                {
                    try
                    {
                        switch (environment)
                        {
                            case BoardEnvironment.QuietGarden: BuildQuietGarden(); break;
                            case BoardEnvironment.Desert: BuildDesert(); break;
                            case BoardEnvironment.HawaiianIsland: BuildHawaiianIsland(); break;
                            case BoardEnvironment.SkyIsland: BuildSkyIsland(); break;
                            case BoardEnvironment.WinterForest: BuildWinterForest(); break;
                        }
                        _outdoorEnvironmentRoot = _therapyRoom;
                        _cachedOutdoorEnvironment = environment;
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[Sandplay] Outdoor environment could not be built: " + error.Message);
                        DiscardEnvironment(_therapyRoom);
                        _therapyRoom = null;
                        _outdoorEnvironmentRoot = null;
                        ReleaseGardenMaterials();
                        _config.Environment = BoardEnvironment.TherapyRoom;
                        RefreshBoardEnvironment();
                        return;
                    }
                }
                else
                {
                    BuildTherapyRoom();
                    _roomEnvironmentRoot = _therapyRoom;
                }
            }
            else
            {
                _therapyRoom = target;
                _therapyRoom.name = "TherapyRoom";
                _therapyRoom.SetActive(true);
                if (outdoor) ApplyOutdoorLighting(environment);
                else ApplyEnvironmentLighting();
            }
            // The new floor and resized legs must be available before the
            // next walking or physics update.
            Physics.SyncTransforms();
            FindAnyObjectByType<Sandplay.Camera.WalkModeController>()?.RefreshEnvironmentFloor(
                previousFloorY, SandboxFrame.FloorYForEnvironment(_config.Environment));
            FindAnyObjectByType<Sandplay.Camera.SandboxCamera>()?.RefreshEnvironmentZoomLimit();
            RefreshEnvironmentSelector();
        }

        private void DiscardEnvironment(GameObject root)
        {
            if (root == null) return;
            root.SetActive(false);
            root.name = "DiscardedEnvironment";
            Destroy(root);
        }

        private void ReleaseGardenMaterials()
        {
            foreach (var resource in _gardenMaterials)
                if (resource != null) Destroy(resource);
            _gardenMaterials.Clear();
            _gardenSky = null;
        }

        private Material GardenMaterial(string name, Color color, Texture2D texture = null, Vector2? tiling = null)
        {
            var material = new Material(Shader.Find("Standard")) { name = name, color = color };
            material.SetFloat("_Glossiness", .06f);
            material.mainTexture = texture;
            material.mainTextureScale = tiling ?? Vector2.one;
            _gardenMaterials.Add(material);
            return material;
        }

        private Texture2D GardenGroundTexture(bool paving)
        {
            const int resolution = 256;
            var texture = new Texture2D(resolution, resolution, TextureFormat.RGB24, true);
            texture.name = paving ? "Garden limestone" : "Garden meadow";
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            var pixels = new Color32[resolution * resolution];
            for (int y = 0; y < resolution; y++)
            for (int x = 0; x < resolution; x++)
            {
                float noise = Mathf.PerlinNoise(x * .085f, y * .085f);
                float grain = Mathf.PerlinNoise(x * .55f + 13f, y * .55f + 29f);
                Color color;
                if (paving)
                {
                    int row = y / 64;
                    int column = ((x + (row % 2) * 64) % resolution) / 128;
                    int edge = Mathf.Min(y % 64, (x + (row % 2) * 64) % 128);
                    float tone = Mathf.PerlinNoise(column * 2.7f + 4, row * 3.2f + 8);
                    color = Color.Lerp(new Color(.65f, .62f, .55f), new Color(.79f, .76f, .68f), tone);
                    if (edge < 2) color *= .73f + edge * .09f;
                    color *= .91f + noise * .10f + grain * .05f;
                }
                else
                {
                    color = Color.Lerp(new Color(.42f, .55f, .30f), new Color(.49f, .61f, .34f), noise);
                    color *= .96f + grain * .08f;
                }
                color.a = 1;
                pixels[y * resolution + x] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            _gardenMaterials.Add(texture);
            return texture;
        }

        private GameObject GardenPrimitive(Transform parent, PrimitiveType shape, string name,
            Vector3 position, Vector3 scale, Material material, bool floor = false)
        {
            var piece = GameObject.CreatePrimitive(shape);
            piece.name = name;
            piece.transform.SetParent(parent, false);
            piece.transform.localPosition = position;
            piece.transform.localScale = scale;
            piece.layer = LayerMask.NameToLayer("Ignore Raycast");
            piece.GetComponent<Renderer>().sharedMaterial = material;
            if (!floor)
            {
                // Decorations are outside the sculpting surface and should
                // never interfere with raycasts or miniature placement.
                var collider = piece.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
            }
            return piece;
        }

        private void BuildQuietGarden()
        {
            float maxBoard = Mathf.Max(_config.SandboxWidth, _config.SandboxDepth);
            float span = Mathf.Max(80f, maxBoard * 8f) * 1.2f;
            float patioWidth = _config.SandboxWidth + Mathf.Max(5.5f, maxBoard * .48f);
            float patioDepth = _config.SandboxDepth + Mathf.Max(5.5f, maxBoard * .48f);
            float floorY = SandboxFrame.FloorYForEnvironment(_config.Environment);
            float halfWidth = patioWidth * .5f;
            float halfDepth = patioDepth * .5f;

            _therapyRoom = new GameObject("TherapyRoom");
            _therapyRoom.transform.SetParent(_sandboxRoot.transform, false);
            var garden = _therapyRoom.transform;
            var meadow = GardenMaterial("Meadow", Color.white, GardenGroundTexture(false), Vector2.one * span / 9f);
            var patio = GardenMaterial("Limestone patio", Color.white, GardenGroundTexture(true),
                new Vector2(patioWidth / 7f, patioDepth / 7f));
            var stone = GardenMaterial("Warm stone", new Color(.73f, .70f, .60f));
            var soil = GardenMaterial("Garden soil", new Color(.45f,.35f,.24f));
            var bark = GardenMaterial("Garden bark", new Color(.46f, .32f, .21f));
            var benchWood = GardenMaterial("Honey teak", new Color(.70f, .48f, .29f));
            var forestColors = new[]
            {
                GardenMaterial("Spring green", new Color(.37f,.63f,.28f)),
                GardenMaterial("Sage green", new Color(.32f,.56f,.41f)),
                GardenMaterial("Young leaves", new Color(.61f,.74f,.31f))
            };
            var flowerStem = GardenMaterial("Wildflower green", new Color(.28f,.56f,.26f));
            var flowerGold = GardenMaterial("Golden flower centers", new Color(1f,.76f,.24f));
            var flowers = new[]
            {
                GardenMaterial("Buttercream petals", new Color(1f,.97f,.81f)),
                GardenMaterial("Rose petals", new Color(.94f,.58f,.65f)),
                GardenMaterial("Lavender petals", new Color(.66f,.59f,.89f))
            };
            var leafMeshes = new[] { CreateGardenTree(91, .25f, .21f), CreateGardenTree(143, .32f, .19f), CreateGardenTree(72, .21f, .30f) };
            var shrubMesh = new[] { CreateGardenShrub() };
            var flowerMesh = CreateGardenWildflowers();
            var rock = CreateGardenRock();

            // Keep the flat walkable collider beneath the continuous visible meadow.
            GardenPrimitive(garden, PrimitiveType.Cube, "Floor",
                new Vector3(0, floorY - .075f, 0), new Vector3(span, .15f, span), meadow, true)
                .GetComponent<Renderer>().enabled = false;
            var farHillGreen = GardenMaterial("Distant blue-green", new Color(.47f,.67f,.61f));
            BuildGardenHills(garden, span, floorY, meadow, farHillGreen);
            GardenPrimitive(garden, PrimitiveType.Cube, "StoneCourtyard",
                new Vector3(0, floorY - .025f + .006f, 0), new Vector3(patioWidth, .05f, patioDepth), patio);

            var random = new System.Random(307);
            // A gently winding set of stepping stones meets the courtyard.
            // Their collision surface stays at the existing lawn level.
            for (int i = 0; i < 15; i++)
            {
                float t = i / 14f;
                float x = Mathf.Sin(t * 3.4f) * span * .095f;
                float z = -halfDepth - 1.1f - t * (span * .46f - halfDepth);
                var steppingStone = GardenMeshObject(garden, "Stepping stone", rock, stone);
                steppingStone.transform.localPosition = new Vector3(x, floorY - .015f, z);
                steppingStone.transform.localScale = new Vector3(2.9f,.22f,2.3f);
                steppingStone.transform.localRotation = Quaternion.Euler(0,GardenRandom(random,-18,18),0);
            }

            // Four organic flower beds surround the working area, with
            // clear gaps so the tray remains visually and physically accessible.
            float plantingScale = Mathf.Max(1f, maxBoard / 10f);
            for (int side = -1; side <= 1; side += 2)
            for (int end = -1; end <= 1; end += 2)
            {
                float x = side * (halfWidth + 2.2f * plantingScale);
                float z = end * (halfDepth * .55f);
                var bed = GardenMeshObject(garden, "Rounded flower bed", rock, soil);
                bed.transform.localPosition = new Vector3(x,floorY-.03f,z);
                bed.transform.localScale = new Vector3(4.2f,.28f,5.3f) * plantingScale;
                for (int i = 0; i < 3; i++)
                {
                    float dx = GardenRandom(random,-.68f,.68f) * plantingScale;
                    float dz = (i-1) * 1.08f * plantingScale;
                    PlaceGardenVegetation(garden,"Shrub",new Vector3(x+dx,floorY+.10f,z+dz),
                        GardenRandom(random,1.1f,1.65f)*plantingScale,GardenRandom(random,0,360),
                        shrubMesh,bark,forestColors[(i+1)%3]);
                }
                for (int i = 0; i < 5; i++)
                {
                    float angle = i * Mathf.PI * 2f / 5f + side * .55f;
                    var spot = new Vector3(x + Mathf.Cos(angle)*1.35f*plantingScale,
                        floorY+.12f,z + Mathf.Sin(angle)*1.85f*plantingScale);
                    PlaceGardenFlowerPatch(garden,spot,plantingScale*GardenRandom(random,.8f,1.2f),
                        GardenRandom(random,0,360),flowerMesh,flowerStem,flowers[(i+end+1)%3],flowerGold);
                }
                for (int i = 0; i < 4; i++)
                {
                    float angle = (i + .4f) * Mathf.PI / 3f;
                    var pebble = GardenMeshObject(garden,"Border stone",rock,stone);
                    pebble.transform.localPosition = new Vector3(x+side*Mathf.Cos(angle)*1.9f*plantingScale,
                        floorY,z+Mathf.Sin(angle)*2.4f*plantingScale);
                    pebble.transform.localScale = Vector3.one * GardenRandom(random,.48f,.78f)*plantingScale;
                    pebble.transform.localRotation = Quaternion.Euler(0,GardenRandom(random,0,360),0);
                }
            }

            // Small patches in the meadow soften the transition from the beds to the grove.
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * .25f + .28f;
                float radius = Mathf.Max(halfWidth,halfDepth) + 5.4f * plantingScale;
                var position = new Vector3(Mathf.Cos(angle)*radius,floorY,Mathf.Sin(angle)*radius);
                PlaceGardenFlowerPatch(garden,position,plantingScale*.85f,i*47f,
                    flowerMesh,flowerStem,flowers[i%flowers.Length],flowerGold);
            }

            // A wooden garden bench, angled towards the patio.
            var bench = new GameObject("Garden bench");
            bench.transform.SetParent(garden,false);
            bench.transform.localPosition = new Vector3(halfWidth+2.8f*plantingScale,floorY,halfDepth+2.4f*plantingScale);
            bench.transform.localRotation = Quaternion.Euler(0,28,0);
            bench.transform.localScale = Vector3.one * plantingScale;
            for (int i = 0; i < 4; i++)
                GardenPrimitive(bench.transform,PrimitiveType.Cube,"Seat slat",new Vector3(0,.8f,-.42f+i*.28f),
                    new Vector3(4.2f,.14f,.24f),benchWood);
            for (int i = 0; i < 3; i++)
                GardenPrimitive(bench.transform,PrimitiveType.Cube,"Back slat",new Vector3(0,1.08f+i*.28f,.50f),
                    new Vector3(4.2f,.22f,.14f),benchWood);
            foreach (float x in new[] {-1.65f,1.65f})
            {
                GardenPrimitive(bench.transform,PrimitiveType.Cube,"Bench leg",new Vector3(x,.35f,0),
                    new Vector3(.23f,.70f,.81f),bark);
                GardenPrimitive(bench.transform,PrimitiveType.Cube,"Back support",new Vector3(x,.92f,.48f),
                    new Vector3(.16f,1.75f,.16f),bark);
            }

            // A couple of ornamental trees and a loose grove frame open lawn
            // and allow more of the distant hills to show through.
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                float x = side * (halfWidth+6.2f);
                float z = -side * (halfDepth+7.4f);
                PlaceGardenVegetation(garden,"Ornamental tree",new Vector3(x,floorY,z),
                    Mathf.Max(6f,maxBoard*.55f)*(i==0?1f:.78f),32f+i*83f,
                    leafMeshes[i],bark,forestColors[i]);
            }
            float[] treeAngles = { 13f,37f,72f,109f,147f,162f,201f,242f,268f,304f,327f,344f };
            for (int index = 0; index < treeAngles.Length; index++)
            {
                float angle = (treeAngles[index]+GardenRandom(random,-4.5f,4.5f))*Mathf.Deg2Rad;
                float radius = GardenRandom(random,.66f,.96f)*span*.5f;
                Vector3 position = new Vector3(Mathf.Cos(angle)*radius,floorY,Mathf.Sin(angle)*radius);
                float height = GardenRandom(random,.060f,.116f)*span;
                PlaceGardenVegetation(garden,"Garden tree",position,height,GardenRandom(random,0,360),
                    leafMeshes[index%3],bark,forestColors[(index+1)%3]);
                if (index % 2 == 0)
                {
                    var rockObject = GardenMeshObject(garden,"Meadow rock",rock,stone);
                    rockObject.transform.localPosition = new Vector3(position.x*.82f, floorY, position.z*.82f);
                    rockObject.transform.localRotation = Quaternion.Euler(0,index*27f,0);
                    rockObject.transform.localScale = new Vector3(2.3f,1.5f,1.9f)*plantingScale;
                }
            }

            var key = new GameObject("GardenSun").AddComponent<Light>();
            key.transform.SetParent(garden, false);
            key.transform.rotation = Quaternion.Euler(57f, 145f, 0f);
            key.type = LightType.Directional;
            key.color = new Color(1f, .97f, .88f);
            key.intensity = 1.15f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = .55f;
            key.shadowBias = .05f;
            key.shadowNormalBias = .15f;
            key.renderMode = LightRenderMode.ForcePixel;
            ApplyOutdoorLighting(BoardEnvironment.QuietGarden);
        }

        private void ApplyOutdoorLighting(BoardEnvironment environment)
        {
            ApplyEnvironmentLighting();
            RenderSettings.ambientSkyColor = new Color(.78f, .88f, .99f);
            RenderSettings.ambientEquatorColor = new Color(.75f, .79f, .72f);
            RenderSettings.ambientGroundColor = new Color(.47f, .54f, .39f);
            if (_gardenSky == null)
            {
                var shader = Resources.Load<Shader>("RoomDecor/QuietGardenSky");
                if (shader != null)
                {
                    _gardenSky = new Material(shader);
                    _gardenMaterials.Add(_gardenSky);
                }
            }
            Color horizon = new Color(.49f,.77f,.98f);
            Color zenith = new Color(.11f,.43f,.85f);
            Color below = new Color(.62f,.76f,.57f);
            Color cloudTop = new Color(1f,.99f,.97f);
            Color cloudBase = new Color(.66f,.80f,.93f);
            float skyStyle = 0f;
            switch (environment)
            {
                case BoardEnvironment.Desert:
                    horizon = new Color(.75f,.85f,.92f);
                    zenith = new Color(.15f,.50f,.87f);
                    below = new Color(.76f,.54f,.34f);
                    cloudTop = new Color(1f,.95f,.86f);
                    cloudBase = new Color(.82f,.83f,.86f);
                    skyStyle = 1f;
                    RenderSettings.ambientGroundColor = new Color(.67f,.48f,.33f);
                    break;
                case BoardEnvironment.HawaiianIsland:
                    horizon = new Color(.46f,.81f,.98f);
                    zenith = new Color(.06f,.45f,.89f);
                    below = new Color(.045f,.31f,.57f);
                    cloudTop = new Color(1f,.99f,.95f);
                    cloudBase = new Color(.63f,.80f,.96f);
                    skyStyle = 2f;
                    RenderSettings.ambientGroundColor = new Color(.64f,.68f,.49f);
                    break;
                case BoardEnvironment.SkyIsland:
                    horizon = new Color(.80f,.83f,.99f);
                    zenith = new Color(.29f,.55f,.91f);
                    below = new Color(.84f,.75f,.91f);
                    cloudTop = new Color(1f,.93f,.94f);
                    cloudBase = new Color(.76f,.70f,.89f);
                    skyStyle = 3f;
                    RenderSettings.ambientEquatorColor = new Color(.79f,.75f,.87f);
                    RenderSettings.ambientGroundColor = new Color(.65f,.48f,.66f);
                    break;
                case BoardEnvironment.WinterForest:
                    horizon = new Color(.81f,.88f,.95f);
                    zenith = new Color(.43f,.58f,.76f);
                    below = new Color(.71f,.81f,.91f);
                    cloudTop = new Color(.97f,.98f,1f);
                    cloudBase = new Color(.73f,.81f,.90f);
                    skyStyle = 4f;
                    RenderSettings.ambientSkyColor = new Color(.78f,.88f,1f);
                    RenderSettings.ambientEquatorColor = new Color(.75f,.82f,.94f);
                    RenderSettings.ambientGroundColor = new Color(.65f,.73f,.86f);
                    break;
            }
            if (_gardenSky != null)
            {
                _gardenSky.SetColor("_HorizonColor", horizon);
                _gardenSky.SetColor("_ZenithColor", zenith);
                _gardenSky.SetColor("_BelowColor", below);
                _gardenSky.SetColor("_CloudTop", cloudTop);
                _gardenSky.SetColor("_CloudBase", cloudBase);
                _gardenSky.SetFloat("_SkyStyle", skyStyle);
                if (environment == BoardEnvironment.SkyIsland)
                    _gardenSky.SetTexture("_EarthMap", Resources.Load<Texture2D>("RoomDecor/BlueMarble"));
            }
            RenderSettings.skybox = _gardenSky;
            var camera = UnityEngine.Camera.main;
            if (camera != null)
            {
                camera.clearFlags = _gardenSky != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                camera.backgroundColor = horizon;
            }
            try { DynamicGI.UpdateEnvironment(); }
            catch (Exception error) { Debug.LogWarning("[Sandplay] Garden lighting refresh skipped: " + error.GetType().Name); }
        }
    }
}
