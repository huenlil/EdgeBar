using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EdgeBar.Core;

public sealed record TokenPrices(decimal Input, decimal Output, decimal? CacheRead, decimal? CacheWrite, decimal? CacheWriteHour);
public sealed record PriceTier(long MinimumPromptTokens, TokenPrices Prices);
public sealed record ModelPrice(string Model, TokenPrices Prices, IReadOnlyList<PriceTier> Tiers)
{
    public TokenPrices? OffPeakPrices { get; init; }
}
public enum RecoveryStatus { Recovered, TooFewRecords, Undetermined, Inconsistent }
public sealed record PriceRecovery(RecoveryStatus Status, TokenPrices? Prices, int Records, int Needed);
public sealed record CostSummary(decimal Amount, int Reported, int Estimated, int Unpriced, int Fitted = 0)
{
    public bool HasValue => Reported + Estimated + Fitted > 0;
    public bool IsEstimate => Estimated > 0;
}

public sealed partial class Pricing : IDisposable
{
    [GeneratedRegex(@"^(mx)?(fp|int|bf)\d+$|^unknown$")] private static partial Regex QuantTagRegex();
    [GeneratedRegex(@"(?<=\d)\.(?=\d)")] private static partial Regex ClaudeDotRegex();
    [GeneratedRegex(@"^([a-z0-9-]+/)?seed-\d", RegexOptions.CultureInvariant)] private static partial Regex SeedNameRegex();
    [GeneratedRegex(@"^(doubao|dola)-(?=seed-)")] private static partial Regex SeedPrefixRegex();
    [GeneratedRegex(@"^((?:[a-z0-9-]+/)?seed-\d+)-(\d+)(?=-|$)")] private static partial Regex SeedVersionRegex();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/+\-]{0,199}$")] private static partial Regex ValidModelIdRegex();
    [GeneratedRegex(@"-\d{8}$")] private static partial Regex Dated8Regex();
    [GeneratedRegex(@"-(0[1-9]|1[0-2])(0[1-9]|[12]\d|3[01])$")] private static partial Regex Dated4Regex();
    [GeneratedRegex(@"^(google/)?gemini-\d[\d.]*-pro$")] private static partial Regex GeminiProRegex();
    [GeneratedRegex(@"^(?<vendor>google/)?gemini[ -](?<family>[a-z]+)(?: \((?:low|medium|high|xhigh)\)|-(?:low|medium|high|xhigh))?$")]
    private static partial Regex GeminiAliasRegex();
    [GeneratedRegex("^[a-z]+$")] private static partial Regex LowerLettersRegex();
    [GeneratedRegex(@"^(?<base>[a-z0-9.\-]+?)-auto\(.*\)$")] private static partial Regex MaasAutoRegex();
    [GeneratedRegex(@"(-ga)?-(\d{4}|\d{6}|\d{8})$")] private static partial Regex MaasReleaseRegex();
    [GeneratedRegex(@"(?<=[a-z]?\d{1,2})-(?=\d{1,2}(-[a-z]|$))")] private static partial Regex MaasVersionDashRegex();
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    private sealed record MatchedPrice(ModelPrice? Model, bool IsManual, TokenPrices? EffectiveBase);
    public const string Source = "https://openrouter.ai/api/v1/models";
    private static readonly ModelPrice[] BuiltIn = [];
    private static TokenPrices PerMillion(decimal input, decimal output, decimal cacheRead) =>
        new(input / 1_000_000m, output / 1_000_000m, cacheRead / 1_000_000m, input / 1_000_000m, input / 1_000_000m);
    private static ModelPrice Flat(string model, decimal input, decimal output, decimal cacheRead) => new(model, PerMillion(input, output, cacheRead), []);
    private static ModelPrice DeepSeek(string model, decimal input, decimal output, decimal cacheRead)
    {
        static TokenPrices Prices(decimal input, decimal output, decimal cacheRead)
            => new(input / 1_000_000m, output / 1_000_000m, cacheRead / 1_000_000m, input / 1_000_000m, input / 1_000_000m);
        return new(model, Prices(input, output, cacheRead), []) { OffPeakPrices = Prices(input / 2, output / 2, cacheRead / 2) };
    }
    internal static IReadOnlyList<ModelPrice> BuiltInModels => BuiltIn;
    public static string PeakHours => Loc.S("pricing.peak_9_00_12_00_and");
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(1);
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _cacheFile;
    private readonly string _manualFile;
    private readonly string _officialFile;
    private readonly object _sync = new();
    private readonly Dictionary<string, ModelPrice> _remote = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ModelPrice> _manual = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModelPrice> _official = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<ModelPrice> _unofficial = new(ReferenceEqualityComparer.Instance);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _wanted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _officialAsked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _now;
    private int _version;
    private readonly SemaphoreSlim _gate = new(1);
    private DateTimeOffset? _lastAttempt;
    private Dictionary<string, ModelPrice> _lookup = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, HashSet<string>> _tiers = new(StringComparer.Ordinal);
    private System.Collections.Concurrent.ConcurrentDictionary<string, ModelPrice?> _found = new(StringComparer.Ordinal);
    private System.Collections.Concurrent.ConcurrentDictionary<string, ModelPrice?> _maas = new(StringComparer.Ordinal);
    private System.Collections.Concurrent.ConcurrentDictionary<(string Model, string? PriceModel, byte Kind), MatchedPrice> _matched = new();
    public int ModelCount => Models.Count;
    public DateTimeOffset? UpdatedAt { get; private set; }
    public string? LastError { get; private set; }
    public string? ManualLoadWarning { get; private set; }
    public event Action? Changed;
    private volatile IReadOnlyList<ModelPrice> _models = [];
    public IReadOnlyList<ModelPrice> Models => _models;
    public bool IsManual(string model) { lock (_sync) return _manual.ContainsKey(Normalize(model)); }
    public IReadOnlyList<ModelPrice> ManualModels { get { lock (_sync) return [.. _manual.Values.OrderBy(m => m.Model, StringComparer.OrdinalIgnoreCase)]; } }
    public bool IsStale => UpdatedAt is not { } at || _now() is var now && (at > now || now - at >= RefreshInterval);

    public Pricing(string directory, HttpClient? http = null, Func<DateTimeOffset>? now = null)
    {
        _cacheFile = Path.Combine(directory, "model-prices.json");
        _manualFile = Path.Combine(directory, "manual-model-prices.json");
        _officialFile = Path.Combine(directory, OfficialFile);
        _http = http ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        _ownsHttp = http is null; _now = now ?? (() => DateTimeOffset.UtcNow);
        bool stamped = false;
        try
        {
            if (File.Exists(_cacheFile))
            {
                using var cache = JsonDocument.Parse(File.ReadAllText(_cacheFile));
                var timestamp = cache.RootElement.Get("updatedAt").Date();
                stamped = cache.RootElement.Get("stamp").Text() == CacheStamp;
                if (timestamp is null) throw new InvalidDataException();
                var stored = cache.RootElement.Get("models");
                var models = stored.ValueKind == JsonValueKind.Array
                    ? stored.Deserialize<List<ModelPrice>>()?.Where(ValidModel).ToArray() ?? []
                    : Parse(cache.RootElement.Get("catalog"));
                if (models.Count == 0) throw new InvalidDataException();
                SetCatalog(models, timestamp.Value, rebuild: false);
                if (stamped && timestamp <= _now()) _lastAttempt = timestamp;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        { LastError = Loc.S("pricing.the_price_cache_is_unavailable"); }
        try
        {
            if (File.Exists(_manualFile))
            {
                var models = JsonSerializer.Deserialize<List<ModelPrice>>(File.ReadAllText(_manualFile));
                if (models is null || models.Any(m => !ValidModel(m)) || models.Select(m => Normalize(m.Model)).Distinct().Count() != models.Count)
                    throw new InvalidDataException();
                _manual = models.ToDictionary(m => Normalize(m.Model), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        { ManualLoadWarning = Loc.S("pricing.the_prices_added_by_hand_could"); }
        try
        {
            var saved = File.Exists(_officialFile) ? _officialFile : Path.Combine(directory, LegacyOfficialFile);
            if (File.Exists(saved))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(saved));
                var models = (doc.RootElement.Get("models").Deserialize<List<ModelPrice?>>() ?? [])
                    .Where(m => m is not null && ValidModel(m) && m.Model.Contains('/')).Select(m => m!).ToList();
                var savedAt = doc.RootElement.Get("updatedAt").Date();
                lock (_sync)
                {
                    foreach (var model in models) _official[Normalize(model.Model)] = model;
                    if (savedAt is { } asked && asked <= _now())
                        foreach (var model in models.Select(m => m.Model).SelectMany(m => new[] { m, OfficialBase(m) })) _officialAsked[model] = asked;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { }
        lock (_sync) RebuildLookup();
    }

    public async Task<bool> RefreshAsync(bool force = false, CancellationToken cancellation = default)
    {
        if (!force) return false;
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var before = Volatile.Read(ref _version);
            var now = _now();
            if (force || _lastAttempt is not { } previous || now - previous >= RefreshInterval || now < previous) await RefreshCatalogAsync(now, cancellation).ConfigureAwait(false);
            await RefreshOfficialAsync(force, cancellation).ConfigureAwait(false);
            return Volatile.Read(ref _version) != before;
        }
        finally { _gate.Release(); }
    }

    private async Task RefreshCatalogAsync(DateTimeOffset now, CancellationToken cancellation)
    {
        _lastAttempt = now;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Source);
            request.Headers.UserAgent.ParseAdd("EdgeBar/0.1.0");
            using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            using var catalog = JsonDocument.Parse(json);
            var models = Parse(catalog.RootElement);
            var updated = _now();
            SetCatalog(models, updated); LastError = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
                var temporary = _cacheFile + ".tmp";
                string payload;
                lock (_sync) payload = JsonSerializer.Serialize(new { updatedAt = updated, stamp = CacheStamp, models = _remote.Values.ToArray() });
                await File.WriteAllTextAsync(temporary, payload, cancellation).ConfigureAwait(false);
                File.Move(temporary, _cacheFile, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastError = Loc.S("pricing.prices_were_updated_but_the_cache"); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidDataException)
        { LastError = ModelCount > 0 ? Loc.S("pricing.update_failed_cached_prices_are_used") : Loc.S("pricing.prices_are_not_available_yet"); }
    }

    private static readonly string CacheStamp = ApplicationVersion.Current;
    public const string OfficialFile = "official-prices.json", LegacyOfficialFile = "moonshot-prices.json";
    public static readonly IReadOnlyList<string> OfficialModels = [];
    private static readonly HashSet<string> OfficialIds = [];
    private static readonly Dictionary<string, string[]> OfficialSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = ["google-ai-studio", "google-vertex"], ["x-ai"] = ["xai"], ["mistralai"] = ["mistral"],
        ["amazon"] = ["amazon-bedrock"]
    };
    private const int OfficialBatch = 16;
    public static string EndpointsSource(string model) => $"https://openrouter.ai/api/v1/models/{model}/endpoints";

    private async Task RefreshOfficialAsync(bool force, CancellationToken cancellation)
    {
        var now = _now();
        string[] due;
        lock (_sync)
            due = OfficialModels.Concat(_wanted.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(model => force || !_officialAsked.TryGetValue(model, out var asked) || now - asked >= RefreshInterval || now < asked)
                .Take(OfficialBatch).ToArray();
        if (due.Length == 0) return;
        lock (_sync) foreach (var model in due) _officialAsked[model] = now;
        var found = new System.Collections.Concurrent.ConcurrentBag<ModelPrice>();
        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellation }, async (model, ct) =>
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, EndpointsSource(model));
                request.Headers.UserAgent.ParseAdd("EdgeBar/0.1.0");
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                foreach (var price in ParseOfficial(doc.RootElement, model)) found.Add(price);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException) { }
        }).ConfigureAwait(false);
        if (found.IsEmpty) return;
        string payload;
        lock (_sync)
        {
            foreach (var group in found.GroupBy(m => OfficialBase(m.Model)))
            {
                foreach (var key in _official.Keys.Where(k => OfficialBase(k) == group.Key).ToList()) _official.Remove(key);
                foreach (var model in group) _official[Normalize(model.Model)] = model;
            }
            RebuildLookup();
            payload = JsonSerializer.Serialize(new { updatedAt = _now(), models = _official.Values.ToArray() });
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_officialFile)!);
            var temporary = _officialFile + ".tmp";
            await File.WriteAllTextAsync(temporary, payload, cancellation).ConfigureAwait(false);
            File.Move(temporary, _officialFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    private static string OfficialBase(string model)
    {
        var key = Normalize(model);
        return key.EndsWith("-highspeed", StringComparison.Ordinal) ? key[..^"-highspeed".Length] : key;
    }

    public static IReadOnlyList<ModelPrice> ParseOfficial(JsonElement root, string model)
    {
        var prices = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        var maker = model.TrimStart('~');
        maker = maker.Contains('/') ? maker[..maker.IndexOf('/')] : "";
        if (maker.Length == 0) return [];
        string[] slugs = OfficialSlugs.TryGetValue(maker, out var others) ? others : [maker];
        foreach (var endpoint in root.Get("data").Get("endpoints").Items())
        {
            var tag = endpoint.Get("tag").Text().Trim().ToLowerInvariant();
            if (!slugs.Contains(tag.Contains('/') ? tag[..tag.IndexOf('/')] : tag, StringComparer.OrdinalIgnoreCase)) continue;
            var words = tag.Contains('/') ? tag[(tag.IndexOf('/') + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries) : [];
            string? id = words.Contains("highspeed") ? model + "-highspeed"
                : words.All(word => QuantTagRegex().IsMatch(word)) ? model : null;
            if (id is null || prices.ContainsKey(id) || ReadModel(id, endpoint.Get("pricing")) is not { } price) continue;
            prices[id] = price;
        }
        return prices.Values.ToArray();
    }

    public static IReadOnlyList<ModelPrice> Parse(JsonElement catalog)
    {
        var models = new List<ModelPrice>();
        foreach (var item in catalog.Get("data").Items())
        {
            var id = item.Get("id").Text();
            if (string.IsNullOrWhiteSpace(id) || !id.Contains('/') || ReadModel(id, item.Get("pricing")) is not { } model) continue;
            models.Add(model);
        }
        if (models.Count == 0) throw new InvalidDataException("No usable model prices.");
        return models;
    }
    private static ModelPrice? ReadModel(string id, JsonElement pricing)
    {
        if (ReadPrice(pricing, "prompt") is not { } input || ReadPrice(pricing, "completion") is not { } output) return null;
        var prices = new TokenPrices(input, output, ReadPrice(pricing, "input_cache_read"), ReadPrice(pricing, "input_cache_write"), ReadPrice(pricing, "input_cache_write_1h"));
        var tiers = new List<PriceTier>();
        foreach (var tier in pricing.Get("overrides").Items())
        {
            if (tier.Get("min_prompt_tokens").Number() is not { } threshold || threshold < 0 || threshold > 1e15) continue;
            tiers.Add(new((long)threshold, new(ReadPrice(tier, "prompt") ?? input, ReadPrice(tier, "completion") ?? output,
                ReadPrice(tier, "input_cache_read") ?? prices.CacheRead, ReadPrice(tier, "input_cache_write") ?? prices.CacheWrite,
                ReadPrice(tier, "input_cache_write_1h") ?? prices.CacheWriteHour)));
        }
        return new(id, prices, tiers.OrderBy(x => x.MinimumPromptTokens).ToArray());
    }
    private static decimal? ReadPrice(JsonElement pricing, string name)
    {
        var field = pricing.Get(name);
        string? value = field.ValueKind == JsonValueKind.Number ? field.GetRawText() : field.ValueKind == JsonValueKind.String ? field.GetString() : null;
        return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var price) && price is >= 0 and <= 1_000 ? price : null;
    }
    private static string Normalize(string model)
    {
        var value = model.Trim().ToLowerInvariant();
        return value.StartsWith("claude-", StringComparison.Ordinal) || value.StartsWith("anthropic/claude-", StringComparison.Ordinal)
            ? ClaudeDotRegex().Replace(value, "-") : value;
    }
    private static string LookupKey(string model)
    {
        var key = SeedPrefixRegex().Replace(Normalize(model), "");
        return SeedNameRegex().IsMatch(key) ? SeedVersionRegex().Replace(key, "$1.$2") : key;
    }
    private void SetCatalog(IReadOnlyList<ModelPrice> models, DateTimeOffset updated, bool rebuild = true)
    {
        lock (_sync)
        {
            foreach (var model in models) _remote[Normalize(model.Model)] = model;
            UpdatedAt = updated;
            if (rebuild) RebuildLookup();
        }
    }
    private void RebuildLookup()
    {
        var merged = MergedModels();
        var models = merged.Values.ToArray();
        var lookup = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models) lookup[LookupKey(model.Model)] = model;
        foreach (var alias in models.GroupBy(x => LookupKey(x.Model[(x.Model.IndexOf('/') + 1)..])))
            if (alias.Count() == 1) lookup.TryAdd(alias.Key, alias.Single());
        foreach (var remote in _remote.Values)
            if (_manual.TryGetValue(Normalize(remote.Model[(remote.Model.IndexOf('/') + 1)..]), out var manual))
                lookup.TryAdd(LookupKey(remote.Model), manual);
        var tiers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var model in models)
        {
            var id = Normalize(model.Model); id = id[(id.IndexOf('/') + 1)..];
            if (id.IndexOf(':') is var colon and >= 0) id = id[..colon];
            var segments = id.Split('-');
            if (Shape(segments) is not { } shape) continue;
            if (!tiers.TryGetValue(shape.Family, out var words)) tiers[shape.Family] = words = new(StringComparer.Ordinal);
            foreach (var word in segments[(shape.Version + 1)..]) if (word.Length > 0 && !char.IsDigit(word[0])) words.Add(word);
        }
        var unofficial = new HashSet<ModelPrice>(ReferenceEqualityComparer.Instance);
        foreach (var model in models)
            if (OfficialIds.Contains(Normalize(model.Model)) && _remote.TryGetValue(Normalize(model.Model), out var remote) && ReferenceEquals(remote, model)) unofficial.Add(model);
        _unofficial = unofficial;
        Interlocked.Increment(ref _version);
        _lookup = lookup; _tiers = tiers; _found = new(StringComparer.Ordinal); _maas = new(StringComparer.Ordinal); _matched = new();
        Array.Sort(models, static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Model, b.Model));
        _models = Array.AsReadOnly(models);
        Changed?.Invoke();
    }
    private Dictionary<string, ModelPrice> MergedModels()
    {
        var merged = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in _remote)
        {
            var bare = Normalize(model.Value.Model[(model.Value.Model.IndexOf('/') + 1)..]);
            if (!_manual.ContainsKey(model.Key) && !_manual.ContainsKey(bare)) merged[model.Key] = model.Value;
        }
        foreach (var model in _official)
            if (!_manual.ContainsKey(model.Key) && !_manual.ContainsKey(Normalize(model.Value.Model[(model.Value.Model.IndexOf('/') + 1)..]))) merged[model.Key] = model.Value;
        var manualNames = _manual.Values.Select(m => Normalize(m.Model[(m.Model.IndexOf('/') + 1)..])).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var model in BuiltIn)
            if (!manualNames.Contains(Normalize(model.Model))) merged[Normalize(model.Model)] = model;
        foreach (var model in _manual) merged[model.Key] = model.Value;
        return merged;
    }
    private static bool ValidPrices(TokenPrices? prices) => prices is not null &&
        prices.Input is >= 0 and <= 1000 && prices.Output is >= 0 and <= 1000 &&
        (prices.CacheRead is null or >= 0 and <= 1000) && (prices.CacheWrite is null or >= 0 and <= 1000) &&
        (prices.CacheWriteHour is null or >= 0 and <= 1000);
    private static bool ValidModel(ModelPrice? model) => model is not null && !string.IsNullOrWhiteSpace(model.Model) &&
        ValidPrices(model.Prices) && model.Tiers is not null && model.Tiers.All(t => t is not null && t.MinimumPromptTokens >= 0 && ValidPrices(t.Prices)) &&
        (model.OffPeakPrices is null || ValidPrices(model.OffPeakPrices));

    public bool TrySetManual(string model, TokenPrices prices, bool replaceExisting, out string? error)
    {
        error = null; model = model.Trim();
        if (!ValidModelIdRegex().IsMatch(model))
        { error = Loc.S("pricing.enter_a_valid_model_id_letters"); return false; }
        if (!ValidPrices(prices)) { error = Loc.S("pricing.prices_must_be_zero_or_positive"); return false; }
        lock (_sync)
        {
            if (ManualLoadWarning is not null) { error = ManualLoadWarning + Loc.S("pricing.repair_that_file_first"); return false; }
            var key = Normalize(model);
            var match = Find(model) ?? _manual.GetValueOrDefault(Normalize(model[(model.IndexOf('/') + 1)..]));
            if (!replaceExisting && match is not null) { error = Loc.S("pricing.this_model_already_exists_edit_the"); return false; }
            if (replaceExisting && (match is null || Normalize(match.Model) != key))
            { error = Loc.S("pricing.the_model_has_changed_open_the"); return false; }
            var next = new Dictionary<string, ModelPrice>(_manual, StringComparer.OrdinalIgnoreCase)
            { [key] = new(model, prices, []) };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_manualFile)!);
                var temporary = _manualFile + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(next.Values.ToArray(), IndentedJson));
                File.Move(temporary, _manualFile, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { error = Loc.S("pricing.the_prices_added_by_hand_could_2"); return false; }
            _manual = next; RebuildLookup(); return true;
        }
    }
    public int MergeManual(IEnumerable<ModelPrice> models)
    {
        int merged = 0;
        lock (_sync)
        {
            if (ManualLoadWarning is not null) return -1;
            var next = new Dictionary<string, ModelPrice>(_manual, StringComparer.OrdinalIgnoreCase);
            foreach (var model in models)
            {
                if (!ValidModel(model) || !ValidModelIdRegex().IsMatch(model.Model.Trim())) continue;
                next[Normalize(model.Model)] = new(model.Model.Trim(), model.Prices, []);
                merged++;
            }
            if (merged == 0) return 0;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_manualFile)!);
                var temporary = _manualFile + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(next.Values.ToArray(), IndentedJson));
                File.Move(temporary, _manualFile, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
            _manual = next; RebuildLookup();
        }
        Changed?.Invoke();
        return merged;
    }
    public ModelPrice? Find(string model)
    {
        var found = _found; var lookup = _lookup;
        if (found.TryGetValue(model, out var known)) return known;
        string key = LookupKey(model);
        string undated = Dated8Regex().Replace(key, "");
        if (undated == key && SeedNameRegex().IsMatch(key)) undated = Dated4Regex().Replace(key, "");
        var price = lookup.TryGetValue(key, out var exact) ? exact : undated != key && lookup.TryGetValue(undated, out var dated) ? dated : null;
        found[model] = price;
        return price;
    }
    public ModelPrice? Match(TokenEntry entry) => MatchCached(entry).Model;

    private MatchedPrice MatchCached(TokenEntry entry)
    {
        byte kind = entry.Key.StartsWith("ag:", StringComparison.Ordinal) ? (byte)1 : (byte)0;
        var cache = _matched;
        var cacheKey = (entry.Model, entry.PriceModel, kind);
        if (cache.TryGetValue(cacheKey, out var cached)) return cached;

        var model = Find(entry.PriceModel ?? entry.Model) ?? (entry.PriceModel is null ? null : Find(entry.Model));
        model ??= FindGeminiAlias(entry.PriceModel ?? entry.Model);
        if (model is null && MaasName(Normalize(entry.Model)) is { } maas) model = FindMaas(maas);
        else if (model is null && kind == 1)
            model = FindAntigravityBase(entry.PriceModel ?? entry.Model) ?? (entry.PriceModel is { } family ? FindGeminiFamily(family) : null);
        bool isManual = false;
        TokenPrices? effectiveBase = null;
        if (model is not null)
        {
            var normalized = Normalize(model.Model);
            isManual = _manual.TryGetValue(normalized, out var manual) && ReferenceEquals(manual, model);
            if (model.Model.Contains('/') && !_manual.ContainsKey(normalized)) _wanted.TryAdd(OfficialBase(model.Model), 0);
            effectiveBase = isManual ? ApplyManualDefaults(model.Prices) : model.Prices;
        }
        return cache[cacheKey] = new MatchedPrice(model, isManual, effectiveBase);
    }

    private static TokenPrices ApplyManualDefaults(TokenPrices prices)
    {
        var write = prices.CacheWrite ?? prices.Input;
        return prices with { CacheRead = prices.CacheRead ?? 0, CacheWrite = write, CacheWriteHour = prices.CacheWriteHour ?? write };
    }
    public TokenPrices Effective(ModelPrice model, TokenPrices prices)
    {
        if (!_manual.TryGetValue(Normalize(model.Model), out var manual) || !ReferenceEquals(manual, model)) return prices;
        return ApplyManualDefaults(prices);
    }
    public decimal? Estimate(TokenEntry entry)
    {
        if (entry.ReportedCostUsd is { } reported) return reported;
        var matched = MatchCached(entry);
        if (matched.Model is not { } model) return null;
        TokenPrices prices;
        if (model.OffPeakPrices is { } off && !IsPeak(entry.Time))
            prices = matched.IsManual ? ApplyManualDefaults(off) : off;
        else if (model.Tiers.Count > 0)
        {
            long prompt = entry.Input + entry.CacheRead + entry.CacheWrite + entry.CacheWriteHour;
            TokenPrices? tierPrices = null;
            for (int i = model.Tiers.Count - 1; i >= 0; i--)
                if (prompt >= model.Tiers[i].MinimumPromptTokens) { tierPrices = model.Tiers[i].Prices; break; }
            prices = tierPrices is not null ? (matched.IsManual ? ApplyManualDefaults(tierPrices) : tierPrices) : matched.EffectiveBase!;
        }
        else prices = matched.EffectiveBase!;
        if ((entry.CacheRead > 0 && prices.CacheRead is null) || (entry.CacheWrite > 0 && prices.CacheWrite is null) || (entry.CacheWriteHour > 0 && prices.CacheWriteHour is null)) return null;
        return entry.Input * prices.Input + entry.Output * prices.Output + entry.CacheRead * (prices.CacheRead ?? 0) +
            entry.CacheWrite * (prices.CacheWrite ?? 0) + entry.CacheWriteHour * (prices.CacheWriteHour ?? 0);
    }
    private static bool IsPeak(DateTimeOffset time)
    {
        var beijing = time.ToOffset(TimeSpan.FromHours(8));
        if (beijing.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        var at = beijing.TimeOfDay;
        return at >= TimeSpan.FromHours(9) && at < TimeSpan.FromHours(12) || at >= TimeSpan.FromHours(14) && at < TimeSpan.FromHours(18);
    }
    public static PriceRecovery FromReported(IEnumerable<TokenEntry> source)
    {
        var entries = source.Where(t => t.ReportedCostUsd is not null && t.Total > 0).ToArray();
        Func<TokenEntry, long>[] counts = [t => t.Input, t => t.Output, t => t.CacheRead, t => t.CacheWrite, t => t.CacheWriteHour];
        var used = Enumerable.Range(0, counts.Length).Where(c => entries.Any(t => counts[c](t) > 0)).ToArray();
        int k = used.Length, needed = k + 3;
        PriceRecovery Failed(RecoveryStatus status) => new(status, null, entries.Length, needed);
        if (entries.Length < needed) return Failed(RecoveryStatus.TooFewRecords);
        if (!used.Contains(0) || !used.Contains(1)) return Failed(RecoveryStatus.Undetermined);
        var scale = used.Select(c => (double)entries.Max(t => counts[c](t))).ToArray();
        var a = new double[k, k + 1];
        foreach (var entry in entries)
        {
            var x = used.Select((c, i) => counts[c](entry) / scale[i]).ToArray();
            double y = (double)entry.ReportedCostUsd!.Value;
            for (int i = 0; i < k; i++)
            {
                for (int j = 0; j < k; j++) a[i, j] += x[i] * x[j];
                a[i, k] += x[i] * y;
            }
        }
        double largest = Enumerable.Range(0, k).Max(i => a[i, i]);
        for (int p = 0; p < k; p++)
        {
            int best = p;
            for (int r = p + 1; r < k; r++) if (Math.Abs(a[r, p]) > Math.Abs(a[best, p])) best = r;
            for (int c = 0; c <= k; c++) (a[p, c], a[best, c]) = (a[best, c], a[p, c]);
            if (Math.Abs(a[p, p]) < 1e-10 * largest) return Failed(RecoveryStatus.Undetermined);
            for (int r = 0; r < k; r++)
                if (r != p) { double f = a[r, p] / a[p, p]; for (int c = p; c <= k; c++) a[r, c] -= f * a[p, c]; }
        }
        var prices = new double[k];
        for (int i = 0; i < k; i++)
        {
            prices[i] = a[i, k] / a[i, i] / scale[i];
            if (prices[i] < -1e-12) return Failed(RecoveryStatus.Inconsistent);
        }
        foreach (var entry in entries)
        {
            double predicted = used.Select((c, i) => counts[c](entry) * prices[i]).Sum(), actual = (double)entry.ReportedCostUsd!.Value;
            if (Math.Abs(predicted - actual) > 1e-6 + 1e-6 * actual) return Failed(RecoveryStatus.Inconsistent);
        }
        decimal? Price(int category) => Array.IndexOf(used, category) is var i and >= 0 ? (decimal)Math.Round(Math.Max(0, prices[i]) * 1e6, 6) / 1_000_000m : null;
        return new(RecoveryStatus.Recovered, new(Price(0)!.Value, Price(1)!.Value, Price(2), Price(3), Price(4)), entries.Length, needed);
    }
    public CostSummary Summarize(IEnumerable<TokenEntry> entries)
    {
        decimal amount = 0; int reported = 0, estimated = 0, unpriced = 0, fitted = 0;
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Model) && entry.Total == 0 && entry.ReportedCostUsd is null) continue;
            if (Estimate(entry) is not { } price) { unpriced++; continue; }
            amount += price;
            if (entry.FittedCost) fitted++; else if (entry.ReportedCostUsd is not null) reported++; else estimated++;
        }
        return new(amount, reported, estimated, unpriced, fitted);
    }
    private ModelPrice? FindAntigravityBase(string model)
    {
        var key = Normalize(model);
        var vendor = key[..(key.IndexOf('/') + 1)];
        var segments = key[vendor.Length..].Split('-');
        if (Shape(segments) is not { } shape) return null;
        var tiers = _tiers;
        for (int length = segments.Length; length > shape.Version; length--)
        {
            if (length < segments.Length && (segments[length].Length == 0 || char.IsDigit(segments[length][0]))) continue;
            var candidate = vendor + string.Join('-', segments[..length]);
            var price = length < segments.Length ? Find(candidate) : null;
            if (price is null && GeminiProRegex().IsMatch(candidate)) price = Find(candidate + "-preview");
            if (price is null) continue;
            return tiers.TryGetValue(shape.Family, out var words) && segments[length..].Any(words.Contains) ? null : price;
        }
        return null;
    }
    private ModelPrice? FindGeminiAlias(string model)
    {
        var key = Normalize(model);
        if (key is "gemini-4-helium" or "google/gemini-4-helium")
            return Find("google/gemini-helium") ?? Find("gemini-helium");
        if (GeminiAliasRegex().Match(key) is not { Success: true } alias) return null;
        var family = alias.Groups["family"].Value;
        var direct = Find(alias.Groups["vendor"].Value + "gemini-" + family);
        return direct ?? (family is "flash" or "pro" ? null : FindGeminiFamily(family));
    }
    private ModelPrice? FindGeminiFamily(string family)
    {
        if (!LowerLettersRegex().IsMatch(family)) return null;
        var found = _found; var lookup = _lookup;
        var key = "\0gemini-family:" + family;
        if (found.TryGetValue(key, out var known)) return known;
        var pattern = new Regex(@"^google/gemini-(\d+(?:\.\d+)*)-" + family + "$");
        var price = lookup.Keys.Select(id => (Id: id, Match: pattern.Match(id))).Where(x => x.Match.Success)
            .OrderByDescending(x => Version.TryParse(x.Match.Groups[1].Value.Contains('.') ? x.Match.Groups[1].Value : x.Match.Groups[1].Value + ".0", out var version) ? version : new Version())
            .Select(x => lookup[x.Id]).FirstOrDefault();
        found[key] = price;
        return price;
    }
    internal static string? MaasName(string key)
    {
        if (MaasAutoRegex().Match(key) is { Success: true } auto) key = auto.Groups["base"].Value;
        else if (key.StartsWith("maas-", StringComparison.Ordinal)) key = key[5..];
        else return null;
        key = MaasReleaseRegex().Replace(key, "");
        key = MaasVersionDashRegex().Replace(key, ".");
        return key.Length > 0 ? key : null;
    }
    private ModelPrice? FindMaas(string name)
    {
        var cache = _maas; var lookup = _lookup;
        if (cache.TryGetValue(name, out var known)) return known;
        return cache[name] = FindMaas(name, lookup);
    }
    private static ModelPrice? FindMaas(string name, Dictionary<string, ModelPrice> lookup)
    {
        var segments = name.Split('-');
        int version = Array.FindIndex(segments, segment => segment.Any(char.IsDigit));
        if (version < 0) return null;
        for (int length = segments.Length; length > version; length--)
        {
            var candidate = string.Join('-', segments[..length]);
            if (!lookup.TryGetValue(candidate, out var price)) continue;
            return segments[length..].Any(word => lookup.ContainsKey(candidate + "-" + word)) ? null : price;
        }
        return null;
    }
    private static (string Family, int Version)? Shape(string[] segments)
    {
        for (int i = 1; i < segments.Length; i++)
            if (segments[i].Length > 0 && char.IsDigit(segments[i][0])) return (string.Join('-', segments[..i]), i);
        return null;
    }
    public void Dispose() { if (_ownsHttp) _http.Dispose(); }
}
