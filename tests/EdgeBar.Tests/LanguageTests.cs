using System.Globalization;
using EdgeBar.Core;

internal static class LanguageTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        string[] traditional = ["zh-TW", "zh-HK", "zh-MO", "zh-Hant-TW"];
        string[] simplified = ["zh-CN", "zh-SG", "zh-Hans-CN"];
        string[] other = ["en-US", "en-GB", "ja-JP", "fr-FR", "ko-KR"];
        var unknown = new AppSettings { Language = "fr-FR" }; unknown.Normalize();
        check("SystemLanguage distinguishes Traditional/Simplified Chinese and others, and unknown saved languages normalize to zh-TW",
            traditional.All(name => Loc.SystemLanguage(new CultureInfo(name)) == Loc.TraditionalChinese)
            && simplified.All(name => Loc.SystemLanguage(new CultureInfo(name)) == Loc.Chinese)
            && other.All(name => Loc.SystemLanguage(new CultureInfo(name)) == Loc.English)
            && unknown.Language == Loc.TraditionalChinese);

        var fresh = new SettingsStore(Path.Combine(root, "language-first"), "0.1.0");
        var first = fresh.Load();
        bool firstDetected = fresh.IsFirstStart && first.Language == Loc.TraditionalChinese;
        first.Language = Loc.English; fresh.Save(first);
        var second = new SettingsStore(fresh.DirectoryPath, "0.1.0");
        check("First start defaults to zh-TW and subsequent loads keep the saved choice",
            firstDetected && second.Load().Language == Loc.English && !second.IsFirstStart);

        var upgrade = new SettingsStore(Path.Combine(root, "language-upgrade"), "0.2.0");
        Directory.CreateDirectory(upgrade.DirectoryPath);
        File.WriteAllText(upgrade.FilePath, """{"AppVersion":"0.1.0","Language":"zh-TW","Width":900}""");
        bool keepsTw = upgrade.Load().Language == Loc.TraditionalChinese && !upgrade.IsFirstStart;
        File.WriteAllText(upgrade.FilePath, """{"AppVersion":"0.1.0","Language":"zh-CN","Width":900}""");
        bool keepsZh = upgrade.Load().Language == Loc.Chinese && !upgrade.IsFirstStart;
        File.WriteAllText(upgrade.FilePath, """{"AppVersion":"0.1.0","Language":"en-US"}""");
        bool keepsEn = upgrade.Load().Language == Loc.English;
        File.WriteAllText(upgrade.FilePath, """{"Width":900}""");
        bool legacyZh = upgrade.Load().Language == Loc.Chinese && !upgrade.IsFirstStart;
        File.WriteAllText(upgrade.FilePath, "{ not json");
        var broken = upgrade.Load();
        check("Upgrades preserve saved/legacy language, while unreadable settings fall back to zh-TW with a warning",
            keepsTw && keepsZh && keepsEn && legacyZh && upgrade.IsFirstStart && broken.Language == Loc.TraditionalChinese && upgrade.LoadWarning is not null);

        string previous = Loc.Language;
        bool englishOk, traditionalOk;
        try
        {
            Loc.Use(Loc.English);
            englishOk = Loc.T("设置", "Settings") == "Settings" && !upgrade.LoadWarning!.Any(c => c is >= '一' and <= '鿿')
                && Loc.Label("我的额度") == "我的额度" && Loc.Label("Monthly") == "Monthly";

            Loc.Use(Loc.TraditionalChinese);
            traditionalOk = Loc.T("设置", "Settings") == "設定"
                && Loc.T("恢复默认", "Restore defaults") == "恢復預設"
                && Loc.T("剪贴板", "Clipboard") == "剪貼簿"
                && Loc.Label("账户余额") == "帳戶餘額"
                && Loc.Label("5 小时额度") == "5 小時額度";

            Loc.Use(Loc.Chinese);
        }
        finally { Loc.Use(previous); }
        check("Loc.T and LoadWarning follow active language for zh-TW, zh-CN and en-US",
            englishOk && traditionalOk);
    }
}
