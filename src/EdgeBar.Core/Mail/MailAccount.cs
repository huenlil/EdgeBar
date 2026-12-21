using EdgeBar.Core.Notices;

namespace EdgeBar.Core.Mail;

public sealed class MailAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Provider { get; set; } = "";
    public string Address { get; set; } = "";
    public string Host { get; set; } = "";
    public string UserName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Guid Secret { get; set; }

    public MailAccount Copy() => (MailAccount)MemberwiseClone();

    public string AppKey => NoticeKeys.Internal("mail:" + Id.ToString("N"));

#if ENABLE_MAIL
    public MailEndpoint? Endpoint()
    {
        var provider = MailProviders.Find(Provider);
        string host = provider.Id == MailProviders.Custom ? Host.Trim()
            : MailProviders.HostsFor(provider, Address) is var hosts && hosts.Contains(Host.Trim()) ? Host.Trim() : hosts[0];
        string user = UserName.Trim().Length > 0 ? UserName.Trim() : MailProviders.UserFor(provider, Address);
        return host.Length == 0 || user.Length == 0 ? null : new MailEndpoint(host, MailProviders.Port, user);
    }
#endif

    public string Signature => $"{Provider}|{Address}|{Host}|{UserName}|{Secret:N}";

    public static List<MailAccount> Normalize(IEnumerable<MailAccount?>? accounts)
    {
        var kept = new List<MailAccount>();
        foreach (var account in accounts ?? [])
        {
            if (account is null) continue;
#if ENABLE_MAIL
            account.Provider = MailProviders.Find(account.Provider).Id;
            account.Address = Clean(account.Address, 254); account.Host = MailProviders.Host(account.Host) ?? ""; account.UserName = Clean(account.UserName, 254);
#else
            account.Provider = Clean(account.Provider, 64);
            account.Address = Clean(account.Address, 254); account.Host = Clean(account.Host, 253); account.UserName = Clean(account.UserName, 254);
#endif
            if (account.Id == Guid.Empty || account.Address.Length == 0 || kept.Any(other => other.Id == account.Id)) continue;
            kept.Add(account);
        }
        return kept;
    }

    private static string Clean(string? text, int max)
    {
        string clean = new([.. (text ?? "").Trim().Where(c => !char.IsControl(c))]);
        return clean.Length > max ? clean[..max] : clean;
    }
}

#if ENABLE_MAIL
public static class MailNotices
{
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(10);
    public const int MaxText = 20_000;
    public const string WholeMark = ":whole";

    public static NoticeInput Notice(MailAccount account, MailMessage message, DateTimeOffset now)
    {
        var provider = MailProviders.Find(account.Provider);
        string from = message.FromName.Length > 0 ? message.FromName : message.FromAddress.Length > 0 ? message.FromAddress : Loc.S("mailaccount.unknown_sender");
        string subject = message.Subject.Length > 0 ? message.Subject : Loc.S("mailaccount.no_subject");
        bool whole = message.Text is { Length: <= MaxText };
        string words = message.Text is null ? message.Preview : whole ? message.Text
            : message.Text[..(char.IsHighSurrogate(message.Text[MaxText - 1]) ? MaxText - 1 : MaxText)].TrimEnd() + "…";
        return new()
        {
            Origin = NoticeOrigin.Internal, AppKey = account.AppKey, AppName = MailProviders.SourceName(provider, account.Address), Context = account.Address,
            IconRef = MailProviders.IconRef(provider),
            InstanceKey = $"mail:{account.Id:N}:{message.UidValidity}:{message.Uid}" + (whole ? WholeMark : ""),
            Title = from, Body = words.Length > 0 ? subject + "\n" + words : subject,
            CreatedAt = message.Date, Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail },
            Missed = now - message.Date > Late,
            Actions = provider.WebMail.Length > 0 ? [new NoticeAction("open-mail", Loc.S("mailaccount.open_mailbox"), NoticeActionKind.Open, provider.WebMail)] : []
        };
    }
}
#endif
