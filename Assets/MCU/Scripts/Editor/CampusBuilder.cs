using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MCU.EditorTools
{
    /// <summary>
    /// 從 Resources/MapData 的校園資料產生遊戲場景：地形、地表、建築、樹木、光線與 GameManager。
    /// 選單：MCU/Build Campus Scene；命令列：-executeMethod MCU.EditorTools.CampusBuilder.BuildFromCommandLine
    /// </summary>
    public static class CampusBuilder
    {
        const string Gen = "Assets/MCU/Generated";
        const string ScenePath = "Assets/MCU/Scenes/Campus.unity";
        const int Grass = 0, Lawn = 1, Asphalt = 2, Paving = 3, Court = 4, Parking = 5;

        [MenuItem("MCU/Build Campus Scene")]
        public static void BuildMenu()
        {
            Build();
            EditorUtility.DisplayDialog("MCU", "校園場景已產生：" + ScenePath, "OK");
        }

        public static void BuildFromCommandLine()
        {
            Build();
            Debug.Log("[MCU] Campus scene built");
        }

        [MenuItem("MCU/Build Windows Player")]
        public static void BuildPlayer()
        {
            if (!File.Exists(ScenePath)) Build();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = "Build/Windows/MCULateRush.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            Debug.Log($"[MCU] Player build: {report.summary.result}, {report.summary.totalSize / 1048576f:0.0} MB, errors {report.summary.totalErrors}");
            if (Application.isBatchMode && report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        public static void Build()
        {
            CampusMap.ResetCache();
            var data = CampusMap.Data;
            EnsureFolder(Gen);
            EnsureFolder("Assets/MCU/Scenes");
            SetupProject();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // ---------- 材質 ----------
            var lit = SaveMat(new Material(Shader.Find("Standard")) { color = Color.white }, "Lit");
            var clear = SaveMat(new Material(Shader.Find("Sprites/Default")) { color = Color.white }, "Transparent");
            var windowTex = SaveTex(WindowTexture(), "WindowTex");
            var wallMats = new[]
            {
                WallMat("WallCream", windowTex, new Color(0.96f, 0.92f, 0.84f)),
                WallMat("WallBrick", windowTex, new Color(0.88f, 0.62f, 0.52f)),
                WallMat("WallGray", windowTex, new Color(0.86f, 0.88f, 0.9f)),
                WallMat("WallBlue", windowTex, new Color(0.72f, 0.8f, 0.92f)),
            };
            var townMat = WallMat("WallTown", windowTex, new Color(0.7f, 0.69f, 0.67f));
            var roofMat = SaveMat(new Material(Shader.Find("Standard")) { color = new Color(0.42f, 0.43f, 0.45f) }, "Roof");
            roofMat.SetFloat("_Glossiness", 0.05f);

            // ---------- 地形 ----------
            var size = data.Size;
            int hr = data.heightRes;
            var raw = CampusMap.LoadHeights();
            var heights = new float[hr, hr];
            for (int z = 0; z < hr; z++)
                for (int x = 0; x < hr; x++)
                    heights[z, x] = raw[z * hr + x];

            var td = new TerrainData { heightmapResolution = hr };
            td.size = size;
            td.SetHeights(0, 0, heights);
            td.terrainLayers = new[]
            {
                Layer("Grass", Noise(new Color(0.36f, 0.52f, 0.25f), new Color(0.47f, 0.6f, 0.3f), 0.06f, 0), 9),
                Layer("Lawn", Noise(new Color(0.45f, 0.66f, 0.32f), new Color(0.55f, 0.74f, 0.38f), 0.08f, 0), 7),
                Layer("Asphalt", Noise(new Color(0.27f, 0.28f, 0.3f), new Color(0.36f, 0.37f, 0.38f), 0.5f, 0), 6),
                Layer("Paving", Noise(new Color(0.74f, 0.69f, 0.62f), new Color(0.82f, 0.78f, 0.7f), 0.3f, 1), 3),
                Layer("Court", Noise(new Color(0.66f, 0.28f, 0.22f), new Color(0.72f, 0.33f, 0.25f), 0.2f, 0), 10),
                Layer("Parking", Noise(new Color(0.38f, 0.39f, 0.41f), new Color(0.46f, 0.46f, 0.47f), 0.4f, 2), 5),
            };
            td.alphamapResolution = data.alphaRes;
            var surf = CampusMap.LoadSurface();
            td.baseMapResolution = 1024;

            // ---------- 樹 ----------
            var treePrefab = TreePrefab(lit);
            td.treePrototypes = new[] { new TreePrototype { prefab = treePrefab } };
            td.SetTreeInstances(PlaceTrees(data, surf), true);

            var tdPath = Gen + "/CampusTerrain.asset";
            AssetDatabase.DeleteAsset(tdPath);
            AssetDatabase.CreateAsset(td, tdPath);
            AssetDatabase.SaveAssets();

            var terrainGo = Terrain.CreateTerrainGameObject(td);
            terrainGo.name = "Terrain";
            var terrain = terrainGo.GetComponent<Terrain>();
            terrainGo.AddComponent<TerrainPainter>();
            terrain.heightmapPixelError = 3;
            terrain.basemapDistance = 1500;
            terrain.treeDistance = 700;
            terrain.treeBillboardDistance = 2000;
            terrain.drawInstanced = true;
            GameObjectUtility.SetStaticEditorFlags(terrainGo, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic);

            // ---------- 建築 ----------
            var meshPath = Gen + "/BuildingMeshes.asset";
            AssetDatabase.DeleteAsset(meshPath);
            Object container = null;
            var bRoot = new GameObject("Buildings").transform;
            foreach (var b in data.buildings)
            {
                var mesh = BuildingMesh(b);
                if (mesh == null) continue;
                mesh.name = "B_" + b.id;
                if (container == null)
                {
                    AssetDatabase.CreateAsset(mesh, meshPath);
                    container = mesh;
                }
                else AssetDatabase.AddObjectToAsset(mesh, container);
                var go = new GameObject(string.IsNullOrEmpty(b.name) ? "Building_" + b.id : b.name);
                go.transform.SetParent(bRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var wall = b.campus ? wallMats[Mathf.Abs(b.id.GetHashCode()) % wallMats.Length] : townMat;
                if (b.campus && b.kind == "dormitory") wall = wallMats[1];
                mr.sharedMaterials = new[] { wall, roofMat };
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            }

            // ---------- 地圖邊界 ----------
            var walls = new GameObject("Bounds").transform;
            void Wall(Vector3 c, Vector3 s)
            {
                var w = new GameObject("Wall").AddComponent<BoxCollider>();
                w.transform.SetParent(walls, false);
                w.transform.position = c;
                w.size = s;
            }
            Wall(new Vector3(size.x / 2, 150, -1), new Vector3(size.x + 4, 400, 2));
            Wall(new Vector3(size.x / 2, 150, size.z + 1), new Vector3(size.x + 4, 400, 2));
            Wall(new Vector3(-1, 150, size.z / 2), new Vector3(2, 400, size.z + 4));
            Wall(new Vector3(size.x + 1, 150, size.z / 2), new Vector3(2, 400, size.z + 4));

            // ---------- 光線與相機 ----------
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.15f;
            sun.color = new Color(1f, 0.96f, 0.88f);
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.75f;
            sunGo.transform.rotation = Quaternion.Euler(50, 140, 0);
            RenderSettings.sun = sun;
            RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.86f);
            RenderSettings.ambientEquatorColor = new Color(0.55f, 0.58f, 0.55f);
            RenderSettings.ambientGroundColor = new Color(0.3f, 0.3f, 0.26f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 160;
            RenderSettings.fogEndDistance = 750;
            RenderSettings.fogColor = new Color(0.72f, 0.8f, 0.88f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 1500;
            cam.fieldOfView = 62;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<CameraRig>();
            var n = CampusMap.Find("N");
            camGo.transform.position = n != null ? n.Entrance + new Vector3(0, 30, -40) : new Vector3(size.x / 2, 200, size.z / 2);

            var gm = new GameObject("GameManager").AddComponent<GameManager>();
            gm.litTemplate = lit;
            gm.transparentTemplate = clear;
            gm.sun = sun;

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log($"[MCU] buildings {data.buildings.Length}, trees {td.treeInstanceCount}, terrain {size}");
        }

        // ---------- 專案設定 ----------
        static void SetupProject()
        {
            PlayerSettings.productName = "銘傳遲到大作戰";
            PlayerSettings.companyName = "MCU Student Project";
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            QualitySettings.shadowDistance = 180;
            QualitySettings.antiAliasing = 4;

            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tm.FindProperty("layers");
            layers.GetArrayElementAtIndex(GameManager.LayerMinimap).stringValue = "Minimap";
            layers.GetArrayElementAtIndex(GameManager.LayerLabels).stringValue = "Labels";
            tm.ApplyModifiedProperties();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static Material SaveMat(Material m, string name)
        {
            var path = $"{Gen}/{name}.mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static Texture2D SaveTex(Texture2D t, string name)
        {
            var path = $"{Gen}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(t, path);
            return t;
        }

        static Material WallMat(string name, Texture2D tex, Color c)
        {
            var m = new Material(Shader.Find("Standard")) { color = c, mainTexture = tex };
            m.SetFloat("_Glossiness", 0.2f);
            return SaveMat(m, name);
        }

        static TerrainLayer Layer(string name, Texture2D tex, float tile)
        {
            SaveTex(tex, "T_" + name);
            var l = new TerrainLayer { diffuseTexture = tex, tileSize = new Vector2(tile, tile), smoothness = 0.05f };
            var path = $"{Gen}/L_{name}.terrainlayer";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(l, path);
            return l;
        }

        // ---------- 程式產生貼圖 ----------
        static Texture2D Noise(Color a, Color b, float speck, int pattern)
        {
            const int S = 256;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var rnd = new System.Random(a.GetHashCode());
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float n = TileNoise(x, y, S, 8f) * 0.6f + TileNoise(x, y, S, 32f) * 0.4f;
                    var c = Color.Lerp(a, b, n);
                    if (rnd.NextDouble() < speck * 0.3) c *= 0.85f + (float)rnd.NextDouble() * 0.3f;
                    if (pattern == 1 && (x % 64 < 2 || y % 64 < 2)) c *= 0.8f;             // 地磚縫
                    if (pattern == 2 && x % 128 < 3 && y % 256 > 60) c = new Color(0.85f, 0.85f, 0.8f); // 停車格線
                    c.a = 1;
                    px[y * S + x] = c;
                }
            t.SetPixels(px);
            t.Apply(true);
            return t;
        }

        static float TileNoise(int x, int y, int s, float freq)
        {
            // 可無縫拼接的雜訊：取圓周座標的 Perlin
            float u = x / (float)s * Mathf.PI * 2, v = y / (float)s * Mathf.PI * 2;
            float r = freq / (Mathf.PI * 2);
            float a = Mathf.PerlinNoise(Mathf.Cos(u) * r + 100, Mathf.Sin(u) * r + 100);
            float b = Mathf.PerlinNoise(Mathf.Cos(v) * r + 300, Mathf.Sin(v) * r + 300);
            return (a + b) * 0.5f;
        }

        static Texture2D WindowTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float fx = x / (float)S, fy = y / (float)S;
                    Color c = new Color(0.95f, 0.95f, 0.95f);
                    bool win = fx > 0.14f && fx < 0.86f && fy > 0.32f && fy < 0.82f;
                    if (win)
                    {
                        c = Color.Lerp(new Color(0.28f, 0.38f, 0.5f), new Color(0.55f, 0.66f, 0.76f), fy - 0.3f + (fx > 0.5f ? 0.1f : 0));
                        if (Mathf.Abs(fx - 0.5f) < 0.012f) c = new Color(0.8f, 0.8f, 0.8f);
                    }
                    if (fy < 0.06f) c = new Color(0.78f, 0.78f, 0.78f); // 樓層分隔線
                    if ((fx > 0.12f && fx < 0.88f) && (Mathf.Abs(fy - 0.31f) < 0.015f)) c = new Color(0.82f, 0.82f, 0.82f); // 窗台
                    px[y * S + x] = c;
                }
            t.SetPixels(px);
            t.Apply(true);
            return t;
        }

        // ---------- 建築網格 ----------
        static Mesh BuildingMesh(BuildingData b)
        {
            var f = b.Footprint;
            if (f.Length < 3) return null;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var wallTris = new List<int>();
            var roofTris = new List<int>();
            float y0 = b.baseY - 4f, y1 = b.baseY + b.height;
            const float Module = 4f, Floor = 3.5f;
            float run = 0;
            for (int i = 0; i < f.Length; i++)
            {
                Vector2 a = f[i], c = f[(i + 1) % f.Length];
                float len = Vector2.Distance(a, c);
                if (len < 0.01f) continue;
                // 每面牆寬度取整數個窗格，貼圖才不會切到一半
                float u0 = run, u1 = run + Mathf.Max(1, Mathf.Round(len / Module));
                run = Mathf.Ceil(u1);
                int s = v.Count;
                v.Add(new Vector3(a.x, y0, a.y)); uv.Add(new Vector2(u0, (y0 - b.baseY) / Floor));
                v.Add(new Vector3(c.x, y0, c.y)); uv.Add(new Vector2(u1, (y0 - b.baseY) / Floor));
                v.Add(new Vector3(c.x, y1, c.y)); uv.Add(new Vector2(u1, (y1 - b.baseY) / Floor));
                v.Add(new Vector3(a.x, y1, a.y)); uv.Add(new Vector2(u0, (y1 - b.baseY) / Floor));
                wallTris.AddRange(new[] { s, s + 3, s + 2, s, s + 2, s + 1 });
            }
            int rs = v.Count;
            foreach (var p in f)
            {
                v.Add(new Vector3(p.x, y1, p.y));
                uv.Add(new Vector2(0.02f, 0.02f));
            }
            foreach (var tri in Triangulate(f))
                roofTris.AddRange(new[] { rs + tri.x, rs + tri.z, rs + tri.y });

            var m = new Mesh { indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.subMeshCount = 2;
            m.SetTriangles(wallTris, 0);
            m.SetTriangles(roofTris, 1);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>逆時針多邊形的耳切法三角化。</summary>
        static List<Vector3Int> Triangulate(Vector2[] poly)
        {
            var res = new List<Vector3Int>();
            var idx = new List<int>();
            for (int i = 0; i < poly.Length; i++) idx.Add(i);
            int guard = 0;
            while (idx.Count > 3 && guard++ < 5000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                    Vector2 a = poly[ia], b = poly[ib], c = poly[ic];
                    if (Cross(b - a, c - b) <= 1e-6f) continue;
                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        if (InTri(poly[j], a, b, c)) { inside = true; break; }
                    }
                    if (inside) continue;
                    res.Add(new Vector3Int(ia, ib, ic));
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break;
            }
            if (idx.Count == 3) res.Add(new Vector3Int(idx[0], idx[1], idx[2]));
            else
                for (int i = 1; i + 1 < idx.Count; i++) res.Add(new Vector3Int(idx[0], idx[i], idx[i + 1]));
            return res;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            return d1 >= 0 && d2 >= 0 && d3 >= 0;
        }

        // ---------- 樹 ----------
        static GameObject TreePrefab(Material lit)
        {
            var trunkMat = SaveMat(new Material(lit) { color = new Color(0.42f, 0.3f, 0.2f) }, "TreeTrunk");
            var leafMat = SaveMat(new Material(lit) { color = new Color(0.25f, 0.48f, 0.22f) }, "TreeLeaf");
            var cyl = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            var sph = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            var combine = new[]
            {
                new CombineInstance { mesh = cyl, transform = Matrix4x4.TRS(new Vector3(0, 1.6f, 0), Quaternion.identity, new Vector3(0.35f, 1.6f, 0.35f)) },
                new CombineInstance { mesh = sph, transform = Matrix4x4.TRS(new Vector3(0, 4.4f, 0), Quaternion.identity, new Vector3(3.6f, 3.2f, 3.6f)) },
            };
            var trunk = new Mesh();
            trunk.CombineMeshes(new[] { combine[0] }, true, true);
            var leaves = new Mesh();
            leaves.CombineMeshes(new[] { combine[1], new CombineInstance { mesh = sph, transform = Matrix4x4.TRS(new Vector3(0.9f, 3.7f, 0.4f), Quaternion.identity, Vector3.one * 2.4f) } }, true, true);
            var mesh = new Mesh { name = "TreeMesh" };
            mesh.CombineMeshes(new[] { new CombineInstance { mesh = trunk }, new CombineInstance { mesh = leaves } }, false, false);
            var meshPath = Gen + "/TreeMesh.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            var go = new GameObject("Tree");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { trunkMat, leafMat };
            var col = go.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 2f, 0);
            col.radius = 0.4f;
            col.height = 4f;
            var path = Gen + "/Tree.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        static TreeInstance[] PlaceTrees(MapData data, byte[] surf)
        {
            var list = new List<TreeInstance>();
            var rnd = new System.Random(20261118);
            int ar = data.alphaRes;
            int Surf(int x, int z) => x < 0 || z < 0 || x >= ar || z >= ar ? Grass : surf[z * ar + x];
            for (int attempt = 0; attempt < 30000 && list.Count < 2600; attempt++)
            {
                float u = (float)rnd.NextDouble(), w = (float)rnd.NextDouble();
                int x = (int)(u * ar), z = (int)(w * ar);
                int s = Surf(x, z);
                if (s != Grass && s != Lawn) continue;
                if (s == Lawn && rnd.NextDouble() > 0.3) continue;
                bool clearArea = true;
                const int R = 5; // 約 5 公尺內不能有路或建築
                for (int dz = -R; dz <= R && clearArea; dz += 1)
                    for (int dx = -R; dx <= R; dx += 1)
                    {
                        int k = Surf(x + dx, z + dz);
                        if (k != Grass && k != Lawn) { clearArea = false; break; }
                    }
                if (!clearArea) continue;
                float scale = 0.75f + (float)rnd.NextDouble() * 0.6f;
                list.Add(new TreeInstance
                {
                    position = new Vector3(u, 0, w),
                    prototypeIndex = 0,
                    widthScale = scale,
                    heightScale = scale * (0.9f + (float)rnd.NextDouble() * 0.25f),
                    rotation = (float)(rnd.NextDouble() * Mathf.PI * 2),
                    color = Color.Lerp(new Color(0.8f, 0.9f, 0.75f), Color.white, (float)rnd.NextDouble()),
                    lightmapColor = Color.white,
                });
            }
            return list.ToArray();
        }
    }
}
