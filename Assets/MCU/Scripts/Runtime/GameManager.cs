using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MCU
{
    /// <summary>遊戲流程：標題 → 任務說明 → 奔跑 → 結算。執行期建立角色、同學、道具與介面。</summary>
    public class GameManager : MonoBehaviour
    {
        public const int LayerMinimap = 6, LayerLabels = 7;
        static readonly string[] WalkKinds = { "service", "pedestrian", "footway", "path", "steps", "residential", "unclassified", "living_street", "track" };

        [Header("由 CampusBuilder 指定")]
        public Material litTemplate;
        public Material transparentTemplate;
        public Light sun;

        enum State { Title, Brief, Play, Paused, Result }

        State state;
        PlayerController player;
        CameraRig rig;
        Camera mainCam;
        Minimap minimap;
        Hud hud;
        TargetMarker marker;
        Light flashlight;
        Transform dynamicRoot, labelRoot;
        readonly List<NpcWalker> npcs = new List<NpcWalker>();
        readonly List<Pickup> pickups = new List<Pickup>();
        readonly List<Vector3[]> walkPaths = new List<Vector3[]>();
        readonly List<float> walkWeights = new List<float>();

        int missionIndex;
        Mission mission;
        BuildingData fromB, toB;
        float timeLimit, timeLeft, briefTimer, bumpCooldown, routeTimer;
        int bellSeconds;
        List<Vector3> route = new List<Vector3>();
        int lastBeep;
        bool autopilot;
        WeatherSystem weather;
        bool lastNight;
        float lastHour = 9f;

        // 預設光線（白天）
        Color daySky, dayEquator, dayGround, dayFog;

        void Awake()
        {
            Mats.litTemplate = litTemplate;
            Mats.transparentTemplate = transparentTemplate;
            Application.targetFrameRate = 120;
            daySky = RenderSettings.ambientSkyColor;
            dayEquator = RenderSettings.ambientEquatorColor;
            dayGround = RenderSettings.ambientGroundColor;
            dayFog = RenderSettings.fogColor;
        }

        void Start()
        {
            dynamicRoot = new GameObject("Dynamic").transform;
            labelRoot = new GameObject("Labels").transform;

            mainCam = Camera.main;
            if (mainCam == null)
            {
                var cg = new GameObject("Main Camera") { tag = "MainCamera" };
                mainCam = cg.AddComponent<Camera>();
                cg.AddComponent<AudioListener>();
            }
            mainCam.cullingMask &= ~(1 << LayerMinimap);
            mainCam.farClipPlane = 1500;
            rig = mainCam.gameObject.GetComponent<CameraRig>();
            if (rig == null) rig = mainCam.gameObject.AddComponent<CameraRig>();

            var pgo = new GameObject("Player");
            pgo.layer = 2; // Ignore Raycast：鏡頭避牆時不要打到自己
            player = pgo.AddComponent<PlayerController>();
            foreach (Transform t in pgo.transform) Prims.SetLayer(t.gameObject, 2);
            player.cam = mainCam.transform;
            rig.target = player.transform;

            flashlight = new GameObject("Flashlight").AddComponent<Light>();
            flashlight.type = LightType.Spot;
            flashlight.transform.SetParent(player.transform, false);
            flashlight.transform.localPosition = new Vector3(0, 1.6f, 0.3f);
            flashlight.transform.localRotation = Quaternion.Euler(12, 0, 0);
            flashlight.range = 45;
            flashlight.spotAngle = 70;
            flashlight.intensity = 2.2f;
            flashlight.color = new Color(1f, 0.95f, 0.8f);
            flashlight.enabled = false;

            var d = CampusMap.Data;
            Vector3 campusCenter = Vector3.zero;
            for (int i = 0; i + 1 < d.campus.Length; i += 2) campusCenter += new Vector3(d.campus[i], 0, d.campus[i + 1]);
            campusCenter /= Mathf.Max(1, d.campus.Length / 2);
            campusCenter.y = CampusMap.GroundY(campusCenter);
            minimap = Minimap.Create(dynamicRoot, campusCenter);
            minimap.follow = player.transform;

            hud = gameObject.AddComponent<Hud>();
            hud.Build(minimap.rt);
            hud.onMissionPicked = StartMission;
            hud.onNext = () => StartMission(Mathf.Min(missionIndex + 1, Missions.All.Length - 1));
            hud.onRetry = () => StartMission(missionIndex);
            hud.onMenu = ShowTitle;
            hud.onResume = () => SetPaused(false);

            weather = gameObject.AddComponent<WeatherSystem>();
            weather.Init(mainCam, sun);
            weather.Changed += OnWeatherChanged;
            hud.SetWeather(weather.Headline, weather.Effects);

            marker = TargetMarker.Create(dynamicRoot);
            marker.gameObject.SetActive(false);

            BuildLabels();
            BuildWalkPaths();

            // 標題畫面背景：鏡頭繞著校園轉
            var spawn = CampusMap.Find("N");
            player.Teleport(spawn != null ? spawn.Entrance + Vector3.up * 0.1f : campusCenter + Vector3.up * 2, spawn != null ? spawn.Facing : Vector3.forward);
            ShowTitle();

            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-shotdir") StartCoroutine(AutoTest(args[i + 1]));
                else if (args[i] == "-autopilot") StartCoroutine(AutoPilot(args[i + 1]));
                else if (args[i] == "-weather") weather.SetManual(args[i + 1]);
                else if (args[i] == "-weathercheck") StartCoroutine(WeatherCheck(args[i + 1]));
                else if (args[i] == "-weathershots") StartCoroutine(WeatherShots(args[i + 1]));
        }

        void OnWeatherChanged()
        {
            SetLighting(lastNight, lastHour);
            hud.SetWeather(weather.Headline, weather.Effects);
            if (state == State.Play) hud.Toast(weather.Headline, 2f);
        }

        // ---------- 建築名稱看板 ----------
        void BuildLabels()
        {
            var font = Fonts.Main;
            var back = new Material(transparentTemplate ? transparentTemplate : new Material(Shader.Find("Sprites/Default")))
            {
                color = new Color(0.05f, 0.08f, 0.16f, 0.72f),
                renderQueue = 2990,
            };
            foreach (var b in CampusMap.Data.buildings)
            {
                if (!b.campus || !b.HasEntrance || string.IsNullOrEmpty(b.ShortName)) continue;
                if (b.name.Contains("廁所") || b.name.Contains("警衛")) continue;
                var c = b.Centroid;
                var go = new GameObject("Label_" + b.ShortName);
                go.transform.SetParent(labelRoot, false);
                go.transform.position = new Vector3(c.x, b.baseY + b.height + 5f, c.z);
                go.transform.localScale = Vector3.one * 3.4f;
                go.AddComponent<Billboard>();
                go.layer = LayerLabels;

                var tgo = new GameObject("Text");
                tgo.layer = LayerLabels;
                tgo.transform.SetParent(go.transform, false);
                var tm = tgo.AddComponent<TextMesh>();
                tm.font = font;
                tm.fontSize = 64;
                tm.characterSize = 0.06f;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                bool hasCode = !string.IsNullOrEmpty(b.code) && b.code.Length <= 3;
                tm.text = hasCode ? $"{b.code}樓\n{b.ShortName}" : b.ShortName;
                tm.color = new Color(1f, 0.93f, 0.7f);
                tgo.GetComponent<MeshRenderer>().sharedMaterial = font.material;

                int len = Mathf.Max(b.ShortName.Length, 2);
                var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(plate.GetComponent<Collider>());
                plate.layer = LayerLabels;
                plate.transform.SetParent(go.transform, false);
                plate.transform.localPosition = new Vector3(0, 0, 0.05f);
                plate.transform.localScale = new Vector3(len * 0.42f + 0.6f, hasCode ? 1.9f : 1.0f, 1);
                plate.GetComponent<Renderer>().sharedMaterial = back;
            }
        }

        void BuildWalkPaths()
        {
            foreach (var p in CampusMap.Data.paths)
            {
                if (Array.IndexOf(WalkKinds, p.kind) < 0) continue;
                var pts = new Vector3[p.pts.Length / 3];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vector3(p.pts[i * 3], p.pts[i * 3 + 1], p.pts[i * 3 + 2]);
                if (pts.Length < 2) continue;
                walkPaths.Add(pts);
                walkWeights.Add(PathGraph.Length(pts));
            }
        }

        // ---------- 流程 ----------
        void ShowTitle()
        {
            state = State.Title;
            Time.timeScale = 1;
            ClearDynamic();
            SetLighting(false, 9);
            hud.ShowTitle(true);
            hud.ShowPlay(false);
            hud.ShowBrief(false);
            hud.ShowResult(false);
            hud.ShowPause(false);
            player.controlEnabled = false;
            rig.look = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            marker.gameObject.SetActive(false);
            minimap.ClearRoute();
        }

        void StartMission(int index)
        {
            missionIndex = index;
            mission = Missions.All[index];
            fromB = CampusMap.Find(mission.from);
            toB = CampusMap.Find(mission.to);
            if (fromB == null || toB == null)
            {
                Debug.LogError($"找不到建築：{mission.from} / {mission.to}");
                return;
            }
            Time.timeScale = 1;
            ClearDynamic();

            int bellH = int.Parse(mission.bell.Substring(0, 2)), bellM = int.Parse(mission.bell.Substring(3, 2));
            bellSeconds = bellH * 3600 + bellM * 60;
            SetLighting(mission.night, bellH + bellM / 60f);

            Vector3 start = fromB.Entrance + fromB.Facing * 3.5f;
            start.y = CampusMap.GroundY(start) + 0.1f;
            player.Teleport(start, fromB.Facing);
            rig.SnapBehind();
            rig.pitch = 30f;

            route = CampusMap.Graph.FindPath(start, toB.Entrance);
            TrimRoute(start);
            float len = RouteLength(start);
            timeLimit = Mathf.Ceil(len / player.runSpeed * mission.factor * weather.TimeMul + 6f);
            timeLeft = timeLimit;
            minimap.SetRoute(Full(start), toB.Entrance);

            marker.gameObject.SetActive(true);
            marker.transform.position = toB.Entrance;

            SpawnNpcs(Mathf.RoundToInt((mission.night ? 18 : 55 + index * 8) * weather.NpcMul));
            SpawnPickups(start, len);

            hud.ShowTitle(false);
            hud.ShowResult(false);
            hud.ShowPause(false);
            hud.ShowPlay(true);
            hud.ShowBrief(true, mission, fromB.DisplayName, toB.DisplayName, timeLimit, $"{weather.Headline}　{weather.Effects}");
            hud.SetMapExpanded(false);
            minimap.expanded = false;
            UpdateHud();

            state = State.Brief;
            briefTimer = 3.99f;
            lastBeep = 4;
            player.controlEnabled = false;
            rig.look = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        /// <summary>玩家已經走過最近節點時，別再要他回頭去碰那個點。</summary>
        void TrimRoute(Vector3 pp)
        {
            while (route.Count > 1)
            {
                Vector3 a = route[0], b = route[1];
                a.y = b.y = pp.y;
                if (Vector3.Distance(pp, b) <= Vector3.Distance(a, b) + 0.5f) route.RemoveAt(0);
                else break;
            }
        }

        float RouteLength(Vector3 start)
        {
            if (route.Count == 0) return Vector3.Distance(start, toB.Entrance) * 1.4f;
            return Vector3.Distance(start, route[0]) + PathGraph.Length(route) + Vector3.Distance(route[route.Count - 1], toB.Entrance);
        }

        List<Vector3> Full(Vector3 start)
        {
            var l = new List<Vector3> { start };
            l.AddRange(route);
            l.Add(toB.Entrance);
            return l;
        }

        void ClearDynamic()
        {
            foreach (var n in npcs) if (n) Destroy(n.gameObject);
            foreach (var p in pickups) if (p) Destroy(p.gameObject);
            npcs.Clear();
            pickups.Clear();
        }

        void SpawnNpcs(int count)
        {
            float total = 0;
            foreach (var w in walkWeights) total += w;
            for (int i = 0; i < count; i++)
            {
                float r = UnityEngine.Random.value * total;
                int k = 0;
                while (k < walkWeights.Count - 1 && r > walkWeights[k]) r -= walkWeights[k++];
                var pts = walkPaths[k];
                var go = new GameObject("Student");
                go.transform.SetParent(dynamicRoot, false);
                var n = go.AddComponent<NpcWalker>();
                Color shirt = Color.HSVToRGB(UnityEngine.Random.value, UnityEngine.Random.Range(0.2f, 0.7f), UnityEngine.Random.Range(0.45f, 0.95f));
                Color pants = Color.HSVToRGB(0.6f, UnityEngine.Random.Range(0.1f, 0.5f), UnityEngine.Random.Range(0.15f, 0.5f));
                n.Init(pts, UnityEngine.Random.Range(0, pts.Length - 1), shirt, pants);
                if (weather.Wet && UnityEngine.Random.value < 0.85f)
                    n.AddUmbrella(Color.HSVToRGB(UnityEngine.Random.value, UnityEngine.Random.Range(0.3f, 0.8f), UnityEngine.Random.Range(0.35f, 0.95f)));
                go.transform.position = pts[0];
                npcs.Add(n);
            }
        }

        void SpawnPickups(Vector3 start, float len)
        {
            var full = Full(start);
            float total = PathGraph.Length(full);
            var plan = new List<(float f, PickupType t)>
            {
                (0.22f, PickupType.Coffee), (0.45f, PickupType.Breakfast), (0.63f, PickupType.Coffee), (0.82f, PickupType.Breakfast),
            };
            if (len > 160) plan.Add((0.38f, PickupType.Clock));
            if (len > 320) plan.Add((0.72f, PickupType.Clock));
            foreach (var (f, t) in plan)
            {
                var p = PointAlong(full, total * f);
                var side = UnityEngine.Random.insideUnitCircle * 4f;
                p += new Vector3(side.x, 0, side.y);
                p.y = CampusMap.GroundY(p);
                pickups.Add(Pickup.Create(t, p, dynamicRoot));
            }
            // 校園其他地方也撒一些，鼓勵抄捷徑
            var nodes = CampusMap.Graph.nodes;
            for (int i = 0; i < 14 && nodes.Count > 0; i++)
            {
                var p = nodes[UnityEngine.Random.Range(0, nodes.Count)];
                p.y = CampusMap.GroundY(p);
                pickups.Add(Pickup.Create(i % 3 == 0 ? PickupType.Breakfast : PickupType.Coffee, p, dynamicRoot));
            }
        }

        static Vector3 PointAlong(List<Vector3> pts, float dist)
        {
            for (int i = 1; i < pts.Count; i++)
            {
                float s = Vector3.Distance(pts[i - 1], pts[i]);
                if (dist <= s) return Vector3.Lerp(pts[i - 1], pts[i], s > 0 ? dist / s : 0);
                dist -= s;
            }
            return pts[pts.Count - 1];
        }

        void SetLighting(bool night, float hour)
        {
            lastNight = night;
            lastHour = hour;
            if (sun)
            {
                float elev = night ? 25f : Mathf.Lerp(15f, 62f, Mathf.Sin(Mathf.Clamp01((hour - 6f) / 12f) * Mathf.PI));
                sun.transform.rotation = Quaternion.Euler(elev, Mathf.Lerp(80f, 280f, Mathf.Clamp01((hour - 6f) / 12f)), 0);
                sun.intensity = night ? 0.12f : hour > 16.5f ? 0.9f : 1.15f;
                sun.color = night ? new Color(0.55f, 0.65f, 1f) : hour > 16.5f ? new Color(1f, 0.78f, 0.55f) : new Color(1f, 0.96f, 0.88f);
            }
            if (night)
            {
                RenderSettings.ambientSkyColor = new Color(0.08f, 0.1f, 0.2f);
                RenderSettings.ambientEquatorColor = new Color(0.06f, 0.07f, 0.12f);
                RenderSettings.ambientGroundColor = new Color(0.03f, 0.03f, 0.05f);
                RenderSettings.fogColor = new Color(0.03f, 0.05f, 0.1f);
                mainCam.clearFlags = CameraClearFlags.SolidColor;
                mainCam.backgroundColor = RenderSettings.fogColor;
            }
            else
            {
                RenderSettings.ambientSkyColor = daySky;
                RenderSettings.ambientEquatorColor = dayEquator;
                RenderSettings.ambientGroundColor = dayGround;
                RenderSettings.fogColor = hour > 16.5f ? new Color(0.85f, 0.72f, 0.62f) : dayFog;
                mainCam.clearFlags = CameraClearFlags.Skybox;
            }
            flashlight.enabled = night;
            if (weather) weather.ApplyAtmosphere(night);
        }

        // ---------- 每幀 ----------
        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F2) && state != State.Paused) weather.CycleManual();
            switch (state)
            {
                case State.Title:
                    // 標題畫面：鏡頭慢慢繞校園
                    rig.yaw += 6f * Time.deltaTime;
                    rig.pitch = 28f;
                    rig.distance = Mathf.Lerp(rig.distance, 14f, Time.deltaTime);
                    break;
                case State.Brief:
                    briefTimer -= Time.deltaTime;
                    int n = Mathf.CeilToInt(briefTimer - 1f);
                    if (n != lastBeep && n >= 1 && n <= 3)
                    {
                        lastBeep = n;
                        SoundFX.Play("beep");
                    }
                    hud.SetBriefCount(briefTimer > 1f ? n.ToString() : "衝！");
                    if (briefTimer <= 1f && player.controlEnabled == false)
                    {
                        player.controlEnabled = true;
                        SoundFX.Play("go");
                    }
                    if (briefTimer <= 0f)
                    {
                        hud.ShowBrief(false);
                        state = State.Play;
                    }
                    if (state == State.Brief && briefTimer <= 1f) Playing();
                    break;
                case State.Play:
                    Playing();
                    if (Input.GetKeyDown(KeyCode.Escape)) SetPaused(true);
                    break;
                case State.Paused:
                    if (Input.GetKeyDown(KeyCode.Escape)) SetPaused(false);
                    else if (Input.GetKeyDown(KeyCode.R)) StartMission(missionIndex);
                    break;
                case State.Result:
                    if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                    {
                        if (missionIndex < Missions.All.Length - 1 && PlayerPrefs.GetInt($"mcu_stars_{missionIndex}", 0) > 0) hud.onNext();
                        else StartMission(missionIndex);
                    }
                    else if (Input.GetKeyDown(KeyCode.R)) StartMission(missionIndex);
                    else if (Input.GetKeyDown(KeyCode.Escape)) ShowTitle();
                    break;
            }
        }

        void SetPaused(bool on)
        {
            if (state != State.Play && state != State.Paused) return;
            state = on ? State.Paused : State.Play;
            Time.timeScale = on ? 0 : 1;
            hud.ShowPause(on);
            Cursor.lockState = on ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = on;
        }

        void Playing()
        {
            float dt = Time.deltaTime;
            if (state == State.Play) timeLeft -= dt;

            if (Input.GetKeyDown(KeyCode.M))
            {
                minimap.expanded = !minimap.expanded;
                hud.SetMapExpanded(minimap.expanded);
            }
            if (Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0) && !minimap.expanded)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            Vector3 pp = player.transform.position;
            if (autopilot)
            {
                var path = Full(pp);
                Vector3 aim = path[path.Count - 1];
                for (int k = 1; k < path.Count; k++)
                {
                    var dd = path[k] - pp;
                    dd.y = 0;
                    if (dd.magnitude > 2f) { aim = path[k]; break; }
                }
                player.autoMove = aim - pp;
                player.autoSprint = player.stamina > 0.4f || player.boostTime > 0;
            }

            // 撞到同學
            bumpCooldown -= dt;
            if (bumpCooldown <= 0 && player.Speed > 2.6f)
            {
                foreach (var n in npcs)
                {
                    var d = pp - n.transform.position;
                    if (Mathf.Abs(d.y) < 1.5f && d.x * d.x + d.z * d.z < 0.85f * 0.85f)
                    {
                        player.Knockback(d.sqrMagnitude > 0.001f ? d : -player.transform.forward, player.Sprinting ? 1.0f : 0.6f);
                        n.Bumped(pp);
                        SoundFX.Play("bump", 0.8f);
                        hud.Toast(UnityEngine.Random.value < 0.5f ? "撞到同學了！「欸～小心點！」" : "撞到人了！「走路看路啦！」");
                        bumpCooldown = 1.2f;
                        break;
                    }
                }
            }

            // 道具
            for (int i = pickups.Count - 1; i >= 0; i--)
            {
                var p = pickups[i];
                var d = pp - p.transform.position;
                if (Mathf.Abs(d.y) < 2.2f && d.x * d.x + d.z * d.z < 1.6f * 1.6f)
                {
                    switch (p.type)
                    {
                        case PickupType.Coffee: player.boostTime = 7f; break;
                        case PickupType.Breakfast: player.stamina = 1f; break;
                        case PickupType.Clock: timeLeft += 8f; break;
                    }
                    SoundFX.Play("pickup");
                    hud.Toast(p.Label, 1.2f);
                    Destroy(p.gameObject);
                    pickups.RemoveAt(i);
                }
            }

            // 重新規劃路線（玩家可能抄近路）
            routeTimer -= dt;
            if (routeTimer <= 0)
            {
                routeTimer = 0.75f;
                route = CampusMap.Graph.FindPath(pp, toB.Entrance);
                TrimRoute(pp);
                minimap.SetRoute(Full(pp), toB.Entrance);
            }

            // 抵達
            var e = toB.Entrance - pp;
            if (state == State.Play && Mathf.Abs(e.y) < 5f && e.x * e.x + e.z * e.z < 4.5f * 4.5f)
            {
                Finish(true);
                return;
            }
            if (state == State.Play && timeLeft <= 0)
            {
                timeLeft = 0;
                Finish(false);
                return;
            }
            UpdateHud();
        }

        void UpdateHud()
        {
            Vector3 pp = player.transform.position;
            int clock = bellSeconds - Mathf.CeilToInt(timeLeft);
            string clockStr = $"{clock / 3600 % 24:00}:{clock / 60 % 60:00}:{clock % 60:00}";
            Color lc = timeLeft < 10 ? new Color(1f, 0.35f, 0.3f) : timeLeft < 25 ? new Color(1f, 0.7f, 0.25f) : new Color(1f, 0.85f, 0.35f);
            string left = $"距離{(mission.night ? "門禁" : "上課")}還有 {timeLeft:0.0} 秒";
            string mstr = $"{mission.period} {mission.bell}｜{mission.course} → {toB.DisplayName}";

            // 箭頭指向前方約 15 公尺的路線點
            Vector3 aim = toB.Entrance;
            var full = Full(pp);
            float acc = 0;
            for (int i = 1; i < full.Count; i++)
            {
                acc += Vector3.Distance(full[i - 1], full[i]);
                if (acc >= 15f)
                {
                    aim = full[i];
                    break;
                }
            }
            Vector3 camF = Vector3.ProjectOnPlane(mainCam.transform.forward, Vector3.up);
            Vector3 to = Vector3.ProjectOnPlane(aim - pp, Vector3.up);
            float ang = Vector3.SignedAngle(camF, to, Vector3.up);
            float remain = PathGraph.Length(full);
            string buff = "";
            if (player.boostTime > 0) buff += $"咖啡加速 {player.boostTime:0.0}s　";
            if (player.stunTime > 0) buff += "跌倒了…";
            hud.UpdatePlay(clockStr, left, lc, mstr, player.stamina, player.Exhausted, buff, ang, $"{toB.DisplayName}　{remain:0} m");
        }

        void Finish(bool win)
        {
            state = State.Result;
            player.controlEnabled = false;
            rig.look = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            hud.ShowBrief(false);
            minimap.expanded = false;
            hud.SetMapExpanded(false);

            if (win)
            {
                SoundFX.Play("bell", 0.7f);
                float r = timeLeft / timeLimit;
                string grade = r >= 0.3f ? "S" : r >= 0.18f ? "A" : r >= 0.07f ? "B" : "C";
                int stars = grade == "S" ? 3 : grade == "A" ? 2 : 1;
                int old = PlayerPrefs.GetInt($"mcu_stars_{missionIndex}", 0);
                if (stars > old) PlayerPrefs.SetInt($"mcu_stars_{missionIndex}", stars);
                float best = PlayerPrefs.GetFloat($"mcu_best_{missionIndex}", -1);
                bool record = timeLeft > best;
                if (record) PlayerPrefs.SetFloat($"mcu_best_{missionIndex}", timeLeft);
                PlayerPrefs.Save();
                string comment = grade switch
                {
                    "S" => "從容入座，還有時間買杯飲料。",
                    "A" => "坐下時老師剛好打開投影片。",
                    "B" => "喘著氣溜進教室，沒被發現。",
                    _ => "鐘聲響完的那一刻踏進門，好險！",
                };
                hud.ShowResult(true, true, $"準時抵達！ {grade}",
                    $"{new string('★', stars)}{new string('☆', 3 - stars)}\n剩餘 {timeLeft:0.0} 秒{(record ? "　<color=#8CFF6A>新紀錄！</color>" : "")}\n{comment}",
                    missionIndex < Missions.All.Length - 1);
            }
            else
            {
                SoundFX.Play("fail", 0.7f);
                var pp = player.transform.position;
                float remain = PathGraph.Length(Full(pp));
                hud.ShowResult(true, false, mission.night ? "門禁時間到了…" : "遲到了…",
                    (mission.night ? "宿舍大門已經關上，只好打電話拜託舍監。" : "老師已經點完名，被記遲到一次。") +
                    $"\n還差 {remain:0} 公尺。試試抄近路、把咖啡留給上坡用！",
                    false);
            }
        }

        // ---------- 自動截圖測試（-shotdir <資料夾>） ----------
        IEnumerator AutoTest(string dir)
        {
            Application.runInBackground = true;
            Directory.CreateDirectory(dir);
            var log = new List<string>();
            for (int i = 0; i < Missions.All.Length; i++)
            {
                var m = Missions.All[i];
                var a = CampusMap.Find(m.from);
                var b = CampusMap.Find(m.to);
                if (a == null || b == null)
                {
                    log.Add($"{i + 1} {m.course}: 找不到建築 {m.from}/{m.to}");
                    continue;
                }
                var r = CampusMap.Graph.FindPath(a.Entrance, b.Entrance);
                float len = r.Count == 0 ? -1 : PathGraph.Length(r);
                log.Add($"{i + 1} {m.course}: {a.DisplayName} -> {b.DisplayName} 路線 {len:0} m（{r.Count} 點）直線 {Vector3.Distance(a.Entrance, b.Entrance):0} m 時限 {Mathf.Ceil(len / player.runSpeed * m.factor + 6f)} s");
            }
            log.Add($"路網節點 {CampusMap.Graph.nodes.Count}");
            File.WriteAllLines(Path.Combine(dir, "missions.txt"), log);

            yield return new WaitForSeconds(2f);
            yield return Shot(dir, "1_title.png");
            StartMission(0);
            yield return new WaitForSeconds(1.5f);
            yield return Shot(dir, "2_brief.png");
            yield return new WaitForSeconds(3f);
            // 沿路線把玩家移到 40% 處
            var full = Full(player.transform.position);
            var p = PointAlong(full, PathGraph.Length(full) * 0.4f);
            p.y = CampusMap.GroundY(p) + 0.2f;
            var p2 = PointAlong(full, PathGraph.Length(full) * 0.45f);
            player.Teleport(p, p2 - p);
            rig.SnapBehind();
            yield return new WaitForSeconds(1.5f);
            yield return Shot(dir, "3_play.png");
            minimap.expanded = true;
            hud.SetMapExpanded(true);
            yield return new WaitForSeconds(1.5f);
            yield return Shot(dir, "4_map.png");
            minimap.expanded = false;
            hud.SetMapExpanded(false);
            var t = toB.Entrance;
            player.Teleport(t + Vector3.up * 0.3f, toB.Facing);
            yield return new WaitForSeconds(1f);
            yield return Shot(dir, "5_result.png");
            StartMission(7);
            yield return new WaitForSeconds(5f);
            yield return Shot(dir, "6_night.png");
            StartMission(4);
            yield return new WaitForSeconds(5f);
            rig.pitch = 35;
            rig.distance = 14;
            yield return new WaitForSeconds(1f);
            yield return Shot(dir, "7_slope.png");
            Application.Quit();
        }

        /// <summary>自動沿建議路線跑完每一關，記錄是否能在時限內抵達（-autopilot &lt;報告檔&gt;）。</summary>
        IEnumerator AutoPilot(string reportPath)
        {
            autopilot = true;
            Application.runInBackground = true; // 視窗失焦時不要暫停，否則測試時間會失真
            var log = new List<string>();
            yield return new WaitForSeconds(1f);
            for (int i = 0; i < Missions.All.Length; i++)
            {
                StartMission(i);
                Time.timeScale = 3f;
                // 這台機器的 D3D 幀時間戳不可靠，unscaledTime 可能跳動，改用實際時鐘
                var sw = System.Diagnostics.Stopwatch.StartNew();
                double lastLog = -10;
                while (state != State.Result && sw.Elapsed.TotalSeconds < 150)
                {
                    if (sw.Elapsed.TotalSeconds - lastLog > 3 && state == State.Play)
                    {
                        lastLog = sw.Elapsed.TotalSeconds;
                        var pp = player.transform.position;
                        var path = Full(pp);
                        string hitName = "-";
                        var dir = player.autoMove; dir.y = 0;
                        if (dir.sqrMagnitude > 0.01f && Physics.SphereCast(pp + Vector3.up * 0.9f, 0.3f, dir.normalized, out var hit, 2f, ~(1 << 2), QueryTriggerInteraction.Collide))
                            hitName = $"{hit.collider.name}/{hit.collider.GetType().Name}@{hit.point}";
                        log.Add($"   hit={hitName} dir={dir}");
                        log.Add($"   t={timeLimit - timeLeft:0.0} pos={pp} speed={player.Speed:0.0} stam={player.stamina:0.00} stun={player.stunTime:0.0} next={(path.Count > 1 ? path[1] : pp)} remain={PathGraph.Length(path):0}");
                        File.WriteAllLines(reportPath, log);
                    }
                    yield return null;
                }
                Time.timeScale = 1f;
                bool win = timeLeft > 0 && state == State.Result;
                log.Add($"{i + 1} {mission.course}: {(win ? "成功" : "失敗")} 狀態 {state} 用時 {sw.Elapsed.TotalSeconds:0} s 時限 {timeLimit:0} s 剩 {timeLeft:0.0} s 位置 {player.transform.position} 離終點 {Vector3.Distance(player.transform.position, toB.Entrance):0} m");
                File.WriteAllLines(reportPath, log);
                yield return new WaitForSeconds(0.5f);
            }
            player.autoMove = Vector3.zero;
            Application.Quit();
        }

        /// <summary>檢查天氣同步：等抓取結果，寫入報告後結束（-weathercheck &lt;報告檔&gt;，可在 batchmode 跑）。</summary>
        IEnumerator WeatherCheck(string reportPath)
        {
            Application.runInBackground = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (weather.Source == WeatherSystem.Src.Pending && sw.Elapsed.TotalSeconds < 20) yield return null;
            var log = new List<string>
            {
                $"來源 {weather.Source}　耗時 {sw.Elapsed.TotalSeconds:0.0} s　錯誤 {weather.LastError}",
                $"WMO 代碼 {weather.Code}　氣溫 {weather.TempC}　資料時間 {weather.UpdatedAt}　遊戲天氣 {weather.Kind}",
                weather.Headline,
                weather.Effects,
                $"跑速 ×{weather.SpeedMul}　時限 ×{weather.TimeMul}　體力消耗 ×{weather.StaminaMul}　同學 ×{weather.NpcMul}",
                $"霧 {RenderSettings.fogStartDistance:0}–{RenderSettings.fogEndDistance:0} m　陽光 {(sun ? sun.intensity : 0):0.00}",
            };
            foreach (var code in new[] { 0, 2, 3, 45, 53, 61, 63, 65, 81, 95, 99 })
                log.Add($"代碼 {code} → {WeatherSystem.FromCode(code)}");
            File.WriteAllLines(reportPath, log);
            Application.Quit();
        }

        /// <summary>每種天氣各拍一張（-weathershots &lt;資料夾&gt;，需要視窗模式）。</summary>
        IEnumerator WeatherShots(string dir)
        {
            Application.runInBackground = true;
            Directory.CreateDirectory(dir);
            yield return new WaitForSeconds(2f);
            weather.SetManual(WeatherKind.Rain);
            yield return new WaitForSeconds(1.5f);
            yield return Shot(dir, "wx_0_title_rain.png");
            StartMission(0);
            yield return new WaitForSeconds(4.5f);
            var full = Full(player.transform.position);
            var p = PointAlong(full, PathGraph.Length(full) * 0.4f);
            p.y = CampusMap.GroundY(p) + 0.2f;
            var p2 = PointAlong(full, PathGraph.Length(full) * 0.45f);
            player.Teleport(p, p2 - p);
            rig.SnapBehind();
            foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
            {
                weather.SetManual(k);
                timeLeft = timeLimit;
                yield return new WaitForSeconds(1.5f);
                yield return Shot(dir, $"wx_{(int)k + 1}_{k}.png");
                File.AppendAllText(Path.Combine(dir, "wx.txt"), $"{k}: {weather.RainDebug} cam={mainCam.transform.position} fog={RenderSettings.fogStartDistance:0}-{RenderSettings.fogEndDistance:0}\n");
            }
            StartMission(7);
            weather.SetManual(WeatherKind.Rain);
            yield return new WaitForSeconds(5f);
            yield return Shot(dir, "wx_7_night_rain.png");
            Application.Quit();
        }

        IEnumerator Shot(string dir, string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name));
            yield return null;
            yield return null;
        }
    }
}
