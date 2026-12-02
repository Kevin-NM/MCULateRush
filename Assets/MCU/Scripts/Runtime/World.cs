using System.Collections.Generic;
using UnityEngine;

namespace MCU
{
    /// <summary>沿著 OSM 步道來回走的同學。玩家撞到會跌倒。</summary>
    public class NpcWalker : MonoBehaviour
    {
        public Vector3[] path;
        public float speed = 1.4f, side;
        int index;
        int dir = 1;
        float t;
        float stumble;
        Transform body;
        float phase;

        public void Init(Vector3[] pts, int start, Color shirt, Color pants)
        {
            path = pts;
            index = Mathf.Clamp(start, 0, pts.Length - 2);
            dir = Random.value < 0.5f ? 1 : -1;
            if (dir < 0) index = Mathf.Max(1, index);
            speed = Random.Range(1.0f, 1.8f);
            side = Random.Range(-1.4f, 1.4f);
            phase = Random.value * 10;
            body = new GameObject("Body").transform;
            body.SetParent(transform, false);
            Prims.Make(PrimitiveType.Capsule, body, new Vector3(0, 1.05f, 0), new Vector3(0.5f, 0.42f, 0.36f), Mats.Lit(shirt));
            Prims.Make(PrimitiveType.Cube, body, new Vector3(0, 0.42f, 0), new Vector3(0.36f, 0.84f, 0.26f), Mats.Lit(pants));
            Prims.Make(PrimitiveType.Sphere, body, new Vector3(0, 1.58f, 0), Vector3.one * 0.34f, Mats.Lit(new Color(0.96f, 0.8f, 0.66f)));
            if (Random.value < 0.35f)
                Prims.Make(PrimitiveType.Cube, body, new Vector3(0.3f, 1.0f, 0.1f), new Vector3(0.08f, 0.3f, 0.22f), Mats.Lit(Color.HSVToRGB(Random.value, 0.4f, 0.9f)));
        }

        /// <summary>下雨天撐傘。</summary>
        public void AddUmbrella(Color c)
        {
            var m = Mats.Lit(c);
            var pivot = new GameObject("Umbrella").transform;
            pivot.SetParent(body, false);
            pivot.localPosition = new Vector3(0.22f, 1.2f, 0.05f);
            pivot.localRotation = Quaternion.Euler(0, 0, -8f);
            Prims.Make(PrimitiveType.Cylinder, pivot, new Vector3(0, 0.45f, 0), new Vector3(0.03f, 0.45f, 0.03f), Mats.Lit(new Color(0.2f, 0.2f, 0.22f)));
            Prims.Make(PrimitiveType.Sphere, pivot, new Vector3(0, 0.95f, 0), new Vector3(1.15f, 0.32f, 1.15f), m);
        }

        public void Bumped(Vector3 from)
        {
            stumble = 0.8f;
            var d = transform.position - from;
            d.y = 0;
            transform.position += d.normalized * 0.4f;
        }

        void Update()
        {
            if (path == null || path.Length < 2) return;
            float dt = Time.deltaTime;
            if (stumble > 0)
            {
                stumble -= dt;
                body.localRotation = Quaternion.Euler(Mathf.Sin(stumble * 20) * 15, 0, 0);
                return;
            }
            int next = index + dir;
            if (next < 0 || next >= path.Length)
            {
                dir = -dir;
                next = index + dir;
            }
            Vector3 a = path[index], b = path[next];
            Vector3 seg = b - a;
            float len = Mathf.Max(0.01f, new Vector2(seg.x, seg.z).magnitude);
            t += speed * dt / len;
            if (t >= 1)
            {
                t = 0;
                index = next;
                return;
            }
            Vector3 fwd = new Vector3(seg.x, 0, seg.z) / len;
            Vector3 right = new Vector3(fwd.z, 0, -fwd.x);
            Vector3 p = Vector3.Lerp(a, b, t) + right * side;
            p.y = CampusMap.GroundY(p);
            transform.position = p;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(fwd), 6 * dt);
            phase += dt * speed * 5;
            body.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(phase) * 4);
            body.localPosition = new Vector3(0, Mathf.Abs(Mathf.Sin(phase)) * 0.05f, 0);
        }
    }

    public enum PickupType { Coffee, Breakfast, Clock }

    public class Pickup : MonoBehaviour
    {
        public PickupType type;

        public static Pickup Create(PickupType type, Vector3 pos, Transform parent)
        {
            var go = new GameObject("Pickup_" + type);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var p = go.AddComponent<Pickup>();
            p.type = type;
            var vis = new GameObject("Visual").transform;
            vis.SetParent(go.transform, false);
            vis.localPosition = Vector3.up * 1.0f;
            vis.gameObject.AddComponent<Spin>();
            switch (type)
            {
                case PickupType.Coffee:
                    Prims.Make(PrimitiveType.Cylinder, vis, Vector3.zero, new Vector3(0.45f, 0.32f, 0.45f), Mats.Lit(new Color(0.95f, 0.93f, 0.88f)));
                    Prims.Make(PrimitiveType.Cylinder, vis, new Vector3(0, 0.33f, 0), new Vector3(0.5f, 0.03f, 0.5f), Mats.Lit(new Color(0.35f, 0.2f, 0.1f)));
                    Prims.Make(PrimitiveType.Cylinder, vis, new Vector3(0, 0.05f, 0), new Vector3(0.47f, 0.1f, 0.47f), Mats.Lit(new Color(0.55f, 0.3f, 0.15f)));
                    break;
                case PickupType.Breakfast:
                    Prims.Make(PrimitiveType.Cube, vis, Vector3.zero, new Vector3(0.6f, 0.22f, 0.45f), Mats.Lit(new Color(0.95f, 0.78f, 0.4f)));
                    Prims.Make(PrimitiveType.Cube, vis, new Vector3(0, 0.12f, 0), new Vector3(0.55f, 0.05f, 0.4f), Mats.Lit(new Color(0.4f, 0.75f, 0.3f)));
                    break;
                case PickupType.Clock:
                    var face = Prims.Make(PrimitiveType.Cylinder, vis, Vector3.zero, new Vector3(0.7f, 0.06f, 0.7f), Mats.Lit(new Color(0.98f, 0.85f, 0.2f)));
                    face.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    var hand = Prims.Make(PrimitiveType.Cube, vis, new Vector3(0, 0.12f, -0.07f), new Vector3(0.05f, 0.25f, 0.05f), Mats.Lit(Color.black));
                    hand.transform.localRotation = Quaternion.identity;
                    break;
            }
            var glow = Prims.Make(PrimitiveType.Cylinder, go.transform, new Vector3(0, 0.05f, 0), new Vector3(1.4f, 0.02f, 1.4f),
                Mats.Glow(type == PickupType.Clock ? new Color(1f, 0.9f, 0.2f, 0.5f) : type == PickupType.Coffee ? new Color(1f, 0.6f, 0.3f, 0.45f) : new Color(0.5f, 1f, 0.4f, 0.45f)));
            glow.name = "Glow";
            return p;
        }

        public string Label => type switch
        {
            PickupType.Coffee => "咖啡！衝刺加速、不耗體力",
            PickupType.Breakfast => "早餐！體力全滿",
            _ => "時間 +8 秒",
        };
    }

    /// <summary>目的地光柱與地面圓圈。</summary>
    public class TargetMarker : MonoBehaviour
    {
        Transform beam, ring;

        public static TargetMarker Create(Transform parent)
        {
            var go = new GameObject("TargetMarker");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<TargetMarker>();
            m.beam = Prims.Make(PrimitiveType.Cylinder, go.transform, new Vector3(0, 40, 0), new Vector3(2.2f, 40, 2.2f), Mats.Glow(new Color(1f, 0.85f, 0.15f, 0.28f))).transform;
            m.ring = Prims.Make(PrimitiveType.Cylinder, go.transform, new Vector3(0, 0.08f, 0), new Vector3(7f, 0.03f, 7f), Mats.Glow(new Color(1f, 0.85f, 0.15f, 0.45f))).transform;
            return m;
        }

        void Update()
        {
            float s = 1 + Mathf.Sin(Time.time * 4) * 0.08f;
            ring.localScale = new Vector3(7f * s, 0.03f, 7f * s);
            beam.localScale = new Vector3(2.2f * (2 - s), 40, 2.2f * (2 - s));
        }
    }

    /// <summary>俯視小地圖（M 鍵放大成全校地圖）。</summary>
    public class Minimap : MonoBehaviour
    {
        public Camera cam;
        public RenderTexture rt;
        public Transform follow;
        public bool expanded;
        LineRenderer route;
        Transform playerIcon, targetIcon;
        Vector3 campusCenter;

        public static Minimap Create(Transform parent, Vector3 campusCenter)
        {
            var go = new GameObject("Minimap");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<Minimap>();
            m.campusCenter = campusCenter;
            m.rt = new RenderTexture(768, 768, 16) { name = "MinimapRT" };
            m.cam = go.AddComponent<Camera>();
            m.cam.orthographic = true;
            m.cam.orthographicSize = 70;
            m.cam.targetTexture = m.rt;
            m.cam.clearFlags = CameraClearFlags.SolidColor;
            m.cam.backgroundColor = new Color(0.25f, 0.35f, 0.25f);
            m.cam.cullingMask = ~(1 << GameManager.LayerLabels | 1 << 2);
            m.cam.farClipPlane = 600;
            m.cam.depth = -5;
            m.cam.allowHDR = false;
            m.transform.rotation = Quaternion.Euler(90, 0, 0);

            var lineGo = new GameObject("Route");
            lineGo.transform.SetParent(go.transform, false);
            lineGo.layer = GameManager.LayerMinimap;
            m.route = lineGo.AddComponent<LineRenderer>();
            m.route.useWorldSpace = true;
            m.route.widthMultiplier = 3.5f;
            m.route.sharedMaterial = Mats.Glow(new Color(0.2f, 0.85f, 1f, 1f));
            m.route.alignment = LineAlignment.TransformZ;
            lineGo.transform.rotation = Quaternion.Euler(90, 0, 0);
            m.route.numCapVertices = 2;
            m.route.numCornerVertices = 2;

            m.playerIcon = Prims.Make(PrimitiveType.Cube, go.transform, Vector3.zero, new Vector3(5, 0.5f, 5), Mats.Glow(new Color(1f, 0.25f, 0.2f, 1f))).transform;
            m.playerIcon.SetParent(null);
            Prims.SetLayer(m.playerIcon.gameObject, GameManager.LayerMinimap);
            m.targetIcon = Prims.Make(PrimitiveType.Cylinder, go.transform, Vector3.zero, new Vector3(14, 0.5f, 14), Mats.Glow(new Color(1f, 0.85f, 0.1f, 1f))).transform;
            m.targetIcon.SetParent(null);
            m.targetIcon.rotation = Quaternion.identity;
            Prims.SetLayer(m.targetIcon.gameObject, GameManager.LayerMinimap);
            return m;
        }

        public void SetRoute(List<Vector3> pts, Vector3 target)
        {
            route.positionCount = pts.Count;
            for (int i = 0; i < pts.Count; i++) route.SetPosition(i, pts[i] + Vector3.up * 40);
            targetIcon.position = target + Vector3.up * 45;
            targetIcon.gameObject.SetActive(true);
        }

        public void ClearRoute()
        {
            route.positionCount = 0;
            targetIcon.gameObject.SetActive(false);
        }

        bool fogWas;

        // 俯視相機距離遠，關掉霧才看得清楚
        void OnPreRender()
        {
            fogWas = RenderSettings.fog;
            RenderSettings.fog = false;
        }

        void OnPostRender() => RenderSettings.fog = fogWas;

        void LateUpdate()
        {
            if (!follow) return;
            Vector3 c = expanded ? campusCenter : follow.position;
            cam.orthographicSize = Mathf.Lerp(cam.orthographicSize, expanded ? 340 : 75, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
            transform.position = new Vector3(c.x, follow.position.y + 250, c.z);
            playerIcon.position = follow.position + Vector3.up * 50;
            playerIcon.rotation = Quaternion.Euler(0, follow.eulerAngles.y + 45, 0);
            float k = expanded ? 4.5f : 1f;
            playerIcon.localScale = new Vector3(5 * k, 0.5f, 5 * k);
            targetIcon.localScale = new Vector3(14 * k, 0.5f, 14 * k);
            route.widthMultiplier = expanded ? 9f : 3.5f;
        }
    }
}
