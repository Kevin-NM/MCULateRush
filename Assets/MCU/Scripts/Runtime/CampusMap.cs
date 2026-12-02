using System;
using System.Collections.Generic;
using UnityEngine;

namespace MCU
{
    [Serializable]
    public class MapData
    {
        public string source;
        public float[] size;
        public int heightRes;
        public int alphaRes;
        public float[] origin;
        public float elevationOffset;
        public float[] campus;
        public BuildingData[] buildings;
        public PathData[] paths;
        public PoiData[] pois;

        public Vector3 Size => new Vector3(size[0], size[1], size[2]);
    }

    [Serializable]
    public class BuildingData
    {
        public string id, name, code, kind;
        public bool campus;
        public float baseY, height;
        public float[] pts;
        public float[] entrance;
        public float[] facing;

        public bool HasEntrance => entrance != null && entrance.Length == 3;
        public Vector3 Entrance => new Vector3(entrance[0], entrance[1], entrance[2]);
        public Vector3 Facing => facing != null && facing.Length == 2 ? new Vector3(facing[0], 0, facing[1]) : Vector3.forward;

        /// <summary>去掉「(S樓)」之類的括號，只留建築名稱。</summary>
        public string ShortName
        {
            get
            {
                if (string.IsNullOrEmpty(name)) return "";
                int i = name.IndexOfAny(new[] { '(', '（' });
                return (i > 0 ? name.Substring(0, i) : name).Trim();
            }
        }

        /// <summary>例如「資管大樓（S樓）」。</summary>
        public string DisplayName
        {
            get
            {
                if (string.IsNullOrEmpty(code) || code.Length > 3) return ShortName;
                return $"{ShortName}（{code}樓）";
            }
        }

        public Vector2[] Footprint
        {
            get
            {
                var r = new Vector2[pts.Length / 2];
                for (int i = 0; i < r.Length; i++) r[i] = new Vector2(pts[i * 2], pts[i * 2 + 1]);
                return r;
            }
        }

        public Vector3 Centroid
        {
            get
            {
                var f = Footprint;
                Vector2 c = Vector2.zero;
                foreach (var p in f) c += p;
                c /= Mathf.Max(1, f.Length);
                return new Vector3(c.x, baseY, c.y);
            }
        }
    }

    [Serializable]
    public class PathData
    {
        public string kind, name;
        public float[] pts;
    }

    [Serializable]
    public class PoiData
    {
        public string name, kind;
        public float[] pos;
        public Vector3 Position => new Vector3(pos[0], pos[1], pos[2]);
    }

    /// <summary>載入 Tools/build_campus_data.py 產生的校園地圖資料。</summary>
    public static class CampusMap
    {
        static MapData data;
        static PathGraph graph;

        public static MapData Data
        {
            get
            {
                if (data == null)
                {
                    var ta = Resources.Load<TextAsset>("MapData/campus_map");
                    if (ta == null) throw new Exception("找不到 Resources/MapData/campus_map.json，請先執行 Tools/build_campus_data.py");
                    data = JsonUtility.FromJson<MapData>(ta.text);
                }
                return data;
            }
        }

        public static PathGraph Graph => graph ??= new PathGraph(Data);

        public static void ResetCache()
        {
            data = null;
            graph = null;
        }

        /// <summary>以棟別代碼（S、AA…）或名稱開頭尋找有入口的校園建築。</summary>
        public static BuildingData Find(string key)
        {
            foreach (var b in Data.buildings)
                if (b.HasEntrance && b.code == key) return b;
            foreach (var b in Data.buildings)
                if (b.HasEntrance && !string.IsNullOrEmpty(b.name) && b.name.StartsWith(key)) return b;
            return null;
        }

        public static float[] LoadHeights()
        {
            var bytes = Resources.Load<TextAsset>("MapData/height").bytes;
            var r = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, r, 0, r.Length * 4);
            return r;
        }

        public static byte[] LoadSurface() => Resources.Load<TextAsset>("MapData/surface").bytes;

        public static float GroundY(Vector3 p)
        {
            var t = Terrain.activeTerrain;
            if (t == null) return p.y;
            return t.SampleHeight(p) + t.transform.position.y;
        }
    }

    /// <summary>由 OSM 道路與步道組成的路網，用 A* 算出建議路線。</summary>
    public class PathGraph
    {
        public readonly List<Vector3> nodes = new List<Vector3>();
        public readonly List<List<int>> adj = new List<List<int>>();
        readonly Dictionary<Vector2Int, List<int>> grid = new Dictionary<Vector2Int, List<int>>();
        const float Cell = 6f;

        public PathGraph(MapData d)
        {
            foreach (var p in d.paths)
            {
                int prev = -1;
                for (int i = 0; i + 2 < p.pts.Length; i += 3)
                {
                    var v = new Vector3(p.pts[i], p.pts[i + 1], p.pts[i + 2]);
                    int n = GetOrAdd(v, 1.5f);
                    if (prev >= 0 && prev != n) Link(prev, n);
                    prev = n;
                }
            }
            // 把彼此很接近、但 OSM 沒接起來的端點連上
            for (int i = 0; i < nodes.Count; i++)
                foreach (int j in Neighbours(nodes[i], 3.5f))
                    if (j != i) Link(i, j);
            for (int pass = 0; pass < 4 && ConnectComponents(90f); pass++) { }
        }

        /// <summary>兩點之間是否有建築（MeshCollider）擋住。</summary>
        static bool BlockedByBuilding(Vector3 a, Vector3 b)
        {
            a += Vector3.up * 1.2f;
            b += Vector3.up * 1.2f;
            var d = b - a;
            foreach (var h in Physics.RaycastAll(a, d.normalized, d.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider is MeshCollider) return true;
            foreach (var h in Physics.RaycastAll(b, -d.normalized, d.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider is MeshCollider) return true;
            return false;
        }

        /// <summary>OSM 有些步道沒接上主路網，用最近的兩點補一條連線（等於穿過草地）。</summary>
        bool ConnectComponents(float maxGap)
        {
            var comp = new int[nodes.Count];
            for (int i = 0; i < comp.Length; i++) comp[i] = -1;
            var sizes = new List<int>();
            var stack = new Stack<int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                if (comp[i] >= 0) continue;
                int id = sizes.Count, size = 0;
                comp[i] = id;
                stack.Push(i);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    size++;
                    foreach (int n in adj[c])
                        if (comp[n] < 0) { comp[n] = id; stack.Push(n); }
                }
                sizes.Add(size);
            }
            if (sizes.Count <= 1) return false;
            int main = 0;
            for (int i = 1; i < sizes.Count; i++) if (sizes[i] > sizes[main]) main = i;
            bool linked = false;
            for (int c = 0; c < sizes.Count; c++)
            {
                if (c == main) continue;
                var cand = new List<(float d, int i, int j)>();
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (comp[i] != c) continue;
                    for (int j = 0; j < nodes.Count; j++)
                    {
                        if (comp[j] == c) continue;
                        float d = (nodes[i] - nodes[j]).sqrMagnitude;
                        if (d < maxGap * maxGap) cand.Add((d, i, j));
                    }
                }
                cand.Sort((x, y) => x.d.CompareTo(y.d));
                int bi = -1, bj = -1;
                for (int k = 0; k < cand.Count && k < 400; k++)
                    if (!BlockedByBuilding(nodes[cand[k].i], nodes[cand[k].j])) { bi = cand[k].i; bj = cand[k].j; break; }
                if (bi >= 0) { Link(bi, bj); linked = true; }
            }
            return linked;
        }

        static Vector2Int CellOf(Vector3 v) => new Vector2Int(Mathf.FloorToInt(v.x / Cell), Mathf.FloorToInt(v.z / Cell));

        IEnumerable<int> Neighbours(Vector3 v, float r)
        {
            var c = CellOf(v);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (grid.TryGetValue(new Vector2Int(c.x + dx, c.y + dz), out var l))
                        foreach (int i in l)
                        {
                            var n = nodes[i];
                            if ((n.x - v.x) * (n.x - v.x) + (n.z - v.z) * (n.z - v.z) <= r * r) yield return i;
                        }
        }

        int GetOrAdd(Vector3 v, float r)
        {
            foreach (int i in Neighbours(v, r)) return i;
            nodes.Add(v);
            adj.Add(new List<int>());
            var c = CellOf(v);
            if (!grid.TryGetValue(c, out var l)) grid[c] = l = new List<int>();
            l.Add(nodes.Count - 1);
            return nodes.Count - 1;
        }

        void Link(int a, int b)
        {
            if (!adj[a].Contains(b)) adj[a].Add(b);
            if (!adj[b].Contains(a)) adj[b].Add(a);
        }

        public int Nearest(Vector3 v)
        {
            int best = -1;
            float bd = float.MaxValue;
            for (int i = 0; i < nodes.Count; i++)
            {
                float d = (nodes[i].x - v.x) * (nodes[i].x - v.x) + (nodes[i].z - v.z) * (nodes[i].z - v.z);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        public List<Vector3> FindPath(Vector3 from, Vector3 to)
        {
            int s = Nearest(from), t = Nearest(to);
            var result = new List<Vector3>();
            if (s < 0 || t < 0) return result;
            var g = new float[nodes.Count];
            var came = new int[nodes.Count];
            var closed = new bool[nodes.Count];
            for (int i = 0; i < g.Length; i++) { g[i] = float.MaxValue; came[i] = -1; }
            var heap = new MinHeap();
            g[s] = 0;
            heap.Push(s, Vector3.Distance(nodes[s], nodes[t]));
            while (heap.Count > 0)
            {
                int cur = heap.Pop();
                if (closed[cur]) continue;
                if (cur == t) break;
                closed[cur] = true;
                foreach (int n in adj[cur])
                {
                    if (closed[n]) continue;
                    float ng = g[cur] + Vector3.Distance(nodes[cur], nodes[n]);
                    if (ng < g[n])
                    {
                        g[n] = ng;
                        came[n] = cur;
                        heap.Push(n, ng + Vector3.Distance(nodes[n], nodes[t]));
                    }
                }
            }
            if (s != t && came[t] < 0) return result; // 路網不連通
            for (int c = t; c >= 0; c = came[c]) result.Add(nodes[c]);
            result.Reverse();
            return result;
        }

        public static float Length(IList<Vector3> pts)
        {
            float l = 0;
            for (int i = 1; i < pts.Count; i++) l += Vector3.Distance(pts[i - 1], pts[i]);
            return l;
        }

        class MinHeap
        {
            readonly List<(int id, float k)> a = new List<(int, float)>();
            public int Count => a.Count;

            public void Push(int id, float k)
            {
                a.Add((id, k));
                int i = a.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (a[p].k <= a[i].k) break;
                    (a[p], a[i]) = (a[i], a[p]);
                    i = p;
                }
            }

            public int Pop()
            {
                int r = a[0].id;
                a[0] = a[a.Count - 1];
                a.RemoveAt(a.Count - 1);
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1, rr = l + 1, m = i;
                    if (l < a.Count && a[l].k < a[m].k) m = l;
                    if (rr < a.Count && a[rr].k < a[m].k) m = rr;
                    if (m == i) break;
                    (a[m], a[i]) = (a[i], a[m]);
                    i = m;
                }
                return r;
            }
        }
    }
}
