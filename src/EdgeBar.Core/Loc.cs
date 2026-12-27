using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public static partial class Loc
{
    public const string TraditionalChinese = "zh-TW", Chinese = "zh-CN", English = "en-US";
    private static string _language = TraditionalChinese;
    public static string Language => _language;
    public static bool IsEnglish => _language == English;
    public static bool IsTraditional => _language == TraditionalChinese;
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Language);

    public static void Use(string language) => _language = Normalize(language);
    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return TraditionalChinese;
        if (language.Equals(English, StringComparison.OrdinalIgnoreCase) || language.Equals("en", StringComparison.OrdinalIgnoreCase) || language.StartsWith("en-", StringComparison.OrdinalIgnoreCase)) return English;
        if (language.Equals(Chinese, StringComparison.OrdinalIgnoreCase) || language.Equals("zh-SG", StringComparison.OrdinalIgnoreCase) || language.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase)) return Chinese;
        if (language.Equals(TraditionalChinese, StringComparison.OrdinalIgnoreCase) || language.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) || language.Equals("zh-MO", StringComparison.OrdinalIgnoreCase) || language.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)) return TraditionalChinese;
        return TraditionalChinese;
    }
    public static string T(string chinese, string english) => _language switch
    {
        English => english,
        TraditionalChinese => ToTraditional(chinese),
        _ => chinese
    };
    public static string T(string traditional, string simplified, string english) => _language switch
    {
        English => english,
        TraditionalChinese => traditional,
        _ => simplified
    };

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs = new(StringComparer.OrdinalIgnoreCase)
    {
        [TraditionalChinese] = LoadCatalog(TraditionalChinese),
        [Chinese] = LoadCatalog(Chinese),
        [English] = LoadCatalog(English),
    };

    private static IReadOnlyDictionary<string, string> LoadCatalog(string language)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"EdgeBar.Core.i18n.{language}.json");
        if (stream is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal static IReadOnlyDictionary<string, string> Catalog(string language)
        => Catalogs.TryGetValue(Normalize(language), out var table) ? table : Catalogs[English];

    internal static IEnumerable<string> AllValues(string key)
    {
        foreach (var catalog in Catalogs.Values)
            if (catalog.TryGetValue(key, out var value) && value.Length > 0)
                yield return value;
    }

    public static string S(string key)
    {
        if (Catalogs.TryGetValue(_language, out var current) && current.TryGetValue(key, out var value)) return value;
        if (Catalogs[English].TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public static string S(string key, params object?[] args)
    {
        string template = S(key);
        return args.Length == 0 ? template : string.Format(Culture, template, args);
    }
    public static string ToChinese(string simplified) => IsTraditional ? ToTraditional(simplified) : simplified;
    public static string Count(long count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
    public static string Joined(string chinese) => CjkSpace.Replace(chinese, "");
    private static readonly Regex CjkSpace = new(@"(?<=\p{IsCJKUnifiedIdeographs}) (?=\p{IsCJKUnifiedIdeographs})", RegexOptions.Compiled);

    public static string SystemLanguage() => SystemLanguage(CultureInfo.CurrentUICulture);
    public static string SystemLanguage(CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName != "zh") return English;
        string name = culture.Name;
        return name.Equals(Chinese, StringComparison.OrdinalIgnoreCase)
            || name.Equals("zh-SG", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase)
            ? Chinese : TraditionalChinese;
    }

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["5 小时额度"] = "5-hour limit", ["每周额度"] = "Weekly limit", ["每月额度"] = "Monthly limit", ["主要额度"] = "Primary limit", ["次要额度"] = "Secondary limit",
        ["账期额度"] = "Billing period limit", ["套餐额度"] = "Plan limit", ["个人预算"] = "Personal budget",
        ["忙时每日额度"] = "Daily busy-hour limit", ["闲时每日额度"] = "Daily idle-hour limit", ["外部模型"] = "Outside models", ["内部模型"] = "Internal models",
        ["5 小时"] = "5-hour", ["每日"] = "Daily", ["每周"] = "Weekly", ["每月"] = "Monthly", ["主要"] = "Primary", ["次要"] = "Secondary",
        ["账期"] = "Billing period", ["套餐"] = "Plan", ["其他"] = "Other",
        ["Cursor 模型"] = "Cursor models", ["其他模型"] = "Other models", ["工具调用"] = "Tool calls",
        ["账户余额"] = "Account balance", ["密钥余额"] = "Key balance", ["今日扣费"] = "Charged today", ["本月扣费"] = "Charged this month", ["预算余额"] = "Budget left", ["密钥累计"] = "Key total",
        ["赠送余额"] = "Granted balance", ["充值余额"] = "Topped-up balance", ["冻结金额"] = "Frozen", ["现金余额"] = "Cash balance", ["代金券余额"] = "Voucher balance",["累计消费"] = "Total cost", ["加油包"] = "Extra usage", ["赠送额度"] = "Bonus quota", ["按量计费"] = "On-demand", ["快速请求"] = "Fast requests", ["额外积分"] = "Extra credits", ["额外 Token"] = "Extra tokens", ["套餐积分"] = "Plan credits", ["加购积分"] = "Add-on credits", ["全部积分"] = "All credits", ["每日积分"] = "Daily credits", ["每月积分"] = "Monthly credits", ["每月登录积分"] = "Monthly login credits", ["每日签到"] = "Daily check-in", ["用户福利"] = "Welcome credits", ["长期积分"] = "Long-term credits", ["即将到期积分"] = "Credits expiring soon", ["成员积分"] = "Member credits", ["企业积分"] = "Organization credits", ["组织资源包"] = "Organization credits", ["本月加油包"] = "Extra usage this month",
        ["个人版"] = "Personal", ["团队版"] = "Team", ["企业版"] = "Enterprise",
        ["创作额度包"] = "Creation pack", ["活动奖励"] = "Activity reward",
        ["个人 Coding"] = "Personal Coding", ["个人 Agent"] = "Personal Agent", ["团队 Coding"] = "Team Coding", ["团队 Agent"] = "Team Agent",
        ["次"] = "calls", ["积分"] = "credits", ["令牌"] = "tokens", ["AFP"] = "AFP",
        ["爱奇艺"] = "iQIYI",
    };

    public static string Label(string text)
    {
        if (text.Length == 0) return text;
        if (IsTraditional) return ToTraditional(text);
        if (!IsEnglish) return text;
        if (text.Contains('·')) return string.Join(" · ", text.Split('·').Select(part => Label(part.Trim())));
        if (Labels.TryGetValue(text, out var english)) return english;
        if (Regex.Match(text, @"^(\d+) 分钟(额度)?$") is { Success: true } minutes)
            return minutes.Groups[1].Value + "-minute" + (minutes.Groups[2].Success ? " limit" : "");
        if (Regex.Match(text, @"^(\d+) 小时(额度)?$") is { Success: true } hours)
            return hours.Groups[1].Value + "-hour" + (hours.Groups[2].Success ? " limit" : "");
        if (text.EndsWith(" 每周", StringComparison.Ordinal)) return text[..^3] + " weekly";
        return text;
    }
}
