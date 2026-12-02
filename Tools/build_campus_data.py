"""把 OpenStreetMap 與 SRTM 高程資料轉成 Unity 用的校園地圖資料。

輸入：Tools/data/osm.json（Overpass 匯出）、Tools/data/elev.json（SRTM 30m 網格）
輸出：Assets/MCU/Resources/MapData/ 下的
  campus_map.json   建築、道路路徑、地標
  height.bytes      float32 高度圖（heightRes x heightRes，0..1，列 = 南→北）
  surface.bytes     uint8 地表種類圖（alphaRes x alphaRes，列 = 南→北）

座標：x = 東、z = 北，單位公尺，原點為高程網格西南角。
地圖資料 © OpenStreetMap contributors（ODbL）。
"""
import json
import math
import os

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from scipy.interpolate import RectBivariateSpline

ROOT = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(ROOT, "data")
OUT = os.path.join(ROOT, "..", "Assets", "MCU", "Resources", "MapData")

HEIGHT_RES = 513
ALPHA_RES = 1024
FLOOR_H = 3.5

# 地表種類索引（要與 C# CampusBuilder 的圖層順序一致）
GRASS, LAWN, ASPHALT, PAVING, COURT, PARKING = range(6)

ROAD_STYLE = {  # highway -> (寬度 m, 地表)
    "tertiary": (9, ASPHALT), "secondary": (10, ASPHALT), "primary": (11, ASPHALT),
    "unclassified": (7, ASPHALT), "residential": (6.5, ASPHALT), "living_street": (5, ASPHALT),
    "service": (5, ASPHALT), "track": (3.5, PAVING), "pedestrian": (5, PAVING),
    "footway": (3, PAVING), "path": (2.5, PAVING), "steps": (3, PAVING), "cycleway": (2.5, PAVING),
}
NPC_WALK_KINDS = {"service", "pedestrian", "footway", "path", "steps", "residential", "unclassified", "living_street", "track"}


def load():
    osm = json.load(open(os.path.join(DATA, "osm.json"), encoding="utf8"))
    elev = json.load(open(os.path.join(DATA, "elev.json"), encoding="utf8"))
    return osm, elev


class Proj:
    def __init__(self, elev):
        self.lat0, self.lat1 = elev["lat0"], elev["lat1"]
        self.lon0, self.lon1 = elev["lon0"], elev["lon1"]
        latc = math.radians((self.lat0 + self.lat1) / 2)
        self.mx = 111320.0 * math.cos(latc)
        self.mz = 110574.0
        self.W = (self.lon1 - self.lon0) * self.mx
        self.L = (self.lat1 - self.lat0) * self.mz

    def xz(self, lat, lon):
        return ((lon - self.lon0) * self.mx, (lat - self.lat0) * self.mz)


def ring_area(pts):
    a = 0.0
    for i in range(len(pts)):
        x1, z1 = pts[i]
        x2, z2 = pts[(i + 1) % len(pts)]
        a += x1 * z2 - x2 * z1
    return a / 2


def clean_ring(pts):
    if len(pts) > 1 and pts[0] == pts[-1]:
        pts = pts[:-1]
    out = []
    for p in pts:
        if not out or math.dist(out[-1], p) > 0.3:
            out.append(p)
    if ring_area(out) < 0:
        out.reverse()  # 統一為逆時針（由上往下看，x 右 z 上）
    return out


def point_in_poly(x, z, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        x1, z1 = poly[i]
        x2, z2 = poly[(i + 1) % n]
        if (z1 > z) != (z2 > z):
            xi = x1 + (z - z1) * (x2 - x1) / (z2 - z1)
            if x < xi:
                inside = not inside
    return inside


def building_levels(tags, name):
    if "building:levels" in tags:
        try:
            return max(1, int(float(tags["building:levels"])))
        except ValueError:
            pass
    b = tags.get("building", "yes")
    if name:
        if "警衛" in name or "廁所" in name:
            return 1
        if "餐廳" in name:
            return 2
        if "體育" in name:
            return 4
        if "便利" in name:
            return 1
        if "宿舍" in name:
            return 9
        if "行政" in name:
            return 7
    return {"dormitory": 9, "college": 6, "university": 6, "school": 4, "stadium": 4,
            "apartments": 8, "residential": 4, "industrial": 2, "retail": 1, "toilets": 1,
            "government": 3, "public": 3}.get(b, 3)


def main():
    osm, elev = load()
    pj = Proj(elev)
    W, L = pj.W, pj.L

    # ---------- 高度圖 ----------
    n = elev["n"]
    grid = np.array(elev["elev"], dtype=np.float64).reshape(n, n)  # [lat j][lon i]
    gz = np.linspace(0, L, n)
    gx = np.linspace(0, W, n)
    spline = RectBivariateSpline(gz, gx, grid, kx=3, ky=3)
    hz = np.linspace(0, L, HEIGHT_RES)
    hx = np.linspace(0, W, HEIGHT_RES)
    H = spline(hz, hx)
    H = ndimage.gaussian_filter(H, sigma=5)

    def to_hpx(x, z):
        return (x / W * (HEIGHT_RES - 1), z / L * (HEIGHT_RES - 1))

    def to_apx(x, z):
        return (x / W * ALPHA_RES, z / L * ALPHA_RES)

    def sample_h(x, z):
        px, pz = to_hpx(x, z)
        return float(ndimage.map_coordinates(H, [[pz], [px]], order=1, mode="nearest")[0])

    # ---------- 解析 OSM ----------
    campus_poly = None
    buildings, roads, areas, pois = [], [], [], []
    for e in osm["elements"]:
        t = e.get("tags", {})
        if e["type"] == "way" and t.get("amenity") == "university" and "銘傳" in t.get("name", ""):
            campus_poly = clean_ring([pj.xz(p["lat"], p["lon"]) for p in e["geometry"]])
    for e in osm["elements"]:
        t = e.get("tags", {})
        if e["type"] == "node":
            if "name" in t:
                x, z = pj.xz(e["lat"], e["lon"])
                if 0 < x < W and 0 < z < L:
                    pois.append({"name": t["name"], "x": x, "z": z,
                                 "kind": t.get("amenity") or t.get("historic") or t.get("shop") or t.get("highway") or ""})
            continue
        rings = []
        if e["type"] == "way" and "geometry" in e:
            rings = [[pj.xz(p["lat"], p["lon"]) for p in e["geometry"]]]
        elif e["type"] == "relation":
            rings = [[pj.xz(p["lat"], p["lon"]) for p in m["geometry"]]
                     for m in e.get("members", []) if m.get("role") == "outer" and "geometry" in m]
        for pts in rings:
            if not pts:
                continue
            if any(not (2 < x < W - 2 and 2 < z < L - 2) for x, z in pts):
                continue
            if "building" in t:
                ring = clean_ring(pts)
                if len(ring) >= 3 and abs(ring_area(ring)) > 8:
                    buildings.append({"tags": t, "ring": ring, "id": e["id"]})
            elif "highway" in t and t["highway"] in ROAD_STYLE and e["type"] == "way":
                roads.append({"kind": t["highway"], "name": t.get("name", ""), "pts": pts})
            elif t.get("leisure") in ("pitch", "track") or t.get("amenity") in ("parking", "motorcycle_parking"):
                kind = PARKING if "parking" in t.get("amenity", "") else COURT
                areas.append({"kind": kind, "ring": clean_ring(pts)})

    # ---------- 地表種類圖 ----------
    surf = Image.new("L", (ALPHA_RES, ALPHA_RES), GRASS)
    dr = ImageDraw.Draw(surf)
    if campus_poly:
        dr.polygon([to_apx(x, z) for x, z in campus_poly], fill=LAWN)
    for a in areas:
        dr.polygon([to_apx(x, z) for x, z in a["ring"]], fill=a["kind"])
    road_mask_img = Image.new("L", (HEIGHT_RES, HEIGHT_RES), 0)
    rdr = ImageDraw.Draw(road_mask_img)
    for r in sorted(roads, key=lambda r: ROAD_STYLE[r["kind"]][1] == ASPHALT):
        width, kind = ROAD_STYLE[r["kind"]]
        apts = [to_apx(x, z) for x, z in r["pts"]]
        wpx = max(1, round(width / W * ALPHA_RES))
        dr.line(apts, fill=kind, width=wpx, joint="curve")
        for p in apts:
            rr = wpx / 2
            dr.ellipse([p[0] - rr, p[1] - rr, p[0] + rr, p[1] + rr], fill=kind)
        rdr.line([to_hpx(x, z) for x, z in r["pts"]], fill=255,
                 width=max(1, round((width + 2) / W * (HEIGHT_RES - 1))))
    for b in buildings:
        dr.polygon([to_apx(x, z) for x, z in b["ring"]], fill=PAVING)

    # ---------- 道路整平 ----------
    road_mask = np.array(road_mask_img) > 0
    smooth = ndimage.gaussian_filter(H, sigma=3)
    soft = ndimage.gaussian_filter(road_mask.astype(np.float64), sigma=1.5)
    H = H * (1 - soft) + smooth * soft

    # ---------- 建築地基整平 ----------
    out_buildings = []
    fixed = np.zeros_like(H, dtype=bool)
    fixed_h = np.zeros_like(H)
    buildings.sort(key=lambda b: -abs(ring_area(b["ring"])))
    for b in buildings:
        t = b["tags"]
        name = t.get("name", "")
        ring = b["ring"]
        img = Image.new("L", (HEIGHT_RES, HEIGHT_RES), 0)
        ImageDraw.Draw(img).polygon([to_hpx(x, z) for x, z in ring], fill=255)
        m = np.array(img) > 0
        if not m.any():
            cx = sum(p[0] for p in ring) / len(ring)
            cz = sum(p[1] for p in ring) / len(ring)
            base = sample_h(cx, cz)
        else:
            base = float(np.median(H[m]))
            pad = ndimage.binary_dilation(m, iterations=3)
            ring_w = np.clip(ndimage.gaussian_filter(pad.astype(np.float64), sigma=4.0) * 1.6, 0, 1)
            ring_w = np.maximum(ring_w, pad.astype(np.float64))
            H = H * (1 - ring_w) + base * ring_w
            fixed |= pad
            fixed_h[pad] = base
        cx = sum(p[0] for p in ring) / len(ring)
        cz = sum(p[1] for p in ring) / len(ring)
        campus = bool(campus_poly and point_in_poly(cx, cz, campus_poly)) or ("樓" in name)
        if "世紀" in name:
            campus = False
        levels = building_levels(t, name)
        height = levels * FLOOR_H + (4 if t.get("building") == "stadium" or "體育" in name else 0)
        ref = t.get("ref", "")
        if not ref and "(" in name:
            ref = name.split("(")[-1].rstrip(")").replace("樓", "").strip()
        out_buildings.append({
            "id": str(b["id"]), "name": name, "code": ref, "kind": t.get("building", "yes"),
            "campus": campus, "baseY": base, "height": height,
            "pts": [round(v, 2) for x, z in ring for v in (x, z)],
        })

    # ---------- 坡度上限 ----------
    # 地基挖進山坡或架高時旁邊會出現陡壁（角色爬不上去）：
    # 建築與周圍平台固定，其餘地形高出鄰格太多就往下削、低太多就往上填，坡度不超過 35°
    cell = min(W, L) / (HEIGHT_RES - 1)
    max_step = cell * math.tan(math.radians(35))
    for it in range(3000):
        hi = ndimage.minimum_filter(H, size=3, mode="nearest") + max_step
        lo = ndimage.maximum_filter(H, size=3, mode="nearest") - max_step
        # 兩側都太陡（夾在高低之間）時取中間，讓坡面往外擴散
        new = np.where(lo <= hi, np.clip(H, lo, hi), (lo + hi) * 0.5)
        new[fixed] = fixed_h[fixed]
        delta = float(np.abs(new - H).max())
        H = new
        if delta < 1e-3:
            break
    print(f"slope limit: {it + 1} iterations")

    hmin = float(H.min()) - 2.0
    hmax = float(H.max())
    height_range = math.ceil(hmax - hmin + 10)
    for b in out_buildings:
        b["baseY"] = round(b["baseY"] - hmin, 2)

    def terrain_y(x, z):
        return sample_h(x, z) - hmin

    # ---------- 入口：建築邊上最接近步行路徑的點 ----------
    walk_pts = []
    for r in roads:
        pts = r["pts"]
        for i in range(len(pts) - 1):
            (x1, z1), (x2, z2) = pts[i], pts[i + 1]
            seg = math.dist(pts[i], pts[i + 1])
            steps = max(1, int(seg / 1.5))
            for k in range(steps + 1):
                walk_pts.append((x1 + (x2 - x1) * k / steps, z1 + (z2 - z1) * k / steps))
    walk = np.array(walk_pts)
    all_polys = [list(zip(ob["pts"][0::2], ob["pts"][1::2])) for ob in out_buildings]
    for b in out_buildings:
        if not (b["campus"] and b["name"]):
            continue
        ring = list(zip(b["pts"][0::2], b["pts"][1::2]))
        best = None
        for i in range(len(ring)):
            (x1, z1), (x2, z2) = ring[i], ring[(i + 1) % len(ring)]
            seg = math.dist(ring[i], ring[(i + 1) % len(ring)])
            steps = max(1, int(seg / 0.75))
            for k in range(1, steps):
                ex, ez = x1 + (x2 - x1) * k / steps, z1 + (z2 - z1) * k / steps
                # 逆時針多邊形的外側法線 = 邊方向右轉
                dx, dz = x2 - x1, z2 - z1
                ln = math.hypot(dx, dz)
                nx, nz = dz / ln, -dx / ln
                # 門外 10 公尺內不能有任何建築（排除凹字形建築的中庭、兩棟間的窄縫）
                if any(point_in_poly(ex + nx * t, ez + nz * t, poly)
                       for t in (1.0, 2.5, 4.0, 6.0, 8.0, 10.0) for poly in all_polys):
                    continue
                d = np.hypot(walk[:, 0] - ex, walk[:, 1] - ez)
                j = int(d.argmin())
                if best is None or d[j] < best[0]:
                    best = (float(d[j]), ex, ez, nx, nz)
        if best is None:
            print("  ! 找不到合適入口：", b["name"])
            continue
        _, ex, ez, nx, nz = best
        px, pz = ex + nx * 2.5, ez + nz * 2.5
        b["entrance"] = [round(px, 2), round(terrain_y(px, pz), 2), round(pz, 2)]
        b["facing"] = [round(nx, 3), round(nz, 3)]

    # ---------- 輸出 ----------
    os.makedirs(OUT, exist_ok=True)
    Hn = ((H - hmin) / height_range).astype("<f4")
    Hn.tofile(os.path.join(OUT, "height.bytes"))
    np.array(surf, dtype=np.uint8).tofile(os.path.join(OUT, "surface.bytes"))

    def dist_to_poly(x, z, poly):
        best = 1e9
        for i in range(len(poly)):
            (x1, z1), (x2, z2) = poly[i], poly[(i + 1) % len(poly)]
            dx, dz = x2 - x1, z2 - z1
            L2 = dx * dx + dz * dz
            t = 0 if L2 == 0 else max(0, min(1, ((x - x1) * dx + (z - z1) * dz) / L2))
            best = min(best, math.hypot(x - (x1 + dx * t), z - (z1 + dz * t)))
        return best

    poly_bounds = [(min(p[0] for p in poly), max(p[0] for p in poly), min(p[1] for p in poly), max(p[1] for p in poly), poly)
                   for poly in all_polys]

    def near_polys(x, z):
        return [b[4] for b in poly_bounds if b[0] - 2 < x < b[1] + 2 and b[2] - 2 < z < b[3] + 2]

    paths = []
    for r in roads:
        cx = sum(p[0] for p in r["pts"]) / len(r["pts"])
        cz = sum(p[1] for p in r["pts"]) / len(r["pts"])
        near_campus = campus_poly and (point_in_poly(cx, cz, campus_poly) or
                                       min(math.dist((cx, cz), p) for p in campus_poly) < 60)
        if near_campus:
            samples = []
            for i in range(len(r["pts"]) - 1):
                (x1, z1), (x2, z2) = r["pts"][i], r["pts"][i + 1]
                seg = math.dist(r["pts"][i], r["pts"][i + 1])
                steps = max(1, int(seg / 3))
                for k in range(steps):
                    samples.append((x1 + (x2 - x1) * k / steps, z1 + (z2 - z1) * k / steps))
            samples.append(tuple(r["pts"][-1]))
            # 切掉在建築內或貼著牆（1.2 m 內）的點：OSM 步道常會接進建築門口或穿過室內
            run = []
            for sp in samples + [None]:
                ok = sp is not None
                if ok:
                    x, z = sp
                    ok = not any(point_in_poly(x, z, poly) or dist_to_poly(x, z, poly) < 1.2 for poly in near_polys(x, z))
                if ok:
                    run += [round(x, 2), round(terrain_y(x, z), 2), round(z, 2)]
                else:
                    if len(run) >= 6:
                        paths.append({"kind": r["kind"], "name": r["name"], "pts": run})
                    run = []

    out_pois = []
    for p in pois:
        if p["kind"] in ("bus_stop",):
            continue
        if campus_poly and (point_in_poly(p["x"], p["z"], campus_poly)):
            out_pois.append({"name": p["name"], "kind": p["kind"],
                             "pos": [round(p["x"], 2), round(terrain_y(p["x"], p["z"]), 2), round(p["z"], 2)]})

    meta = {
        "source": "© OpenStreetMap contributors (ODbL); elevation: SRTM 30m via OpenTopoData",
        "size": [round(W, 2), height_range, round(L, 2)],
        "heightRes": HEIGHT_RES, "alphaRes": ALPHA_RES,
        "origin": [pj.lat0, pj.lon0], "elevationOffset": round(hmin, 2),
        "campus": [round(v, 2) for x, z in (campus_poly or []) for v in (x, z)],
        "buildings": out_buildings, "paths": paths, "pois": out_pois,
    }
    with open(os.path.join(OUT, "campus_map.json"), "w", encoding="utf8") as f:
        json.dump(meta, f, ensure_ascii=False, separators=(",", ":"))

    print(f"terrain {W:.0f} x {L:.0f} m, height range {height_range} m (offset {hmin:.1f})")
    print(f"buildings {len(out_buildings)} (campus {sum(b['campus'] for b in out_buildings)}), "
          f"paths {len(paths)}, pois {len(out_pois)}")
    for b in out_buildings:
        if b["campus"] and b["name"]:
            print(f"  {b['name']:<16} code={b['code']:<4} base={b['baseY']:6.1f} h={b['height']:5.1f} "
                  f"entrance={b.get('entrance')}")


if __name__ == "__main__":
    main()
