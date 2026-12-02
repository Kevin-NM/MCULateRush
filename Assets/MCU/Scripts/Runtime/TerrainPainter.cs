using UnityEngine;

namespace MCU
{
    /// <summary>
    /// 執行時依 surface.bytes 為地形上色（草地、校園草坪、柏油路、步道、球場、停車場）。
    /// 不把混合貼圖存進 TerrainData，避免打包後場景資料損毀。
    /// </summary>
    [RequireComponent(typeof(Terrain))]
    public class TerrainPainter : MonoBehaviour
    {
        void Awake()
        {
            // 複製一份再上色，編輯器 Play 時不會改到 CampusTerrain.asset
            var t = GetComponent<Terrain>();
            var td = Instantiate(t.terrainData);
            t.terrainData = td;
            var col = GetComponent<TerrainCollider>();
            if (col) col.terrainData = td;
            Paint(td);
        }

        public static void Paint(TerrainData td)
        {
            var map = CampusMap.Data;
            int ar = map.alphaRes;
            int layers = td.terrainLayers.Length;
            if (td.alphamapResolution != ar) td.alphamapResolution = ar;
            var surf = CampusMap.LoadSurface();
            var alpha = new float[ar, ar, layers];
            const float w = 1f / 9f;
            for (int z = 0; z < ar; z++)
                for (int x = 0; x < ar; x++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int sz = Mathf.Clamp(z + dz, 0, ar - 1) * ar;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int sx = Mathf.Clamp(x + dx, 0, ar - 1);
                            alpha[z, x, Mathf.Min(layers - 1, surf[sz + sx])] += w;
                        }
                    }
            td.SetAlphamaps(0, 0, alpha);
        }
    }
}
