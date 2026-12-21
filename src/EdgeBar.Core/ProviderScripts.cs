namespace EdgeBar.Core;

public static class ProviderScripts
{
    public static string For(ProviderId id) => id switch
    {
        ProviderId.OpenRouter => OpenRouter, _ => Example
    };

    public static string Example => Loc.IsEnglish ? ExampleEnglish : Loc.ToChinese(ExampleChinese);

    private const string ExampleChinese = """
        // 定义 fetchUsage(ctx)，返回数组（必填，至少一项）。每项是一条配额，每页两条，点击翻页。
        // 要在名称右侧显示套餐标签，改为返回 { plan: "Pro", items: [ ... ] }：plan 为字符串，选填；items 即下面的数组。
        async function fetchUsage(ctx) {
          // ctx.site：站点地址，字符串，未填写时为空。
          // ctx.secrets.key：API 密钥，字符串，未填写时为空。
          // ctx.language：界面语言，"zh-TW"、"zh-CN" 或 "en-US"。
          // 读取接口：const res = await ctx.http.get(地址, { headers: { ... } }); res.json() 取内容。
          return [
            {
              title: "5 小时",         // 字符串，必填。显示在左上方。
              percent: 35,             // 数字，选填，0–100。决定进度条长度；达到 70 和 90 时分别使用提示色和告警色，并触发额度提醒。不填或为空时，进度条以主题色画满。
              value: "$12.50",         // 字符串，选填。显示在 title 下方、进度条上方；不填或为空时不显示。
              suffix: "已用",          // 字符串，选填。显示在 value 右侧的灰色小字。
              note: "无上限",          // 字符串，选填。与 title 同一行，靠右显示。
              resetAt: "2 时 13 分后"  // 字符串，选填。与 value 同一行，靠右显示，位于进度条上方。
            }
          ];
        }
        """;

    private const string ExampleEnglish = """
        // Define fetchUsage(ctx) and return an array (required, at least one item). Each item is one quota; a page shows two, and a click turns the page.
        // To show a plan tag beside the name, return { plan: "Pro", items: [ ... ] } instead: plan is a string, optional; items is the array below.
        async function fetchUsage(ctx) {
          // ctx.site: the site address, a string; empty when not filled in.
          // ctx.secrets.key: the API key, a string; empty when not filled in.
          // ctx.language: the interface language, "zh-TW", "zh-CN" or "en-US".
          // Reading an API: const res = await ctx.http.get(url, { headers: { ... } }); res.json() returns the content.
          return [
            {
              title: "5-hour",         // String, required. Shown at the top left.
              percent: 35,             // Number, optional, 0–100. Sets the length of the progress bar; at 70 and 90 the bar uses the warning and critical colors and triggers the quota notice. Without it, the bar is filled with the theme color.
              value: "$12.50",         // String, optional. Shown under title, above the progress bar; hidden when missing or empty.
              suffix: "used",          // String, optional. Small grey text to the right of value.
              note: "No limit",        // String, optional. On the same line as title, aligned right.
              resetAt: "in 2h 13m"     // String, optional. On the same line as value, aligned right, above the progress bar.
            }
          ];
        }
        """;

    public const string OpenRouter = """
        async function fetchUsage(ctx) {
          const t = (zh, en) => ctx.language === "en-US" ? en : zh;
          const auth = { headers: { Authorization: "Bearer " + ctx.secrets.key, Accept: "application/json" } };
          function json(res) { try { return res.json(); } catch (e) { return null; } }
          async function tryGet(url) { try { return await ctx.http.get(url, auth); } catch (e) { return null; } }
          const [res, credits] = await Promise.all([ctx.http.get("https://openrouter.ai/api/v1/key", auth), tryGet("https://openrouter.ai/api/v1/credits")]);
          if (res.status === 401) throw new Error(t("OpenRouter 拒绝了这个 API 密钥，请检查密钥是否正确或已被删除。", "OpenRouter rejected this API key. Check that it is correct and has not been deleted."));
          if (res.status !== 200) throw new Error("HTTP " + res.status);
          const body = json(res), data = body && body.data;
          if (!data || typeof data.usage_daily !== "number" || typeof data.usage_monthly !== "number") throw new Error(t("密钥用量字段缺失。", "The key's usage fields are missing."));
          const now = new Date(ctx.now), day = 86400000;
          const today = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
          const nextDay = today + day, nextMonth = Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1);
          // UTC weeks start on Monday.
          const nextWeek = today + ((8 - now.getUTCDay()) % 7 || 7) * day;
          const metrics = [];
          const account = credits && credits.status === 200 ? json(credits) : null;
          if (account && account.data && typeof account.data.total_credits === "number" && typeof account.data.total_usage === "number")
            metrics.push({ id: "account", kind: "balance", label: "账户余额", amount: account.data.total_credits - account.data.total_usage, currency: "USD" });
          const budget = data.effective_budget;
          if (budget && typeof budget.limit_usd === "number" && typeof budget.remaining_usd === "number")
            metrics.push({ id: "budget", kind: "balance", label: budget.scope === "key_limit" ? "密钥余额" : "预算余额",
              amount: budget.remaining_usd, total: budget.limit_usd, currency: "USD", resetAt: budget.resets_at || null, expiresAt: data.expires_at || null });
          else if (typeof data.limit === "number" && typeof data.limit_remaining === "number")
            metrics.push({ id: "key", kind: "balance", label: "密钥余额", amount: data.limit_remaining, total: data.limit, currency: "USD",
              resetAt: { daily: nextDay, weekly: nextWeek, monthly: nextMonth }[data.limit_reset] || null, expiresAt: data.expires_at || null });
          metrics.push({ id: "today", kind: "spend", label: "今日扣费", amount: Math.max(0, data.usage_daily), currency: "USD", resetAt: nextDay });
          metrics.push({ id: "month", kind: "spend", label: "本月扣费", amount: Math.max(0, data.usage_monthly), currency: "USD", resetAt: nextMonth });
          return { scope: metrics[0].id === "account" ? "account" : "key", metrics };
        }
        """;
}
