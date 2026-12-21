using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static partial class Loc
{
    private const int TraditionalCacheLimit = 8192;
    private const uint LcmapTraditionalChinese = 0x04000000;

    private static readonly ConcurrentDictionary<string, string> TraditionalCache = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, string> TraditionalPhrases = new(StringComparer.Ordinal)
    {
        ["恢复默认"] = "恢復預設", ["默认"] = "預設", ["设置"] = "設定", ["软件"] = "軟體", ["硬件"] = "硬體", ["固件"] = "韌體",
        ["剪贴板"] = "剪貼簿", ["粘贴"] = "貼上", ["剪切"] = "剪下", ["复制"] = "複製",
        ["文件夹"] = "資料夾", ["文件名"] = "檔案名稱", ["文件管理"] = "檔案管理", ["文件"] = "檔案", ["文档"] = "文件",
        ["链接"] = "連結", ["网络"] = "網路", ["网卡"] = "網路卡", ["带宽"] = "頻寬",
        ["内存"] = "記憶體", ["显存"] = "顯示記憶體", ["显卡"] = "顯示卡", ["硬盘"] = "硬碟", ["磁盘"] = "磁碟", ["驱动器"] = "磁碟機",
        ["主板"] = "主機板", ["处理器"] = "處理器", ["传感器"] = "感測器",
        ["屏幕"] = "螢幕", ["全屏"] = "全螢幕", ["截屏"] = "螢幕擷取", ["截图"] = "螢幕擷取", ["录屏"] = "螢幕錄製", ["分辨率"] = "解析度",
        ["窗口"] = "視窗", ["弹窗"] = "彈出視窗", ["鼠标"] = "滑鼠", ["光标"] = "游標",
        ["开始菜单"] = "開始功能表", ["菜单"] = "選單", ["任务栏"] = "工作列", ["托盘"] = "系統匣",
        ["资源管理器"] = "檔案總管", ["控制面板"] = "控制台", ["自定义"] = "自訂",
        ["快捷方式"] = "捷徑", ["快捷键"] = "快速鍵", ["热键"] = "快捷鍵",
        ["双击"] = "按兩下", ["悬停"] = "滑鼠移至", ["拖拽"] = "拖曳", ["拖动"] = "拖曳", ["松开"] = "放開",
        ["刷新"] = "重新整理", ["加载"] = "載入", ["缓存"] = "快取",
        ["插件"] = "外掛", ["扩展"] = "擴充功能", ["脚本"] = "指令碼", ["命令行"] = "命令列", ["终端"] = "終端機", ["控制台"] = "主控台",

        ["服务器"] = "伺服器", ["客户端"] = "用戶端", ["本地"] = "本機", ["在线"] = "線上", ["离线"] = "離線", ["实时"] = "即時",
        ["后台"] = "背景", ["前台"] = "前景", ["数据"] = "資料", ["信息"] = "資訊", ["消息"] = "訊息", ["日志"] = "日誌",
        ["进程"] = "處理程序", ["线程"] = "執行緒", ["登录"] = "登入", ["注销"] = "登出",
        ["账号"] = "帳號", ["账户"] = "帳戶", ["账单"] = "帳單", ["账期"] = "帳單週期", ["邮箱"] = "信箱",
        ["密钥"] = "金鑰", ["凭据"] = "認證", ["证书"] = "憑證", ["令牌"] = "權杖",
        ["界面"] = "介面", ["接口"] = "介面", ["响应"] = "回應", ["超时"] = "逾時", ["端口"] = "連接埠", ["域名"] = "網域",

        ["字体"] = "字型", ["布局"] = "版面配置", ["图标"] = "圖示",
        ["标签页"] = "分頁", ["书签"] = "書籤", ["标签"] = "標籤", ["便签"] = "便利貼",
        ["导入"] = "匯入", ["导出"] = "匯出", ["折叠"] = "摺疊", ["居中"] = "置中", ["置顶"] = "釘選最上層",
        ["启用"] = "啟用", ["禁用"] = "停用", ["支持"] = "支援", ["运行"] = "執行",
        ["保存"] = "儲存", ["创建"] = "建立", ["新建"] = "新增", ["打开"] = "開啟",
        ["重置"] = "重設", ["清空"] = "清除", ["跳过"] = "略過", ["查找"] = "尋找", ["替换"] = "取代", ["撤销"] = "復原",
        ["打印"] = "列印", ["卸载"] = "解除安裝", ["重启"] = "重新啟動", ["开机自启动"] = "開機自動啟動", ["自启动"] = "自動啟動",
        ["常规"] = "一般", ["高级"] = "進階", ["发行说明"] = "版本資訊", ["反馈"] = "意見回饋",
        ["隐私"] = "隱私權", ["免打扰"] = "勿擾", ["高亮"] = "醒目提示", ["视频"] = "影片", ["音频"] = "音訊",
        ["驱动"] = "驅動程式", ["占用"] = "使用率", ["利用率"] = "使用率", ["性能"] = "效能", ["阈值"] = "門檻",
        ["代码"] = "程式碼", ["编程"] = "程式設計", ["开发者"] = "開發人員", ["调试"] = "偵錯", ["构建"] = "建置",
        ["仓库"] = "儲存庫", ["回滚"] = "回復", ["镜像"] = "映像", ["浏览器"] = "瀏覽器",
        ["示例"] = "範例", ["演示"] = "示範", ["模板"] = "範本",
        ["倒计时"] = "倒數計時", ["空气质量"] = "空氣品質", ["套餐"] = "方案", ["加油包"] = "加購包",
        ["代金券"] = "折價券", ["积分"] = "點數", ["按量计费"] = "依用量計費", ["扣费"] = "扣款",
        ["计划"] = "排程", ["日历"] = "行事曆", ["月历"] = "月曆", ["农历"] = "農曆",
        ["查看"] = "檢視", ["匹配"] = "符合", ["过滤"] = "篩選", ["识别"] = "辨識", ["当前"] = "目前", ["应用于"] = "套用於",
        ["中转站"] = "中轉站", ["中转"] = "中轉",

        ["多云"] = "多雲", ["少云"] = "少雲", ["乌云"] = "烏雲", ["云层"] = "雲層", ["云量"] = "雲量",
        ["强阵雨"] = "強陣雨", ["强雷阵雨"] = "強雷陣雨", ["强沙尘暴"] = "強沙塵暴",
        ["阵雨"] = "陣雨", ["阵雪"] = "陣雪", ["雷阵雨"] = "雷陣雨",
        ["暴雨"] = "豪雨", ["寒潮"] = "寒流", ["台风"] = "颱風", ["霜冻"] = "霜害",
        ["后天"] = "後天", ["大后天"] = "大後天",
        ["重复"] = "重複", ["恢复"] = "恢復", ["回复"] = "回覆", ["复杂"] = "複雜",
        ["绘制"] = "繪製", ["制作"] = "製作", ["定制"] = "客製", ["录制"] = "錄製",
        ["干净"] = "乾淨", ["干燥"] = "乾燥", ["干扰"] = "干擾",
        ["发布"] = "發佈", ["发送"] = "傳送", ["发来"] = "傳來", ["发往"] = "傳往", ["头发"] = "頭髮",
        ["批准"] = "核准", ["获准"] = "獲准", ["联系"] = "聯絡", ["关系"] = "關係",
        ["这里"] = "這裡", ["里面"] = "裡面", ["哪里"] = "哪裡", ["那里"] = "那裡", ["家里"] = "家裡", ["心里"] = "心裡",
        ["剩余"] = "剩餘", ["余额"] = "餘額", ["其余"] = "其餘", ["多余"] = "多餘",
        ["范围"] = "範圍", ["规范"] = "規範", ["示范"] = "示範",
        ["并且"] = "並且", ["合并"] = "合併", ["并排"] = "並排", ["并行"] = "並行",
        ["每周"] = "每週", ["一周"] = "一週", ["双周"] = "雙週", ["周期"] = "週期", ["周末"] = "週末",
        ["本周"] = "本週", ["上周"] = "上週", ["下周"] = "下週", ["四周"] = "四週", ["2周"] = "2週",
        ["周一"] = "週一", ["周二"] = "週二", ["周三"] = "週三", ["周四"] = "週四", ["周五"] = "週五", ["周六"] = "週六", ["周日"] = "週日",
        ["关于"] = "關於", ["用于"] = "用於", ["大于"] = "大於", ["小于"] = "小於", ["等于"] = "等於",
        ["高于"] = "高於", ["低于"] = "低於", ["位于"] = "位於", ["属于"] = "屬於", ["晚于"] = "晚於",
        ["早于"] = "早於", ["多于"] = "多於", ["少于"] = "少於", ["优先于"] = "優先於", ["忙于"] = "忙於", ["录于"] = "錄於",
    };

    private static readonly Regex PhraseRegex = new(
        string.Join("|", TraditionalPhrases.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)),
        RegexOptions.Compiled);

    private static readonly Regex LiRegex = new(@"(?<![公英海阿])里", RegexOptions.Compiled);
    private static readonly Regex YuRegex = new(@"余(?!杭)", RegexOptions.Compiled);
    private static readonly Regex WeekExactRegex = new(@"^周$", RegexOptions.Compiled);
    private static readonly Regex WeekHeadRegex = new(@"周(?=[一二三四五六日期末])", RegexOptions.Compiled);
    private static readonly Regex WeekUnitRegex = new(@"(?<=每|一|雙|本|上|下|四|\d)周", RegexOptions.Compiled);

    public static string ToTraditional(string text)
    {
        if (string.IsNullOrEmpty(text) || !NeedsTraditionalConversion(text)) return text;
        if (TraditionalCache.TryGetValue(text, out var cached)) return cached;

        string mapped = PhraseRegex.Replace(text, m => TraditionalPhrases[m.Value]);
        mapped = MapTraditionalCharacters(mapped);
        mapped = NormalizeTaiwanCharacters(mapped);

        if (TraditionalCache.Count > TraditionalCacheLimit) TraditionalCache.Clear();
        TraditionalCache[text] = mapped;
        return mapped;
    }

    private static bool NeedsTraditionalConversion(string text)
    {
        foreach (char ch in text)
            if (ch is (>= '\u4E00' and <= '\u9FFF') or '“' or '”') return true;
        return false;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] char[] destination, int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);

    private static string MapTraditionalCharacters(string text)
    {
        var destination = new char[text.Length * 2 + 1];
        try
        {
            return LCMapStringEx("zh-TW", LcmapTraditionalChinese, text, text.Length, destination, destination.Length,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) is > 0 and var length
                ? new string(destination, 0, length)
                : text;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return text;
        }
    }

    private static string NormalizeTaiwanCharacters(string text)
    {
        text = text
            .Replace('賬', '帳')
            .Replace('凈', '淨')
            .Replace("臺風", "颱風")
            .Replace("平臺", "平台")
            .Replace("這臺", "這台")
            .Replace("每臺", "每台")
            .Replace("一臺", "一台")
            .Replace("多臺", "多台")
            .Replace("兩臺", "兩台")
            .Replace("批準", "批准")
            .Replace("核準", "核准")
            .Replace("獲準", "獲准")
            .Replace('后', '後')
            .Replace('并', '並')
            .Replace('范', '範')
            .Replace('“', '「')
            .Replace('”', '」');

        if (text.Contains('里')) text = LiRegex.Replace(text, "裡");
        if (text.Contains('余')) text = YuRegex.Replace(text, "餘");
        if (text.Contains('周'))
        {
            text = WeekExactRegex.Replace(text, "週");
            text = WeekHeadRegex.Replace(text, "週");
            text = WeekUnitRegex.Replace(text, "週");
        }
        return text;
    }
}
