namespace MCU
{
    public class Mission
    {
        public string period;   // 第一節…
        public string bell;     // 上課時間 HH:MM
        public string course;   // 課名
        public string from, to; // 建築代碼或名稱開頭
        public float factor;    // 時限寬鬆度（越小越難）
        public bool night;
        public string story;
    }

    public static class Missions
    {
        public static readonly Mission[] All =
        {
            new Mission { period = "第一節", bell = "08:10", course = "管理學", from = "N", to = "S", factor = 1.55f,
                story = "鬧鐘沒響！從第一宿舍衝到資管大樓，老師第一節就點名。" },
            new Mission { period = "第三節", bell = "10:10", course = "程式設計", from = "S", to = "EE", factor = 1.45f,
                story = "下課人潮擠滿走道。繞過人群，趕去綜合教學大樓上機。" },
            new Mission { period = "午餐", bell = "12:05", course = "限量排骨便當", from = "EE", to = "U", factor = 1.25f,
                story = "第二餐廳的限量便當只剩幾個，晚到就沒了！" },
            new Mission { period = "第五節", bell = "13:10", course = "體育課", from = "U", to = "體育二館", factor = 1.4f,
                story = "吃太飽也得跑。一路下坡衝到體育二館換衣服。" },
            new Mission { period = "第七節", bell = "15:10", course = "微積分小考", from = "體育二館", to = "AA", factor = 1.35f,
                story = "剛下課就要爬坡到科技大樓考試，記得省體力。" },
            new Mission { period = "第八節", bell = "16:10", course = "英文簡報", from = "AA", to = "FF", factor = 1.3f,
                story = "簡報檔還在你的隨身碟裡，組員都在國際大樓等你。" },
            new Mission { period = "第九節", bell = "17:30", course = "期末專題發表", from = "FF", to = "M", factor = 1.25f,
                story = "最後一場發表在設計大樓。一路上坡，用咖啡撐過去！" },
            new Mission { period = "門禁", bell = "22:30", course = "宿舍門禁", from = "BB", to = "N", factor = 1.3f, night = true,
                story = "在社科大樓討論到忘了時間，宿舍門禁快到了！" },
        };
    }
}
