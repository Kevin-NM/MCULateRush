using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MCU
{
    /// <summary>用程式建立的 uGUI 介面：標題、任務說明、遊戲中 HUD、結算、暫停。</summary>
    public class Hud : MonoBehaviour
    {
        static readonly Color Ink = new Color(0.07f, 0.09f, 0.14f, 0.82f);
        static readonly Color Accent = new Color(1f, 0.78f, 0.18f);
        static readonly Color MCUBlue = new Color(0.16f, 0.32f, 0.62f);

        RectTransform root;
        GameObject titlePanel, briefPanel, playPanel, resultPanel, pausePanel;
        Text clockText, leftText, missionText, buffText, distText, arrowText, toastText, staminaLabel;
        Image staminaFill;
        RawImage minimapImage;
        RectTransform minimapFrame;
        Text briefTitle, briefBody, briefCount;
        Text weatherPlay, weatherTitle;
        Text resultTitle, resultBody, resultHint;
        Button resultNext;
        readonly List<Text> missionStars = new List<Text>();
        float toastTime;

        public Action<int> onMissionPicked;
        public Action onNext, onRetry, onMenu, onResume;

        public void Build(Texture minimapTexture)
        {
            var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            root = canvasGo.GetComponent<RectTransform>();

            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                es.transform.SetParent(transform, false);
            }

            BuildPlay(minimapTexture);
            BuildTitle();
            BuildBrief();
            BuildResult();
            BuildPause();
            toastText = Label(root, "", 44, Color.white, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.62f), new Vector2(0, 0), new Vector2(1400, 80));
            toastText.gameObject.SetActive(false);
        }

        // ---------- 共用元件 ----------
        static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Vector2? pivot = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = pivot ?? anchor;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            return r;
        }

        static RectTransform Stretch(Transform parent, string name)
        {
            var r = Rect(parent, name, Vector2.zero, Vector2.zero, Vector2.zero);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            return r;
        }

        static Image Panel(Transform parent, Color c, Vector2 anchor, Vector2 pos, Vector2 size, Vector2? pivot = null)
        {
            var r = Rect(parent, "Panel", anchor, pos, size, pivot);
            var img = r.gameObject.AddComponent<Image>();
            img.color = c;
            return img;
        }

        static Text Label(Transform parent, string text, int size, Color c, TextAnchor align, Vector2 anchor, Vector2 pos, Vector2 box, Vector2? pivot = null)
        {
            var r = Rect(parent, "Text", anchor, pos, box, pivot);
            var t = r.gameObject.AddComponent<Text>();
            t.font = Fonts.Main;
            t.text = text;
            t.fontSize = size;
            t.color = c;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            var sh = r.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0, 0, 0, 0.7f);
            sh.effectDistance = new Vector2(2, -2);
            return t;
        }

        static Button Btn(Transform parent, string text, int size, Vector2 anchor, Vector2 pos, Vector2 box, Color bg, Action click, out Text label)
        {
            var img = Panel(parent, bg, anchor, pos, box);
            var b = img.gameObject.AddComponent<Button>();
            var cb = b.colors;
            cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            b.colors = cb;
            b.onClick.AddListener(() => click());
            label = Label(img.transform, text, size, Color.white, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, box);
            return b;
        }

        // ---------- 遊戲中 ----------
        void BuildPlay(Texture mm)
        {
            playPanel = Stretch(root, "Play").gameObject;
            var top = Panel(playPanel.transform, Ink, new Vector2(0.5f, 1), new Vector2(0, -16), new Vector2(760, 168), new Vector2(0.5f, 1));
            clockText = Label(top.transform, "08:00:00", 64, Color.white, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -6), new Vector2(740, 80), new Vector2(0.5f, 1));
            leftText = Label(top.transform, "", 30, Accent, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -80), new Vector2(740, 40), new Vector2(0.5f, 1));
            missionText = Label(top.transform, "", 26, new Color(0.85f, 0.9f, 1f), TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -122), new Vector2(740, 40), new Vector2(0.5f, 1));

            arrowText = Label(playPanel.transform, "▲", 72, Accent, TextAnchor.MiddleCenter, new Vector2(0.5f, 1), new Vector2(0, -240), new Vector2(100, 100));
            distText = Label(playPanel.transform, "", 30, Color.white, TextAnchor.MiddleCenter, new Vector2(0.5f, 1), new Vector2(0, -305), new Vector2(400, 40));

            var bar = Panel(playPanel.transform, Ink, new Vector2(0, 0), new Vector2(30, 30), new Vector2(520, 120), new Vector2(0, 0));
            staminaLabel = Label(bar.transform, "體力", 26, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(18, -10), new Vector2(480, 36), new Vector2(0, 1));
            Panel(bar.transform, new Color(0, 0, 0, 0.6f), new Vector2(0, 1), new Vector2(18, -50), new Vector2(484, 26), new Vector2(0, 1));
            staminaFill = Panel(bar.transform, new Color(0.35f, 0.85f, 0.45f), new Vector2(0, 1), new Vector2(20, -52), new Vector2(480, 22), new Vector2(0, 1));
            buffText = Label(bar.transform, "", 24, Accent, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(18, -84), new Vector2(480, 34), new Vector2(0, 1));

            minimapFrame = Panel(playPanel.transform, Ink, new Vector2(1, 0), new Vector2(-30, 30), new Vector2(380, 420), new Vector2(1, 0)).rectTransform;
            var raw = Rect(minimapFrame, "Map", new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(364, 364), new Vector2(0.5f, 1));
            minimapImage = raw.gameObject.AddComponent<RawImage>();
            minimapImage.texture = mm;
            Label(minimapFrame, "M 放大地圖　Esc 暫停", 22, new Color(0.8f, 0.85f, 0.9f), TextAnchor.LowerCenter, new Vector2(0.5f, 0), new Vector2(0, 8), new Vector2(360, 34), new Vector2(0.5f, 0));

            var wx = Panel(playPanel.transform, Ink, new Vector2(0, 1), new Vector2(30, -16), new Vector2(520, 92), new Vector2(0, 1));
            weatherPlay = Label(wx.transform, "", 24, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(16, -10), new Vector2(495, 80), new Vector2(0, 1));

            Label(playPanel.transform, "WASD 移動　Shift／右鍵 衝刺　空白鍵 跳　滑鼠／Q E 轉鏡頭　F2 切換天氣", 22, new Color(1, 1, 1, 0.75f),
                TextAnchor.LowerCenter, new Vector2(0.5f, 0), new Vector2(0, 16), new Vector2(1000, 34), new Vector2(0.5f, 0));
            playPanel.SetActive(false);
        }

        public void SetMapExpanded(bool on)
        {
            if (on)
            {
                minimapFrame.anchorMin = minimapFrame.anchorMax = minimapFrame.pivot = new Vector2(0.5f, 0.5f);
                minimapFrame.anchoredPosition = new Vector2(0, -20);
                minimapFrame.sizeDelta = new Vector2(860, 916);
                ((RectTransform)minimapImage.transform).sizeDelta = new Vector2(844, 844);
            }
            else
            {
                minimapFrame.anchorMin = minimapFrame.anchorMax = minimapFrame.pivot = new Vector2(1, 0);
                minimapFrame.anchoredPosition = new Vector2(-30, 30);
                minimapFrame.sizeDelta = new Vector2(380, 420);
                ((RectTransform)minimapImage.transform).sizeDelta = new Vector2(364, 364);
            }
        }

        public void ShowPlay(bool on) => playPanel.SetActive(on);

        public void UpdatePlay(string clock, string left, Color leftColor, string mission, float stamina, bool exhausted, string buff, float arrowAngle, string dist)
        {
            clockText.text = clock;
            leftText.text = left;
            leftText.color = leftColor;
            missionText.text = mission;
            staminaFill.rectTransform.sizeDelta = new Vector2(480 * Mathf.Clamp01(stamina), 22);
            staminaFill.color = exhausted ? new Color(0.9f, 0.3f, 0.25f) : stamina < 0.3f ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.35f, 0.85f, 0.45f);
            staminaLabel.text = exhausted ? "體力（喘不過氣，先慢慢跑）" : "體力";
            buffText.text = buff;
            arrowText.rectTransform.localRotation = Quaternion.Euler(0, 0, -arrowAngle);
            distText.text = dist;
        }

        public void Toast(string msg, float seconds = 1.6f)
        {
            toastText.text = msg;
            toastText.gameObject.SetActive(true);
            toastTime = seconds;
        }

        void Update()
        {
            if (toastTime > 0)
            {
                toastTime -= Time.unscaledDeltaTime;
                if (toastTime <= 0) toastText.gameObject.SetActive(false);
            }
        }

        // ---------- 標題 ----------
        void BuildTitle()
        {
            titlePanel = Stretch(root, "Title").gameObject;
            var bg = titlePanel.AddComponent<Image>();
            bg.color = new Color(0.04f, 0.06f, 0.12f, 0.55f);

            var left = Rect(titlePanel.transform, "Left", new Vector2(0, 0.5f), new Vector2(110, 40), new Vector2(760, 820), new Vector2(0, 0.5f));
            Label(left, "銘傳遲到大作戰", 104, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), Vector2.zero, new Vector2(760, 130), new Vector2(0, 1));
            Label(left, "MCU LATE RUSH　｜　桃園校區（龜山）", 34, Accent, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(4, -140), new Vector2(760, 50), new Vector2(0, 1));
            Label(left,
                "上課鐘快響了！從宿舍、餐廳一路衝到教室，\n在山坡校園裡抄近路、閃人潮，準時趕上每一堂課。\n\n" +
                "<color=#FFD24A>WASD</color> 移動　<color=#FFD24A>Shift／滑鼠右鍵</color> 衝刺（耗體力）\n" +
                "<color=#FFD24A>空白鍵</color> 跳　<color=#FFD24A>滑鼠／Q E</color> 轉鏡頭　<color=#FFD24A>M</color> 全校地圖\n\n" +
                "<color=#FF9A4A>咖啡</color>：衝刺加速、不耗體力　<color=#8CFF6A>早餐</color>：體力全滿　<color=#FFE14A>時鐘</color>：+8 秒\n" +
                "上坡會變慢，撞到同學會跌倒。跟著黃色箭頭和地圖上的藍線走。",
                28, new Color(0.9f, 0.93f, 1f), TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(4, -230), new Vector2(760, 420), new Vector2(0, 1));
            weatherTitle = Label(left, "", 26, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), new Vector2(4, -640), new Vector2(760, 80), new Vector2(0, 1));
            Label(left, "地圖資料 © OpenStreetMap contributors（ODbL）・地形 SRTM・天氣 Open-Meteo.com（CC BY 4.0）\n非官方作品，僅供課堂作業使用。",
                20, new Color(1, 1, 1, 0.55f), TextAnchor.LowerLeft, new Vector2(0, 0), new Vector2(4, 0), new Vector2(760, 60), new Vector2(0, 0));

            var list = Rect(titlePanel.transform, "Missions", new Vector2(1, 0.5f), new Vector2(-110, 0), new Vector2(820, 900), new Vector2(1, 0.5f));
            Label(list, "選擇關卡", 40, Color.white, TextAnchor.UpperLeft, new Vector2(0, 1), Vector2.zero, new Vector2(800, 56), new Vector2(0, 1));
            for (int i = 0; i < Missions.All.Length; i++)
            {
                var m = Missions.All[i];
                int idx = i;
                var fromB = CampusMap.Find(m.from);
                var toB = CampusMap.Find(m.to);
                string route = $"{Short(fromB)} → {Short(toB)}";
                var b = Btn(list, "", 26, new Vector2(0, 1), new Vector2(0, -70 - i * 102), new Vector2(820, 92),
                    m.night ? new Color(0.12f, 0.12f, 0.3f, 0.92f) : new Color(MCUBlue.r, MCUBlue.g, MCUBlue.b, 0.92f), () => onMissionPicked?.Invoke(idx), out var lbl);
                ((RectTransform)b.transform).pivot = new Vector2(0, 1);
                ((RectTransform)b.transform).anchoredPosition = new Vector2(0, -70 - i * 102);
                lbl.alignment = TextAnchor.MiddleLeft;
                lbl.rectTransform.sizeDelta = new Vector2(780, 92);
                lbl.text = $"  <size=34><b>{i + 1}</b></size>　<color=#FFD24A>{m.period} {m.bell}</color>　{m.course}\n      <size=22><color=#C8D4F0>{route}</color></size>";
                var stars = Label(b.transform, "", 34, Accent, TextAnchor.MiddleRight, new Vector2(1, 0.5f), new Vector2(-20, 0), new Vector2(200, 60), new Vector2(1, 0.5f));
                missionStars.Add(stars);
            }
            titlePanel.SetActive(false);
        }

        static string Short(BuildingData b) => b == null ? "?" : b.DisplayName;

        public void ShowTitle(bool on)
        {
            titlePanel.SetActive(on);
            if (!on) return;
            for (int i = 0; i < missionStars.Count; i++)
            {
                int s = PlayerPrefs.GetInt($"mcu_stars_{i}", 0);
                float best = PlayerPrefs.GetFloat($"mcu_best_{i}", -1);
                missionStars[i].text = (s > 0 ? new string('★', s) + new string('☆', 3 - s) : "☆☆☆") +
                                       (best >= 0 ? $"\n<size=20>剩 {best:0.0} 秒</size>" : "");
            }
        }

        // ---------- 任務說明 ----------
        void BuildBrief()
        {
            briefPanel = Stretch(root, "Brief").gameObject;
            var p = Panel(briefPanel.transform, Ink, new Vector2(0.5f, 0.5f), new Vector2(0, 60), new Vector2(1100, 420));
            briefTitle = Label(p.transform, "", 56, Color.white, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -30), new Vector2(1060, 80), new Vector2(0.5f, 1));
            briefBody = Label(p.transform, "", 30, new Color(0.88f, 0.92f, 1f), TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -130), new Vector2(1000, 180), new Vector2(0.5f, 1));
            briefCount = Label(p.transform, "", 90, Accent, TextAnchor.LowerCenter, new Vector2(0.5f, 0), new Vector2(0, 20), new Vector2(400, 110), new Vector2(0.5f, 0));
            briefPanel.SetActive(false);
        }

        public void ShowBrief(bool on, Mission m = null, string from = "", string to = "", float limit = 0, string weather = "")
        {
            briefPanel.SetActive(on);
            if (!on || m == null) return;
            briefTitle.text = $"{m.period}　{m.course}";
            briefBody.text = $"{m.story}\n\n<color=#FFD24A>{from}</color>  →  <color=#FFD24A>{to}</color>\n{m.bell} 前抵達，時限 {limit:0} 秒" +
                             (string.IsNullOrEmpty(weather) ? "" : $"\n<size=24><color=#9FD0FF>{weather}</color></size>");
        }

        /// <summary>天氣顯示：標題畫面與遊戲中左上角。</summary>
        public void SetWeather(string headline, string effects)
        {
            weatherPlay.text = $"{headline}\n<size=21><color=#9FD0FF>{effects}</color></size>";
            weatherTitle.text = $"<color=#9FD0FF>{headline}</color>\n<size=22><color=#C8D4F0>{effects}　｜　F2 切換天氣</color></size>";
        }

        public void SetBriefCount(string s) => briefCount.text = s;

        // ---------- 結算 ----------
        void BuildResult()
        {
            resultPanel = Stretch(root, "Result").gameObject;
            var bg = resultPanel.AddComponent<Image>();
            bg.color = new Color(0, 0, 0, 0.45f);
            var p = Panel(resultPanel.transform, Ink, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1000, 560));
            resultTitle = Label(p.transform, "", 80, Accent, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -36), new Vector2(960, 110), new Vector2(0.5f, 1));
            resultBody = Label(p.transform, "", 32, Color.white, TextAnchor.UpperCenter, new Vector2(0.5f, 1), new Vector2(0, -160), new Vector2(940, 220), new Vector2(0.5f, 1));
            resultNext = Btn(p.transform, "下一關（Enter）", 30, new Vector2(0.5f, 0), new Vector2(-300, 50), new Vector2(270, 76), new Color(0.2f, 0.55f, 0.3f), () => onNext?.Invoke(), out _);
            ((RectTransform)resultNext.transform).pivot = new Vector2(0.5f, 0);
            var retry = Btn(p.transform, "再跑一次（R）", 30, new Vector2(0.5f, 0), new Vector2(0, 50), new Vector2(270, 76), MCUBlue, () => onRetry?.Invoke(), out _);
            ((RectTransform)retry.transform).pivot = new Vector2(0.5f, 0);
            var menu = Btn(p.transform, "選單（Esc）", 30, new Vector2(0.5f, 0), new Vector2(300, 50), new Vector2(270, 76), new Color(0.35f, 0.35f, 0.4f), () => onMenu?.Invoke(), out _);
            ((RectTransform)menu.transform).pivot = new Vector2(0.5f, 0);
            resultHint = Label(p.transform, "", 22, new Color(1, 1, 1, 0.6f), TextAnchor.LowerCenter, new Vector2(0.5f, 0), new Vector2(0, 8), new Vector2(940, 34), new Vector2(0.5f, 0));
            resultPanel.SetActive(false);
        }

        public void ShowResult(bool on, bool win = false, string title = "", string body = "", bool hasNext = false)
        {
            resultPanel.SetActive(on);
            if (!on) return;
            resultTitle.text = title;
            resultTitle.color = win ? Accent : new Color(1f, 0.45f, 0.4f);
            resultBody.text = body;
            resultNext.gameObject.SetActive(hasNext);
            resultHint.text = "";
        }

        // ---------- 暫停 ----------
        void BuildPause()
        {
            pausePanel = Stretch(root, "Pause").gameObject;
            var bg = pausePanel.AddComponent<Image>();
            bg.color = new Color(0, 0, 0, 0.5f);
            Label(pausePanel.transform, "暫停", 80, Color.white, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0, 160), new Vector2(600, 120));
            Btn(pausePanel.transform, "繼續（Esc）", 32, new Vector2(0.5f, 0.5f), new Vector2(0, 20), new Vector2(360, 84), MCUBlue, () => onResume?.Invoke(), out _);
            Btn(pausePanel.transform, "重新開始（R）", 32, new Vector2(0.5f, 0.5f), new Vector2(0, -80), new Vector2(360, 84), new Color(0.2f, 0.55f, 0.3f), () => onRetry?.Invoke(), out _);
            Btn(pausePanel.transform, "回到選單", 32, new Vector2(0.5f, 0.5f), new Vector2(0, -180), new Vector2(360, 84), new Color(0.35f, 0.35f, 0.4f), () => onMenu?.Invoke(), out _);
            pausePanel.SetActive(false);
        }

        public void ShowPause(bool on) => pausePanel.SetActive(on);
    }
}
