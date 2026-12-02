using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace MCU
{
    public enum WeatherKind { Clear, Cloudy, Fog, Drizzle, Rain, Thunder }

    /// <summary>
    /// 天氣同步：向 Open-Meteo（免金鑰，CC BY 4.0）查詢銘傳大學桃園校區（龜山）的即時天氣，
    /// 套用到天空、霧、陽光、雨、雷與跑步手感。只送出校區座標，不送任何玩家資料。
    /// 連不上網路時沿用上次成功的結果（PlayerPrefs），都沒有就當作晴天。F2 可手動切換。
    /// </summary>
    public class WeatherSystem : MonoBehaviour
    {
        // 校區中心（地圖範圍 24.9812–24.9902N, 121.3381–121.3480E 的中點）
        const string Url = "https://api.open-meteo.com/v1/forecast?latitude=24.9857&longitude=121.3430" +
                           "&current=temperature_2m,weather_code,precipitation,cloud_cover,wind_speed_10m&timezone=Asia%2FTaipei";
        const float RefreshSeconds = 600f;

        public enum Src { Pending, Live, Cached, Offline }

        public static WeatherSystem I { get; private set; }

        public WeatherKind Kind => manual >= 0 ? (WeatherKind)manual : liveKind;
        public bool Manual => manual >= 0;
        public Src Source { get; private set; } = Src.Pending;
        public float TempC { get; private set; } = float.NaN;
        public int Code { get; private set; } = -1;
        public string UpdatedAt { get; private set; } = "";
        public string LastError { get; private set; } = "";
        public event Action Changed;

        WeatherKind liveKind = WeatherKind.Clear;
        float liveIntensity, windMs;
        int manual = -1;
        bool hasCache;

        Camera cam;
        Light sun, flash;
        ParticleSystem rain;
        AudioSource rainAudio;
        Material sky;
        float skyExposure = 1.3f, skyThickness = 1f, skySun = 0.04f;
        Color skyTint = new Color(0.5f, 0.5f, 0.5f);
        float fogStart0, fogEnd0;
        float thunderTimer = 6f, flashTime;

        // ---------- 對遊戲的影響 ----------
        public bool Wet => Kind == WeatherKind.Drizzle || Kind == WeatherKind.Rain || Kind == WeatherKind.Thunder;

        /// <summary>路面濕滑時跑速打折。</summary>
        public float SpeedMul => Kind switch
        {
            WeatherKind.Drizzle => 0.97f,
            WeatherKind.Rain => 0.93f,
            WeatherKind.Thunder => 0.9f,
            _ => 1f,
        };

        /// <summary>時限補償略少於跑速損失，所以雨天還是比較難。</summary>
        public float TimeMul => Kind switch
        {
            WeatherKind.Drizzle => 1.02f,
            WeatherKind.Rain => 1.06f,
            WeatherKind.Thunder => 1.08f,
            WeatherKind.Fog => 1.03f,
            _ => 1f,
        };

        /// <summary>大熱天衝刺比較快沒力。</summary>
        public float StaminaMul => !Wet && !float.IsNaN(TempC) && TempC >= 30f ? 1.25f : 1f;

        /// <summary>下雨時多數人躲在室內。</summary>
        public float NpcMul => Wet ? 0.55f : 1f;

        public static float SpeedFactor => I ? I.SpeedMul : 1f;
        public static float StaminaFactor => I ? I.StaminaMul : 1f;

        // ---------- 文字 ----------
        public string KindName => Kind switch
        {
            WeatherKind.Clear => "晴",
            WeatherKind.Cloudy => "陰",
            WeatherKind.Fog => "起霧",
            WeatherKind.Drizzle => "毛毛雨",
            WeatherKind.Rain => "下雨",
            _ => "雷雨",
        };

        string Describe()
        {
            if (Manual) return KindName;
            return Code switch
            {
                0 => "晴朗",
                1 => "晴時多雲",
                2 => "多雲",
                3 => "陰天",
                45 or 48 => "起霧",
                51 or 53 or 55 or 56 or 57 => "毛毛雨",
                61 or 80 => "小雨",
                63 or 81 => "中雨",
                65 or 82 or 66 or 67 => "大雨",
                >= 71 and <= 77 or 85 or 86 => "雨雪",
                95 => "雷雨",
                96 or 99 => "雷雨夾冰雹",
                _ => KindName,
            };
        }

        string Temp => float.IsNaN(TempC) ? "" : $" {TempC:0}°C";

        /// <summary>介面上的第一行，例如「龜山即時天氣：小雨 18°C」。</summary>
        public string Headline
        {
            get
            {
                if (Manual) return $"天氣（手動）：{KindName}{Temp}";
                return Source switch
                {
                    Src.Pending => "龜山即時天氣：讀取中…",
                    Src.Live => $"龜山即時天氣：{Describe()}{Temp}",
                    Src.Cached => $"龜山天氣（離線紀錄）：{Describe()}{Temp}",
                    _ => "龜山即時天氣：連不上，先當晴天",
                };
            }
        }

        /// <summary>第二行：天氣對遊戲的影響。</summary>
        public string Effects
        {
            get
            {
                string s = Kind switch
                {
                    WeatherKind.Drizzle => "地面微濕：跑速 -3%，時限 +2%，同學少一些",
                    WeatherKind.Rain => "雨天路滑：跑速 -7%，時限 +6%，同學都躲雨",
                    WeatherKind.Thunder => "雷雨：跑速 -10%，時限 +8%，視線差",
                    WeatherKind.Fog => "濃霧：看不遠，時限 +3%，跟緊箭頭",
                    WeatherKind.Cloudy => "陰天：沒有影響",
                    _ => "好天氣：沒有影響",
                };
                if (StaminaMul > 1f) s = $"{TempC:0}°C 大熱天：衝刺耗體力 +25%";
                return s;
            }
        }

        // ---------- 初始化 ----------
        public void Init(Camera camera, Light sunLight)
        {
            I = this;
            cam = camera;
            sun = sunLight;
            fogStart0 = RenderSettings.fogStartDistance;
            fogEnd0 = RenderSettings.fogEndDistance;
            if (RenderSettings.skybox)
            {
                sky = new Material(RenderSettings.skybox);
                RenderSettings.skybox = sky;
                if (sky.HasProperty("_Exposure")) skyExposure = sky.GetFloat("_Exposure");
                if (sky.HasProperty("_AtmosphereThickness")) skyThickness = sky.GetFloat("_AtmosphereThickness");
                if (sky.HasProperty("_SunSize")) skySun = sky.GetFloat("_SunSize");
                if (sky.HasProperty("_SkyTint")) skyTint = sky.GetColor("_SkyTint");
            }

            flash = new GameObject("Lightning").AddComponent<Light>();
            flash.transform.SetParent(transform, false);
            flash.transform.rotation = Quaternion.Euler(70, 30, 0);
            flash.type = LightType.Directional;
            flash.shadows = LightShadows.None;
            flash.color = new Color(0.85f, 0.9f, 1f);
            flash.intensity = 0;
            flash.enabled = false;

            BuildRain();
            LoadCache();
            StartCoroutine(FetchLoop());
        }

        void BuildRain()
        {
            var go = new GameObject("Rain");
            go.transform.SetParent(transform, false);
            rain = go.AddComponent<ParticleSystem>();
            rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = rain.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = 1.3f;
            main.startSpeed = 0f;
            main.startSize = 0.03f;
            main.startColor = new Color(0.78f, 0.84f, 0.95f, 0.5f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 14000;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            // 執行期建立、又一開始沒有粒子時，自動剔除會把它當成看不到而暫停，永遠不會發射
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var vel = rain.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = 0f;
            vel.y = -24f;
            vel.z = 0f;

            var shape = rain.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(70f, 1f, 70f);
            shape.position = Vector3.zero;

            var emission = rain.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.05f;
            r.lengthScale = 1f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = Mats.Glow(Color.white);

            rainAudio = gameObject.AddComponent<AudioSource>();
            rainAudio.clip = SoundFX.RainLoop();
            rainAudio.loop = true;
            rainAudio.playOnAwake = false;
            rainAudio.volume = 0f;
        }

        // ---------- 抓取 ----------
        [Serializable] class Resp { public Cur current; }
        [Serializable] class Cur
        {
            public string time;
            public float temperature_2m;
            public int weather_code;
            public float precipitation;
            public float cloud_cover;
            public float wind_speed_10m;
        }

        IEnumerator FetchLoop()
        {
            while (true)
            {
                yield return Fetch();
                yield return new WaitForSecondsRealtime(RefreshSeconds);
            }
        }

        IEnumerator Fetch()
        {
            using (var req = UnityWebRequest.Get(Url))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();
                Resp r = null;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try { r = JsonUtility.FromJson<Resp>(req.downloadHandler.text); }
                    catch (Exception e) { LastError = e.Message; }
                    if (r?.current == null || string.IsNullOrEmpty(r.current.time))
                    {
                        if (string.IsNullOrEmpty(LastError)) LastError = "回應格式不對";
                        r = null;
                    }
                }
                else LastError = req.error;

                if (r != null)
                {
                    LastError = "";
                    string hhmm = r.current.time.Length >= 16 ? r.current.time.Substring(11, 5) : r.current.time;
                    SetLive(r.current.weather_code, r.current.temperature_2m, r.current.wind_speed_10m, hhmm, Src.Live);
                    PlayerPrefs.SetInt("mcu_wx_code", r.current.weather_code);
                    PlayerPrefs.SetFloat("mcu_wx_temp", r.current.temperature_2m);
                    PlayerPrefs.SetFloat("mcu_wx_wind", r.current.wind_speed_10m);
                    PlayerPrefs.SetString("mcu_wx_time", r.current.time.Replace('T', ' '));
                    PlayerPrefs.Save();
                }
                else
                {
                    Debug.LogWarning($"[MCU] 天氣同步失敗：{LastError}");
                    if (Source == Src.Pending)
                    {
                        Source = hasCache ? Src.Cached : Src.Offline;
                        Changed?.Invoke();
                    }
                }
            }
        }

        void LoadCache()
        {
            if (!PlayerPrefs.HasKey("mcu_wx_code")) return;
            hasCache = true;
            // 先用上次的天氣，抓到即時資料後會覆蓋
            SetLive(PlayerPrefs.GetInt("mcu_wx_code"), PlayerPrefs.GetFloat("mcu_wx_temp"), PlayerPrefs.GetFloat("mcu_wx_wind"),
                PlayerPrefs.GetString("mcu_wx_time", ""), Src.Cached, notify: false);
            Source = Src.Pending;
        }

        void SetLive(int code, float temp, float windKmh, string time, Src src, bool notify = true)
        {
            Code = code;
            TempC = temp;
            windMs = windKmh / 3.6f;
            UpdatedAt = time;
            (liveKind, liveIntensity) = FromCode(code);
            Source = src;
            if (notify) Changed?.Invoke();
        }

        /// <summary>WMO 天氣代碼 → 遊戲天氣與雨量（0–1）。</summary>
        public static (WeatherKind, float) FromCode(int code) => code switch
        {
            0 or 1 => (WeatherKind.Clear, 0f),
            2 or 3 => (WeatherKind.Cloudy, 0f),
            45 or 48 => (WeatherKind.Fog, 0f),
            >= 51 and <= 57 => (WeatherKind.Drizzle, 0.3f),
            61 or 80 => (WeatherKind.Rain, 0.55f),
            63 or 81 => (WeatherKind.Rain, 0.75f),
            65 or 82 or 66 or 67 => (WeatherKind.Rain, 1f),
            >= 71 and <= 77 or 85 or 86 => (WeatherKind.Rain, 0.6f),
            >= 95 => (WeatherKind.Thunder, 1f),
            _ => (WeatherKind.Cloudy, 0f),
        };

        /// <summary>F2：即時 → 晴 → 陰 → 霧 → 毛毛雨 → 雨 → 雷雨 → 即時。</summary>
        public void CycleManual()
        {
            manual++;
            if (manual > (int)WeatherKind.Thunder) manual = -1;
            Changed?.Invoke();
        }

        public void SetManual(string name)
        {
            manual = name.ToLowerInvariant() switch
            {
                "clear" or "sunny" => (int)WeatherKind.Clear,
                "cloudy" => (int)WeatherKind.Cloudy,
                "fog" => (int)WeatherKind.Fog,
                "drizzle" => (int)WeatherKind.Drizzle,
                "rain" => (int)WeatherKind.Rain,
                "thunder" or "storm" => (int)WeatherKind.Thunder,
                _ => -1,
            };
            Changed?.Invoke();
        }

        public void SetManual(WeatherKind k)
        {
            manual = (int)k;
            Changed?.Invoke();
        }

        public string RainDebug => rain
            ? $"雨 playing={rain.isPlaying} count={rain.particleCount} rate={rain.emission.rateOverTime.constant} pos={rain.transform.position} mat={rain.GetComponent<ParticleSystemRenderer>().sharedMaterial?.shader.name}"
            : "雨 null";

        float Intensity => Manual
            ? Kind switch { WeatherKind.Drizzle => 0.3f, WeatherKind.Rain => 0.75f, WeatherKind.Thunder => 1f, _ => 0f }
            : liveIntensity;

        // ---------- 畫面 ----------
        /// <summary>在白天／夜晚的基本光線設好之後呼叫，依天氣調暗、加霧、換天空。</summary>
        public void ApplyAtmosphere(bool night)
        {
            var k = Kind;
            float dim = k switch
            {
                WeatherKind.Cloudy => 0.6f,
                WeatherKind.Fog => 0.5f,
                WeatherKind.Drizzle => 0.5f,
                WeatherKind.Rain => 0.38f,
                WeatherKind.Thunder => 0.3f,
                _ => 1f,
            };
            float overcast = 1f - dim; // 0–0.7

            if (sun)
            {
                sun.intensity *= dim;
                sun.shadowStrength = Mathf.Lerp(0.75f, 0.12f, overcast / 0.7f);
            }

            Color grey = night ? new Color(0.05f, 0.06f, 0.08f) : new Color(0.52f, 0.55f, 0.58f);
            float g = overcast * (night ? 0.6f : 1.1f);
            RenderSettings.ambientSkyColor = Color.Lerp(RenderSettings.ambientSkyColor, grey * 1.1f, g);
            RenderSettings.ambientEquatorColor = Color.Lerp(RenderSettings.ambientEquatorColor, grey, g);
            RenderSettings.ambientGroundColor = Color.Lerp(RenderSettings.ambientGroundColor, grey * 0.55f, g);

            float fogMul = k switch
            {
                WeatherKind.Cloudy => 0.85f,
                WeatherKind.Fog => 0.1f,
                WeatherKind.Drizzle => 0.6f,
                WeatherKind.Rain => 0.45f,
                WeatherKind.Thunder => 0.38f,
                _ => 1f,
            };
            RenderSettings.fogStartDistance = k == WeatherKind.Fog ? 3f : fogStart0 * fogMul;
            RenderSettings.fogEndDistance = fogEnd0 * fogMul;
            Color fogGrey = night ? new Color(0.06f, 0.07f, 0.1f) : new Color(0.66f, 0.69f, 0.72f) * (0.55f + dim * 0.5f);
            RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, fogGrey, Mathf.Clamp01(overcast * 1.6f));

            if (sky)
            {
                if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", skyExposure * Mathf.Lerp(1f, 0.55f, overcast / 0.7f));
                if (sky.HasProperty("_SkyTint")) sky.SetColor("_SkyTint", Color.Lerp(skyTint, new Color(0.3f, 0.3f, 0.3f), overcast / 0.7f));
                if (sky.HasProperty("_AtmosphereThickness")) sky.SetFloat("_AtmosphereThickness", Mathf.Lerp(skyThickness, 0.45f, overcast / 0.7f));
                if (sky.HasProperty("_SunSize")) sky.SetFloat("_SunSize", k == WeatherKind.Clear ? skySun : 0f);
            }
            // 下雨或起霧時天空直接用霧色，遠方跟天空連成一片灰
            if (cam)
            {
                bool solid = night || k == WeatherKind.Fog || k == WeatherKind.Rain || k == WeatherKind.Thunder || k == WeatherKind.Drizzle;
                cam.clearFlags = solid ? CameraClearFlags.SolidColor : CameraClearFlags.Skybox;
                cam.backgroundColor = RenderSettings.fogColor;
            }

            float inten = Intensity;
            var emission = rain.emission;
            emission.rateOverTime = inten * 7000f;
            var vel = rain.velocityOverLifetime;
            vel.x = Mathf.Clamp(windMs, 0f, 12f) * 0.5f;
            vel.y = -24f;
            vel.z = 0f;
            if (inten > 0 && !rain.isPlaying) rain.Play();
            if (inten <= 0 && rain.isPlaying) rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            rainAudio.volume = inten * 0.45f;
            if (inten > 0 && !rainAudio.isPlaying) rainAudio.Play();
            if (inten <= 0 && rainAudio.isPlaying) rainAudio.Stop();
            thunderTimer = UnityEngine.Random.Range(3f, 8f);
        }

        void LateUpdate()
        {
            if (cam && rain)
            {
                // 雨跟著鏡頭，往前偏一點，讓畫面前方的雨比較密
                Vector3 f = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
                rain.transform.position = cam.transform.position + f * 12f + Vector3.up * 16f;
            }

            if (Kind == WeatherKind.Thunder && Time.timeScale > 0)
            {
                thunderTimer -= Time.deltaTime;
                if (thunderTimer <= 0)
                {
                    thunderTimer = UnityEngine.Random.Range(7f, 16f);
                    StartCoroutine(Lightning());
                }
            }
            if (flashTime > 0)
            {
                flashTime -= Time.deltaTime;
                if (flashTime <= 0) flash.enabled = false;
            }
        }

        IEnumerator Lightning()
        {
            // 閃兩下，再過一會兒打雷
            for (int i = 0; i < 2; i++)
            {
                flash.enabled = true;
                flash.intensity = UnityEngine.Random.Range(1.6f, 2.6f);
                flashTime = 0.09f;
                yield return new WaitForSeconds(UnityEngine.Random.Range(0.12f, 0.25f));
            }
            yield return new WaitForSeconds(UnityEngine.Random.Range(0.4f, 1.6f));
            SoundFX.Play("thunder", 0.9f);
        }
    }
}
