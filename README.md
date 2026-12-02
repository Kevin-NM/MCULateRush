# 銘傳遲到大作戰（MCU Late Rush）

以**銘傳大學桃園校區（龜山）**真實地圖製作的 3D 跑酷趕課遊戲（Unity 6，課堂作業）。
上課鐘快響了，從宿舍、餐廳一路衝到教室，在山坡校園裡抄近路、閃人潮，準時趕上每一堂課。

> 非官方作品，僅供課堂作業使用。

## 遊玩

- 直接執行：`Build/Windows/MCULateRush.exe`（需先建置，見下方）
- 在 Unity 中：用 Unity **6000.3.27f1** 開啟本資料夾，打開 `Assets/MCU/Scenes/Campus.unity` 後按 Play

| 操作 | 按鍵 |
|---|---|
| 移動 | WASD／方向鍵 |
| 衝刺（耗體力） | Shift 或滑鼠右鍵 |
| 跳 | 空白鍵 |
| 轉鏡頭 | 滑鼠、Q／E；滾輪縮放 |
| 全校地圖 | M |
| 暫停 | Esc |
| 切換天氣（即時→晴→陰→霧→毛毛雨→雨→雷雨） | F2 |

**道具**：咖啡（7 秒加速、衝刺不耗體力）、早餐（體力全滿）、時鐘（+8 秒）。
**規則**：上坡會變慢、下坡稍快；撞到同學會跌倒。跟著黃色箭頭和小地圖上的藍色路線走，也可以自己抄近路。依剩餘時間評 S／A／B／C 與星等。

### 關卡（8 關）

| # | 時間 | 課程 | 路線 |
|---|---|---|---|
| 1 | 08:10 | 管理學 | 第一宿舍（N）→ 資管大樓（S） |
| 2 | 10:10 | 程式設計 | 資管大樓（S）→ 綜合教學大樓（EE） |
| 3 | 12:05 | 限量排骨便當 | 綜合教學大樓（EE）→ 第二餐廳（U） |
| 4 | 13:10 | 體育課 | 第二餐廳（U）→ 體育二館 |
| 5 | 15:10 | 微積分小考 | 體育二館 → 科技大樓（AA） |
| 6 | 16:10 | 英文簡報 | 科技大樓（AA）→ 國際大樓（FF） |
| 7 | 17:30 | 期末專題發表 | 國際大樓（FF）→ 設計大樓（M） |
| 8 | 22:30 | 宿舍門禁（夜間） | 社會科學大樓（BB）→ 第一宿舍（N） |

時限依 A* 路線長度自動計算。

### 天氣同步

開遊戲時會向 [Open-Meteo](https://open-meteo.com/) 查詢桃園校區（龜山，24.9857N 121.3430E）的即時天氣，之後每 10 分鐘更新一次，遊戲裡的天氣會跟著變。只送出校區座標，不需要金鑰，也不送任何玩家資料。

| 實際天氣 | 遊戲效果 |
|---|---|
| 晴 | 無影響 |
| 陰 | 天色變灰、陰影變淡 |
| 霧 | 能見度剩約 75 m，時限 +3% |
| 毛毛雨 | 下雨粒子與雨聲，跑速 -3%，時限 +2%，路上同學變少、撐傘 |
| 雨 | 跑速 -7%，時限 +6%，能見度下降 |
| 雷雨 | 跑速 -10%，時限 +8%，不定時閃電與雷聲 |
| 30°C 以上 | 衝刺耗體力 +25% |

連不上網路時沿用上次成功取得的天氣；從沒成功過就當晴天。標題畫面與遊戲中左上角會顯示目前天氣，F2 可手動切換。

## 地圖怎麼來的

1. **建築、道路、步道、球場、停車場**：OpenStreetMap（`Tools/data/osm.json`，Overpass API 匯出）
2. **地形高度**：SRTM 30m（經 OpenTopoData，`Tools/data/elev.json`）
3. `Tools/build_campus_data.py` 把兩者轉成本地公尺座標，整平道路與建築地基，輸出到 `Assets/MCU/Resources/MapData/`
4. Unity 選單 **MCU → Build Campus Scene** 依資料產生地形、建築（含窗戶貼圖）、樹木與場景

室外配置依真實資料；建築高度依樓層推估，外觀為簡化造型，室內未建模。

## 專案結構

```
Assets/MCU/
  Resources/MapData/   校園資料（json、高度圖、地表圖）
  Scripts/Runtime/     遊戲邏輯（GameManager、PlayerController、Hud、World、CampusMap…）
  Scripts/Editor/      CampusBuilder：產生場景、建置 Windows 版
  Generated/           產生的地形、材質、網格（可重建）
  Scenes/Campus.unity
Tools/                 地圖資料轉換腳本與原始資料
```

## 重新產生與建置

```bash
python Tools/build_campus_data.py
```

Unity 選單：**MCU → Build Campus Scene**，再 **MCU → Build Windows Player**。
命令列：

```bash
Unity.exe -batchmode -quit -projectPath . -executeMethod MCU.EditorTools.CampusBuilder.BuildPlayer
```

測試參數：`MCULateRush.exe -shotdir <資料夾>`（自動截圖）、`-autopilot <報告檔>`（自動沿路線跑完全部關卡）、`-weather <clear|cloudy|fog|drizzle|rain|thunder>`（指定天氣）、`-weathercheck <報告檔>`（測試天氣同步，可加 `-batchmode`）、`-weathershots <資料夾>`（每種天氣各拍一張）。

## 授權與來源

- 地圖資料 © OpenStreetMap contributors，採 [ODbL](https://opendatacommons.org/licenses/odbl/) 授權
- 高程資料：NASA SRTM（公有領域），經 OpenTopoData 取得
- 天氣資料：[Open-Meteo.com](https://open-meteo.com/)，採 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 授權
- 鐘聲為西敏寺鐘聲曲調（公有領域），由程式合成；其餘模型、貼圖、音效皆由程式產生
