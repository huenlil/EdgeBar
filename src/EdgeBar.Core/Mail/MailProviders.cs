namespace EdgeBar.Core.Mail;

public enum MailSignIn { Code, Microsoft }

public sealed record MailProvider(string Id, string NameZh, string NameEn, string Host, MailSignIn SignIn, string[] Domains, string WebMail, string CodePage,
    bool HostByDomain = false, bool LocalUser = false, string[]? OtherHosts = null)
{
    public string Name => Loc.T(NameZh, NameEn);
}

public static class MailProviders
{
    public const string Custom = "imap", Qq = "qq", NetEase = "netease", Exmail = "exmail", ICloud = "icloud", Gmail = "gmail", Sina = "sina", Outlook = "outlook";
    public const string Mobile139 = "139", Telecom189 = "189", Sohu = "sohu", Aliyun = "aliyun", NetEaseVip = "neteasevip";
    public const string Alimail = "alimail", NetEaseWork = "neteaseqiye", Feishu = "feishu", Mail263 = "263";
    public const string Yahoo = "yahoo", Aol = "aol", Yandex = "yandex", MailRu = "mailru", Fastmail = "fastmail", Lark = "lark";
    public const int Port = 993;

    public static IReadOnlyList<MailProvider> All { get; } =
    [
        new(Qq, "QQ 邮箱", "QQ Mail", "imap.qq.com", MailSignIn.Code, ["qq.com", "foxmail.com", "vip.qq.com"], "https://wx.mail.qq.com/", "https://wx.mail.qq.com/account"),
        new(Exmail, "腾讯企业邮", "Tencent Exmail", "imap.exmail.qq.com", MailSignIn.Code, [], "https://exmail.qq.com/", "https://exmail.qq.com/"),
        new(NetEase, "网易邮箱", "NetEase Mail", "imap.163.com", MailSignIn.Code, ["163.com", "126.com", "yeah.net"], "https://mail.163.com/", "https://mail.163.com/", HostByDomain: true),
        new(NetEaseVip, "网易 VIP 邮箱", "NetEase VIP Mail", "imap.vip.163.com", MailSignIn.Code, ["vip.163.com", "vip.126.com", "188.com"], "https://vip.163.com/", "https://vip.163.com/", HostByDomain: true),
        new(NetEaseWork, "网易企业邮箱", "NetEase Business Mail", "imaphz.qiye.163.com", MailSignIn.Code, [], "https://mail.qiye.163.com/", "https://mail.qiye.163.com/", OtherHosts: ["imap.qiye.163.com"]),
        new(Gmail, "Gmail", "Gmail", "imap.gmail.com", MailSignIn.Code, ["gmail.com", "googlemail.com"], "https://mail.google.com/", "https://myaccount.google.com/apppasswords"),
        new(Outlook, "Outlook", "Outlook", "outlook.office365.com", MailSignIn.Microsoft, ["outlook.com", "hotmail.com", "live.com", "msn.com"], "https://outlook.live.com/mail/", "https://outlook.live.com/mail/"),
        new(ICloud, "iCloud 邮件", "iCloud Mail", "imap.mail.me.com", MailSignIn.Code, ["icloud.com", "me.com", "mac.com"], "https://www.icloud.com/mail", "https://account.apple.com/", LocalUser: true),
        new(Sina, "新浪邮箱", "Sina Mail", "imap.sina.com", MailSignIn.Code, ["sina.com", "sina.cn", "vip.sina.com", "vip.sina.cn"], "https://mail.sina.com.cn/", "https://mail.sina.com.cn/", HostByDomain: true),
        new(Sohu, "搜狐邮箱", "Sohu Mail", "imap.sohu.com", MailSignIn.Code, ["sohu.com"], "https://mail.sohu.com/", "https://mail.sohu.com/"),
        new(Mobile139, "139 邮箱", "139 Mail", "imap.139.com", MailSignIn.Code, ["139.com"], "https://mail.10086.cn/", "https://mail.10086.cn/"),
        new(Telecom189, "189 邮箱", "189 Mail", "imap.189.cn", MailSignIn.Code, ["189.cn"], "https://mail.189.cn/", "https://mail.189.cn/"),
        new(Aliyun, "阿里云邮箱", "Alibaba Cloud Mail", "imap.aliyun.com", MailSignIn.Code, ["aliyun.com"], "https://mail.aliyun.com/", "https://mail.aliyun.com/"),
        new(Alimail, "阿里企业邮箱", "Alibaba Mail", "imap.qiye.aliyun.com", MailSignIn.Code, [], "https://qiye.aliyun.com/", "https://qiye.aliyun.com/"),
        new(Feishu, "飞书邮箱", "Feishu Mail", "imap.feishu.cn", MailSignIn.Code, [], "https://www.feishu.cn/mail", ""),
        new(Lark, "Lark 邮箱", "Lark Mail", "imap.larksuite.com", MailSignIn.Code, [], "https://www.larksuite.com/mail", ""),
        new(Mail263, "263 企业邮箱", "263 Business Mail", "imap.263.net", MailSignIn.Code, [], "https://mail.263.net/", "https://mail.263.net/"),
        new(Yahoo, "Yahoo 邮箱", "Yahoo Mail", "imap.mail.yahoo.com", MailSignIn.Code, ["yahoo.com"], "https://mail.yahoo.com/", "https://login.yahoo.com/account/security"),
        new(Aol, "AOL 邮箱", "AOL Mail", "imap.aol.com", MailSignIn.Code, ["aol.com"], "https://mail.aol.com/", "https://login.aol.com/myaccount/security"),
        new(Yandex, "Yandex 邮箱", "Yandex Mail", "imap.yandex.com", MailSignIn.Code, ["yandex.com", "yandex.ru", "ya.ru"], "https://mail.yandex.com/", "https://id.yandex.com/security/app-passwords", LocalUser: true),
        new(MailRu, "Mail.ru", "Mail.ru", "imap.mail.ru", MailSignIn.Code, ["mail.ru", "inbox.ru", "list.ru", "bk.ru", "internet.ru"], "https://e.mail.ru/", "https://e.mail.ru/"),
        new(Fastmail, "Fastmail", "Fastmail", "imap.fastmail.com", MailSignIn.Code, ["fastmail.com"], "https://app.fastmail.com/", "https://app.fastmail.com/settings/security"),
        new(Custom, "其他邮箱", "Other mailbox", "", MailSignIn.Code, [], "", "")
    ];

    public static IEnumerable<MailProvider> Listed => All.Where(provider => provider.Id != Custom);

    public const string EnvelopeIcon = "glyph:mail";
    public static string IconRef(MailProvider provider) => provider.Id == Custom ? EnvelopeIcon : "brand:mail-" + provider.Id;

    public static string DomainNote(MailProvider provider) => provider.Id switch
    {
        Custom => Loc.S("mailproviders.work_school_or_own_mail_by"),
        Gmail => "gmail.com",
        Feishu => Loc.S("mailproviders.lark_in_mainland_china"),
        Lark => Loc.S("mailproviders.your_company_s_own_domain_2"),
        _ when provider.Domains.Length == 0 => Loc.S("mailproviders.your_company_s_own_domain"),
        _ => string.Join(" · ", provider.Domains.Take(2))
    };

    public sealed record Pick(bool Address, string? Domain, MailProvider? Match, IReadOnlyList<MailProvider> Shown);

    public static Pick Choose(string? text)
    {
        string typed = (text ?? "").Trim();
        if (Domain(typed) is { } domain && domain.Contains('.')) return new(true, domain, ForAddress(typed), [.. Listed]);
        if (typed.Length == 0 || typed.Contains('@')) return new(false, null, null, [.. Listed]);
        return new(false, null, null, [.. Listed.Where(provider => Matches(provider, typed))]);
    }

    private static bool Matches(MailProvider provider, string typed)
        => new[] { provider.NameZh, provider.NameEn, DomainNote(provider) }.Concat(provider.Domains).Any(word => word.Contains(typed, StringComparison.OrdinalIgnoreCase));

    public static string SourceName(MailProvider provider, string address)
        => provider.Id == Custom && Domain(address) is { } domain ? domain : provider.Name;

    public static MailProvider Find(string? id) => All.FirstOrDefault(provider => provider.Id == id) ?? All[^1];

    public static MailProvider? ForAddress(string address)
        => Domain(address) is { } domain ? All.FirstOrDefault(provider => provider.Domains.Contains(domain, StringComparer.OrdinalIgnoreCase)) : null;

    public static string? Domain(string address)
    {
        address = address.Trim();
        int at = address.LastIndexOf('@');
        return at > 0 && at < address.Length - 1 && address.IndexOf(' ') < 0 && Host(address[(at + 1)..]) is { } domain ? domain : null;
    }

    public static string HostFor(MailProvider provider, string address)
        => provider.HostByDomain && Domain(address) is { } domain && provider.Domains.Contains(domain, StringComparer.OrdinalIgnoreCase) ? "imap." + domain : provider.Host;

    public static IReadOnlyList<string> HostsFor(MailProvider provider, string address) => [HostFor(provider, address), .. provider.OtherHosts ?? []];

    public static string UserFor(MailProvider provider, string address)
        => provider.LocalUser && address.Trim().LastIndexOf('@') is > 0 and var at ? address.Trim()[..at] : address.Trim();

    public static string? Host(string? text)
    {
        string host = (text ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        return host.Length is > 0 and <= 253 && Uri.CheckHostName(host) == UriHostNameType.Dns && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ? host : null;
    }

    public static string SecretName(MailProvider provider) => provider.Id switch
    {
        ICloud => Loc.S("mailproviders.app_specific_password"),
        Gmail or Yahoo or Aol or Yandex or Fastmail => Loc.S("mailproviders.app_password"),
        MailRu => Loc.S("mailproviders.password_for_external_apps"),
        Exmail => Loc.S("mailproviders.password_or_client_password"),
        Telecom189 => Loc.S("mailproviders.client_password"),
        Sohu => Loc.S("mailproviders.separate_password"),
        Aliyun => Loc.S("mailproviders.mailbox_password"),
        Alimail => Loc.S("mailproviders.password_or_client_security_password"),
        NetEaseWork or Mail263 => Loc.S("mailproviders.password_or_client_authorization_code"),
        Feishu or Lark => Loc.S("mailproviders.dedicated_password"),
        Custom => Loc.S("mailproviders.password_or_authorization_code"),
        Outlook => Loc.S("mailproviders.sign_in_credential"),
        _ => Loc.S("mailproviders.authorization_code")
    };

    public static string StepsHeading(MailProvider provider) => provider.Id switch
    {
        Qq => Loc.S("mailproviders.first_get_an_authorization_code_on_4"),
        NetEase => Loc.S("mailproviders.first_get_an_authorization_code_on_2"),
        Exmail => Loc.S("mailproviders.first_turn_on_imap_on_the_2"),
        Sina => Loc.S("mailproviders.first_get_an_authorization_code_on_5"),
        ICloud => Loc.S("mailproviders.first_generate_an_app_specific_password"),
        Gmail => Loc.S("mailproviders.first_create_an_app_password_on_3"),
        Outlook => Loc.S("mailproviders.first_turn_on_imap_in_outlook"),
        Mobile139 => Loc.S("mailproviders.first_get_an_authorization_code_on"),
        Telecom189 => Loc.S("mailproviders.first_generate_a_client_password_on"),
        Sohu => Loc.S("mailproviders.first_get_a_separate_password_on"),
        Aliyun => Loc.S("mailproviders.first_turn_on_imap_on_the"),
        NetEaseVip => Loc.S("mailproviders.first_get_an_authorization_code_on_3"),
        Alimail => Loc.S("mailproviders.first_generate_a_client_security_passwor"),
        NetEaseWork => Loc.S("mailproviders.first_check_that_imap_is_on"),
        Feishu => Loc.S("mailproviders.first_generate_a_dedicated_password_in"),
        Lark => Loc.S("mailproviders.first_generate_a_dedicated_password_in_2"),
        Mail263 => Loc.S("mailproviders.first_check_the_account_security_setting"),
        Yahoo => Loc.S("mailproviders.first_create_an_app_password_on_4"),
        Aol => Loc.S("mailproviders.first_create_an_app_password_on"),
        Yandex => Loc.S("mailproviders.first_turn_on_imap_and_create"),
        MailRu => Loc.S("mailproviders.first_create_a_password_for_external"),
        Fastmail => Loc.S("mailproviders.first_create_an_app_password_on_2"),
        _ => Loc.S("mailproviders.first_turn_on_imap_on_your")
    };

    public static string[] Steps(MailProvider provider) => provider.Id switch
    {
        Qq =>
        [
            Loc.S("mailproviders.on_the_qq_mail_website_choose"),
            Loc.S("mailproviders.on_the_page_that_opens_choose"),
            Loc.S("mailproviders.under_pop3_imap_smtp_exchange_carddav"),
            Loc.S("mailproviders.enter_the_16_character_code_below")
        ],
        NetEase =>
        [
            Loc.S("mailproviders.on_the_netease_mail_website_choose"),
            Loc.S("mailproviders.turn_on_the_imap_smtp_service"),
            Loc.S("mailproviders.the_code_is_shown_once_enter")
        ],
        Exmail =>
        [
            Loc.S("mailproviders.on_the_exmail_website_open_and"),
            Loc.S("mailproviders.with_on_under_choose_beside_and")
        ],
        Sina =>
        [
            Loc.S("mailproviders.on_the_sina_mail_website_open"),
            Loc.S("mailproviders.turn_on_both_the_authorization_code"),
            Loc.S("mailproviders.the_code_is_shown_once_enter")
        ],
        ICloud =>
        [
            Loc.S("mailproviders.sign_in_at_account_apple_com"),
            Loc.S("mailproviders.under_sign_in_and_security_choose"),
            Loc.S("mailproviders.enter_the_generated_password_below")
        ],
        Gmail =>
        [
            Loc.S("mailproviders.the_google_account_needs_2_step"),
            Loc.S("mailproviders.open_the_app_passwords_page_and"),
            Loc.S("mailproviders.enter_it_below_work_or_school")
        ],
        Outlook =>
        [
            Loc.S("mailproviders.in_outlook_on_the_web_open"),
            Loc.S("mailproviders.choose_sign_in_in_the_browser")
        ],
        Mobile139 =>
        [
            Loc.S("mailproviders.on_the_139_mail_website_choose"),
            Loc.S("mailproviders.choose_under_the_switch_the_text"),
            Loc.S("mailproviders.enter_the_code_below_it_expires")
        ],
        Telecom189 =>
        [
            Loc.S("mailproviders.on_the_189_mail_website_check"),
            Loc.S("mailproviders.open_choose_and_verify_by_scanning"),
            Loc.S("mailproviders.the_password_is_shown_once_enter")
        ],
        Sohu =>
        [
            Loc.S("mailproviders.on_the_sohu_mail_website_open"),
            Loc.S("mailproviders.get_a_separate_password_under_and")
        ],
        Aliyun =>
        [
            Loc.S("mailproviders.on_the_alibaba_cloud_mail_website"),
            Loc.S("mailproviders.enter_the_password_you_sign_in")
        ],
        NetEaseVip =>
        [
            Loc.S("mailproviders.on_the_netease_vip_mail_website"),
            Loc.S("mailproviders.send_the_text_message_the_page"),
            Loc.S("mailproviders.the_code_is_shown_once_enter")
        ],
        Alimail =>
        [
            Loc.S("mailproviders.the_company_s_administrator_has_to"),
            Loc.S("mailproviders.on_the_alibaba_mail_website_choose"),
            Loc.S("mailproviders.turn_on_choose_and_enter_the")
        ],
        NetEaseWork =>
        [
            Loc.S("mailproviders.on_the_netease_business_mail_website"),
            Loc.S("mailproviders.with_on_generate_one_there_and")
        ],
        Feishu =>
        [
            Loc.S("mailproviders.the_company_s_administrator_has_to_3"),
            Loc.S("mailproviders.in_the_feishu_desktop_app_click"),
            Loc.S("mailproviders.choose_the_device_choose_and_enter")
        ],
        Lark =>
        [
            Loc.S("mailproviders.the_company_s_administrator_has_to_2"),
            Loc.S("mailproviders.in_the_lark_desktop_app_click"),
            Loc.S("mailproviders.choose_the_device_choose_generate_and")
        ],
        Mail263 =>
        [
            Loc.S("mailproviders.on_the_263_mail_website_click"),
            Loc.S("mailproviders.with_on_add_a_code_it")
        ],
        Yahoo =>
        [
            Loc.S("mailproviders.sign_in_to_your_yahoo_account"),
            Loc.S("mailproviders.under_external_connections_click_create"),
            Loc.S("mailproviders.enter_the_generated_password_below_some")
        ],
        Aol =>
        [
            Loc.S("mailproviders.sign_in_to_your_aol_account"),
            Loc.S("mailproviders.click_generate_app_password_or_generate"),
            Loc.S("mailproviders.enter_the_generated_password_below")
        ],
        Yandex =>
        [
            Loc.S("mailproviders.in_yandex_mail_s_settings_on"),
            Loc.S("mailproviders.on_the_app_passwords_page_of"),
            Loc.S("mailproviders.the_password_is_shown_once_enter_2")
        ],
        MailRu =>
        [
            Loc.S("mailproviders.on_the_mail_ru_website_open"),
            Loc.S("mailproviders.click_enter_a_name_and_click"),
            Loc.S("mailproviders.enter_the_generated_password_below")
        ],
        Fastmail =>
        [
            Loc.S("mailproviders.on_the_fastmail_website_open_settings"),
            Loc.S("mailproviders.click_new_app_password_choose_mail"),
            Loc.S("mailproviders.enter_the_generated_password_below_the")
        ],
        _ =>
        [
            Loc.S("mailproviders.turn_on_imap_in_the_mailbox"),
            Loc.S("mailproviders.enter_the_imap_server_for_example"),
            Loc.S("mailproviders.if_the_mailbox_signs_in_with")
        ]
    };
}
