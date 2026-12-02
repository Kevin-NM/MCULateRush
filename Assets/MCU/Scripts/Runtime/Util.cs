using System.Collections.Generic;
using UnityEngine;

namespace MCU
{
    /// <summary>執行期材質快取。範本材質由場景建置器指定，確保 Shader 會被打包。</summary>
    public static class Mats
    {
        public static Material litTemplate, transparentTemplate;
        static readonly Dictionary<Color, Material> lit = new Dictionary<Color, Material>();
        static readonly Dictionary<Color, Material> clear = new Dictionary<Color, Material>();

        public static Material Lit(Color c)
        {
            if (lit.TryGetValue(c, out var m) && m) return m;
            m = litTemplate ? new Material(litTemplate) : new Material(Shader.Find("Standard"));
            m.color = c;
            m.SetFloat("_Glossiness", 0.15f);
            lit[c] = m;
            return m;
        }

        public static Material Glow(Color c)
        {
            if (clear.TryGetValue(c, out var m) && m) return m;
            m = transparentTemplate ? new Material(transparentTemplate) : new Material(Shader.Find("Sprites/Default"));
            m.color = c;
            m.renderQueue = 3100;
            clear[c] = m;
            return m;
        }
    }

    public static class Prims
    {
        public static GameObject Make(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(type);
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            return go;
        }

        public static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayer(t.gameObject, layer);
        }
    }

    public static class Fonts
    {
        static Font main;

        public static Font Main
        {
            get
            {
                if (main == null)
                {
                    main = Font.CreateDynamicFontFromOSFont(
                        new[] { "Microsoft JhengHei UI", "Microsoft JhengHei", "Microsoft YaHei", "PingFang TC", "Noto Sans CJK TC", "Arial Unicode MS", "Arial" }, 48);
                }
                return main;
            }
        }
    }

    public class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var c = Camera.main;
            if (c == null) return;
            transform.rotation = Quaternion.LookRotation(transform.position - c.transform.position);
        }
    }

    public class Spin : MonoBehaviour
    {
        public float speed = 90f, bob = 0.25f;
        Vector3 basePos;
        float phase;

        void Start()
        {
            basePos = transform.localPosition;
            phase = Random.value * 10f;
        }

        void Update()
        {
            transform.Rotate(0, speed * Time.deltaTime, 0, Space.World);
            transform.localPosition = basePos + Vector3.up * Mathf.Sin(Time.time * 2.5f + phase) * bob;
        }
    }

    /// <summary>程式產生的音效（鐘聲、拾取、碰撞、倒數）。</summary>
    public static class SoundFX
    {
        const int Rate = 44100;
        static AudioSource source;
        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

        static AudioSource Src
        {
            get
            {
                if (source == null)
                {
                    var go = new GameObject("SoundFX");
                    Object.DontDestroyOnLoad(go);
                    source = go.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                }
                return source;
            }
        }

        public static void Play(string name, float volume = 0.6f)
        {
            if (!clips.TryGetValue(name, out var c))
            {
                c = Build(name);
                clips[name] = c;
            }
            if (c != null) Src.PlayOneShot(c, volume);
        }

        static AudioClip Build(string name)
        {
            switch (name)
            {
                // 學校常見的西敏寺鐘聲（1793 年的公有領域曲調）
                case "bell": return Melody(new[] { 64, 60, 62, 55, -1, 55, 62, 64, 60 }, 0.55f, 1.6f);
                case "fail": return Melody(new[] { 60, 56, 53 }, 0.35f, 0.9f, 0.5f);
                case "pickup": return Melody(new[] { 76, 83 }, 0.07f, 0.25f, 0.4f);
                case "beep": return Melody(new[] { 81 }, 0.12f, 0.15f, 0.5f);
                case "go": return Melody(new[] { 88 }, 0.3f, 0.35f, 0.5f);
                case "bump": return Noise(0.18f);
                case "thunder": return Rumble(4f);
                default: return null;
            }
        }

        /// <summary>雷聲：開頭一聲脆響，接著低沉的隆隆聲慢慢消失。</summary>
        static AudioClip Rumble(float dur)
        {
            int len = (int)(dur * Rate);
            var d = new float[len];
            float lp = 0, lp2 = 0;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)Rate;
                float n = Random.Range(-1f, 1f);
                lp = Mathf.Lerp(lp, n, 0.02f);
                lp2 = Mathf.Lerp(lp2, lp, 0.05f);
                float crack = n * Mathf.Exp(-t * 14f) * 0.5f;
                float wobble = 0.65f + 0.35f * Mathf.Sin(t * 7.3f) * Mathf.Sin(t * 2.1f + 1f);
                float env = Mathf.Min(1, t * 30) * Mathf.Exp(-t * 0.9f);
                d[i] = Mathf.Clamp(crack + lp2 * 14f * wobble * env, -1f, 1f) * 0.8f;
            }
            var c = AudioClip.Create("thunder", len, 1, Rate, false);
            c.SetData(d, 0);
            return c;
        }

        /// <summary>雨聲循環：低通過的白噪音，頭尾交叉淡化避免接縫。</summary>
        public static AudioClip RainLoop()
        {
            const float dur = 3f, fade = 0.4f;
            int len = (int)(dur * Rate), f = (int)(fade * Rate);
            var raw = new float[len + f];
            float lp = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                lp = Mathf.Lerp(lp, Random.Range(-1f, 1f), 0.35f);
                // 偶爾的雨滴聲
                raw[i] = lp * 0.5f + (Random.value < 0.0008f ? Random.Range(-0.6f, 0.6f) : 0f);
            }
            var d = new float[len];
            for (int i = 0; i < len; i++) d[i] = raw[i];
            for (int i = 0; i < f; i++)
            {
                float w = i / (float)f;
                d[i] = raw[len + i] * (1 - w) + raw[i] * w;
            }
            var c = AudioClip.Create("rain", len, 1, Rate, false);
            c.SetData(d, 0);
            return c;
        }

        static AudioClip Melody(int[] notes, float step, float tail, float sharp = 0f)
        {
            int len = (int)((notes.Length * step + tail) * Rate);
            var d = new float[len];
            for (int n = 0; n < notes.Length; n++)
            {
                if (notes[n] < 0) continue;
                float f = 440f * Mathf.Pow(2, (notes[n] - 69) / 12f);
                int start = (int)(n * step * Rate);
                int dur = (int)((step + tail) * Rate);
                for (int i = 0; i < dur && start + i < len; i++)
                {
                    float t = i / (float)Rate;
                    float env = Mathf.Exp(-t * (2.2f + sharp * 10f)) * Mathf.Min(1, t * 200);
                    float s = Mathf.Sin(2 * Mathf.PI * f * t) * 0.6f + Mathf.Sin(2 * Mathf.PI * f * 2.01f * t) * 0.25f
                              + Mathf.Sin(2 * Mathf.PI * f * 3.02f * t) * 0.1f;
                    d[start + i] += s * env * 0.5f;
                }
            }
            var c = AudioClip.Create("melody", len, 1, Rate, false);
            c.SetData(d, 0);
            return c;
        }

        static AudioClip Noise(float dur)
        {
            int len = (int)(dur * Rate);
            var d = new float[len];
            float lp = 0;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)Rate;
                lp = Mathf.Lerp(lp, Random.Range(-1f, 1f), 0.08f);
                d[i] = (lp * 2.5f + Mathf.Sin(2 * Mathf.PI * 90 * t)) * Mathf.Exp(-t * 18f) * 0.6f;
            }
            var c = AudioClip.Create("noise", len, 1, Rate, false);
            c.SetData(d, 0);
            return c;
        }
    }
}
