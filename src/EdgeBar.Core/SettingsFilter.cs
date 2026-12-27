namespace EdgeBar.Core;

public sealed record SettingsSearchItem(
    int PageId,
    string GroupZh,
    string GroupEn,
    string PageZh,
    string PageEn,
    string TitleZh,
    string TitleEn,
    string Keywords);

public sealed record SettingsSearchHit(SettingsSearchItem Item, int Score);

public static class SettingsFilter
{
    public static string Normalize(string? text)
        => string.IsNullOrWhiteSpace(text) ? "" : Loc.ToTraditional(text).Trim().ToLowerInvariant();

    public static IReadOnlyList<string> Tokens(string? query)
    {
        string normalized = Normalize(query);
        return normalized.Length == 0 ? [] : normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    public static bool MatchesText(string? text, IReadOnlyList<string> normalizedTokens)
    {
        if (normalizedTokens.Count == 0 || string.IsNullOrWhiteSpace(text)) return false;
        string normalized = Normalize(text);
        for (int i = 0; i < normalizedTokens.Count; i++)
        {
            if (!normalized.Contains(normalizedTokens[i], StringComparison.Ordinal)) return false;
        }
        return true;
    }

    public static IReadOnlyList<SettingsSearchHit> Match(
        IEnumerable<SettingsSearchItem> catalog,
        string? query,
        IReadOnlySet<int>? allowedPages = null)
    {
        var tokens = Tokens(query);
        if (tokens.Count == 0) return [];

        var hits = new List<SettingsSearchHit>();
        foreach (var item in catalog)
        {
            if (allowedPages is not null && !allowedPages.Contains(item.PageId)) continue;

            string titleZh = Normalize(item.TitleZh);
            string titleEn = Normalize(item.TitleEn);
            string title = titleZh + " " + titleEn;
            string page = Normalize(item.GroupZh + " " + item.GroupEn + " " + item.PageZh + " " + item.PageEn);
            string keywords = Normalize(item.Keywords);

            bool allMatched = true;
            int score = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                string token = tokens[i];
                bool inTitle = title.Contains(token, StringComparison.Ordinal);
                bool inPage = page.Contains(token, StringComparison.Ordinal);
                bool inKeywords = keywords.Contains(token, StringComparison.Ordinal);

                if (!inTitle && !inPage && !inKeywords)
                {
                    allMatched = false;
                    break;
                }

                if (titleZh == token || titleEn == token) score += 100;
                else if (titleZh.StartsWith(token, StringComparison.Ordinal) || titleEn.StartsWith(token, StringComparison.Ordinal)) score += 60;
                else if (inTitle) score += 40;

                if (inPage) score += 25;
                if (inKeywords) score += 15;
            }

            if (allMatched) hits.Add(new SettingsSearchHit(item, score));
        }

        if (hits.Count <= 1) return hits;
        return hits.OrderByDescending(h => h.Score).ToList();
    }

    public static IReadOnlyList<SettingsSearchItem> DefaultCatalog { get; } =
    [
        new(0, "基础设置", "Basics", "常规", "General", "启动与资源占用", "Startup and resources", "开机自启动 launch startup 托盘 tray 省资源 平衡 流畅 memory saver balanced smooth 退出 exit"),
        new(0, "基础设置", "Basics", "常规", "General", "外观与语言", "Appearance and language", "深色 浅色 跟随系统 theme dark light system 语言 正體中文 简体中文 English language 缩放 scale 字体 font"),
        new(0, "基础设置", "Basics", "常规", "General", "备份", "Backup", "导出 导入 export import edgebarbackup 还原 restore 配置"),
        new(0, "基础设置", "Basics", "常规", "General", "数据存储", "Data storage", "资料夹 文件夹 路径 移动 folder location path LocalAppData move"),

        new(1, "基础设置", "Basics", "收起外观", "Collapsed view", "快捷操作", "Shortcuts", "收起 快捷"),
        new(1, "基础设置", "Basics", "收起外观", "Collapsed view", "收起样式", "Collapsed style", "刘海 胶囊 指示条 notch capsule indicator 尺寸 位置 size position 展开方式 expand hover click 悬停 点击 配额 quota"),
        new(1, "基础设置", "Basics", "收起外观", "Collapsed view", "悬停与动画", "Hover and animation", "动画 帧率 延迟 过渡 hover animation delay fps transition"),
        new(1, "基础设置", "Basics", "收起外观", "Collapsed view", "窗口行为", "Window behavior", "全屏 游戏 无边框 fullscreen game borderless 穿透 pass-through 隐藏 hide 例外 exceptions 置顶 topmost 像素位移 pixel shift oled 防烧屏 防燒屏"),
        new(1, "基础设置", "Basics", "收起外观", "Collapsed view", "兼容性", "Compatibility", "允许窗口捕获 allow window capture 截图 录屏 capture screenshot obs"),

        new(2, "基础设置", "Basics", "展开外观", "Expanded view", "显示的页面", "Pages shown", "页面顺序 宽度 高度 page order width height usage music monitor weather devices notices agenda planner"),
        new(2, "基础设置", "Basics", "展开外观", "Expanded view", "显示 Dock", "Show Dock", "dock 快捷启动 应用栏 拖曳 拖拉 图标大小 icon size grid list big icon 扇形 fan menu"),
        new(2, "基础设置", "Basics", "展开外观", "Expanded view", "通用", "General", "默认页面 default page 右键打开设置 right-click opens settings 面板把手 panel handles 鼠标滚轮 mouse wheel 音量 volume"),

        new(8, "基础设置", "Basics", "面板主题", "Panel theme", "当前主题", "Current theme", "液态玻璃 liquid glass 折射 焦散 refraction caustics 内置主题 自定义主题 custom preset"),
        new(8, "基础设置", "Basics", "面板主题", "Panel theme", "颜色", "Colors", "背景 前景 强调色 background foreground accent color 应用默认颜色 palette"),
        new(8, "基础设置", "Basics", "面板主题", "Panel theme", "效果", "Effects", "透明度 模糊 阴影 圆角 transparency blur shadow corner radius"),

        new(11, "基础设置", "Basics", "快捷键", "Shortcuts", "展开与显示", "Expand and show", "热键 hotkey shortcut 展开 收起 隐藏 鼠标穿透 open settings"),
        new(11, "基础设置", "Basics", "快捷键", "Shortcuts", "切换页面", "Switch pages", "热键 hotkey shortcut 切换 usage music monitor weather devices notices agenda dock"),
        new(11, "基础设置", "Basics", "快捷键", "Shortcuts", "位置与大小", "Position and size", "热键 hotkey move resize 移动 缩放"),
        new(11, "基础设置", "Basics", "快捷键", "Shortcuts", "其他", "Other", "dock 扇形快捷菜单 fan quick menu hotkey 热键"),

        new(16, "基础设置", "Basics", "显示器与配置", "Displays and profiles", "配置", "Profiles", "profile 多套配置 切换 复制"),
        new(16, "基础设置", "Basics", "显示器与配置", "Displays and profiles", "显示器", "Displays", "多屏幕 副屏 屏幕 monitor display screen"),
        new(16, "基础设置", "Basics", "显示器与配置", "Displays and profiles", "自动切换", "Switch automatically", "分辨率 屏幕布局 auto switch"),

        new(3, "AI 用量", "AI usage", "配额与统计", "Quotas and usage", "提示", "Notifications", "额度 提醒 quota alert warning"),
        new(3, "AI 用量", "AI usage", "配额与统计", "Quotas and usage", "数据来源", "Data sources", "claude codex cursor antigravity grok opencode muse 同步 sync api"),
        new(3, "AI 用量", "AI usage", "配额与统计", "Quotas and usage", "应用", "Apps", "AI 用量 应用颜色 app row token cost"),

        new(4, "AI 用量", "AI usage", "模型价格", "Model prices", "模型价格表", "Model pricing table", "price cost token 缓存 cache 手动价格 manual 刷新目录 refresh"),

        new(5, "音乐", "Music", "样式", "Style", "通用", "General", "歌词 lyrics 封面 cover 进度条 progress 音量 volume"),
        new(5, "音乐", "Music", "样式", "Style", "收起时", "When collapsed", "律动条 equalizer 旋转图标 spinner 滚动标题 歌词高亮"),
        new(5, "音乐", "Music", "样式", "Style", "展开时", "When expanded", "播放声音 应用音量混音器 audio apps mixer 封面背景 backdrop"),

        new(6, "音乐", "Music", "播放器", "Players", "播放来源", "Playback sources", "smtc 播放器 音乐 spotify apple music chrome edge"),
        new(6, "音乐", "Music", "播放器", "Players", "播放器", "Players", "控制 媒体 media control full control"),

        new(15, "音乐", "Music", "快捷操作", "Quick actions", "鼠标拖动", "Mouse drag", "手势 切歌 音量 gesture drag"),
        new(15, "音乐", "Music", "快捷操作", "Quick actions", "触控板", "Touchpad", "两指 滑动 滚轮 swipe scroll"),

        new(9, "系统监控", "System monitor", "显示与读数", "Display and readings", "通用", "General", "采样 刷新 单位 cpu gpu ram memory disk network"),
        new(9, "系统监控", "System monitor", "显示与读数", "Display and readings", "展开时", "When expanded", "自定义预设 custom set preset 展开 合并 上下传速度 累计流量 traffic total"),
        new(9, "系统监控", "System monitor", "显示与读数", "Display and readings", "来源", "Sources", "hwinfo 传感器 sensor source 温度 temperature"),
        new(9, "系统监控", "System monitor", "显示与读数", "Display and readings", "收起时", "When collapsed", "合并上下传 combined speed 累计流量 traffic total 温度 temperature cpu gpu ssd"),

        new(10, "系统监控", "System monitor", "增强传感器", "Enhanced sensors", "PawnIO 驱动", "PawnIO driver", "pawnio driver cpu 温度 temperature"),
        new(10, "系统监控", "System monitor", "增强传感器", "Enhanced sensors", "传感器服务", "Sensor service", "EdgeBarSensors service ssd 温度 temperature nvme smart"),

        new(17, "中转站", "Shelf", "页面布局", "Page layout", "排列方式", "Arrangement", "并排 叠放 split stacked 剪贴板 文件中转"),
        new(17, "中转站", "Shelf", "页面布局", "Page layout", "切换方式", "Switching", "中转站 switch"),
        new(13, "中转站", "Shelf", "剪贴板", "Clipboard", "分类", "Categories", "剪贴板 历史 规则 clipboard history"),
        new(14, "中转站", "Shelf", "文件中转", "File transfer", "分类与常用", "Categories and favorites", "文件 中转 transfer favorite"),

        new(12, "设备电量", "Device batteries", "显示与设备", "Display and devices", "收起时", "When collapsed", "蓝牙 bluetooth 耳机 鼠标 键盘 电量 battery"),
        new(12, "设备电量", "Device batteries", "显示与设备", "Display and devices", "电量阈值", "Battery thresholds", "低电量 阈值 threshold percent"),
        new(12, "设备电量", "Device batteries", "显示与设备", "Display and devices", "提示", "Notices", "低电量提醒 low battery alert"),
        new(12, "设备电量", "Device batteries", "显示与设备", "Display and devices", "设备", "Devices", "配对 忘记 重命名 rename forget"),

        new(19, "通知", "Notices", "通用", "General", "闪动与常驻样式", "Flash and stay styles", "flash persistent glow backlight 颜色 停留时间"),
        new(19, "通知", "Notices", "通用", "General", "收起外观", "Collapsed view", "通知 徽章 badge dot 提醒"),
        new(19, "通知", "Notices", "通用", "General", "提示音", "Sounds", "声音 音效 sound audio folder"),
        new(19, "通知", "Notices", "通用", "General", "免打扰", "Quiet times", "勿扰 dnd mute schedule 暂停 pause"),
        new(19, "通知", "Notices", "通用", "General", "通知历史", "Notice history", "记录 清空 clear 500"),
        new(19, "通知", "Notices", "通用", "General", "验证码", "Verification codes", "复制 遮蔽 otp code copy hide"),

        new(20, "通知", "Notices", "应用", "Apps", "Windows 应用", "Windows apps", "通知权限 banner 系统横幅 接收 岛上提示"),
        new(20, "通知", "Notices", "应用", "Apps", "WSL", "WSL", "linux 发行版 distro notify-send edgebar-agent"),
        new(20, "通知", "Notices", "应用", "Apps", "命令行与程序", "Command line and programs", "edgebar-cli path 加入 path 移出 path 允许命令行读取和删除所有通知 cli"),

        new(21, "通知", "Notices", "Agent", "Agents", "本机的工具", "Tools on this PC", "hooks claude codex cursor opencode antigravity wsl edgebar-cli"),
        new(21, "通知", "Notices", "Agent", "Agents", "其他工具", "Other tools", "connect hooks json script report"),
        new(21, "通知", "Notices", "Agent", "Agents", "提示样式", "Notice styles", "agent approval question session"),

        new(22, "通知", "Notices", "邮箱", "Mailboxes", "邮箱", "Mailboxes", "mail imap email"),

        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "月历", "Month", "calendar 日历 行事历 行事曆 星期 workweek ww"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "日程", "Events", "event 活动 会议 行事历 行事曆"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "提醒", "Reminders", "reminder 闹钟"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "待办", "To-dos", "todo task 清单"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "通知", "Notices", "agenda 提醒"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "收起时显示", "On the island", "collapsed agenda"),
        new(23, "计划", "Planner", "日程与待办", "Events and to-dos", "数据", "Data", "export import 计划数据"),

        new(24, "天气", "Weather", "天气", "Weather", "位置", "Location", "城市 定位 自动定位 city gps location"),
        new(24, "天气", "Weather", "天气", "Weather", "显示", "Display", "摄氏 华氏 温度单位 celsius fahrenheit metric imperial 風速 氣壓"),
        new(24, "天气", "Weather", "天气", "Weather", "收起时", "When collapsed", "collapsed weather"),
        new(24, "天气", "Weather", "天气", "Weather", "提醒", "Alerts", "警报 特报 降雨 warning alert rain"),
        new(24, "天气", "Weather", "天气", "Weather", "资料来源", "Data source", "中央气象局 cwa api key open-meteo 台湾"),

        new(7, "关于", "About", "关于 EdgeBar", "About EdgeBar", "软件更新", "Software update", "版本 version 1.0.0 update check release notes"),
        new(7, "关于", "About", "关于 EdgeBar", "About EdgeBar", "项目信息", "Project", "github issues feedback homepage"),
        new(7, "关于", "About", "关于 EdgeBar", "About EdgeBar", "系统清理与无痕移除", "System cleanup & traceless removal", "无痕 移除 清理 path 启动项 传感器 服务 uninstall cleanup"),
    ];
}
