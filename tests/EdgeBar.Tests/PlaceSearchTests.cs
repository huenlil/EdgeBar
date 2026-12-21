using EdgeBar.Core;
using static PlaceRecorded;

// City search and located place naming against recorded service payloads (PlaceRecorded, no network).
static class PlaceSearchTests
{
    private static string[] Names(IEnumerable<Place> places) => [.. places.Select(place => place.Name)];

    public static async Task Run(Action<string, bool> check)
    {
        CityNames(check);
        Results(check);
        await Requests(check);
        Located(check);
    }

    private static void CityNames(Action<string, bool> check)
    {
        City Seoul(string country) => new("首尔 · 首尔 · 韩国", 37.56, 126.97) { CountryCode = country, TimeZoneId = "Asia/Seoul" };
        check("City names & IsChina: Compose/Brief/GeoPartsOf preserve levels and Geo.IsChina identifies mainland CN",
            City.Compose("天津", "天津市", "中国") == "天津 · 天津市 · 中国"
            && City.Compose("杭州", "", "浙江省", "中国") == "杭州 · 浙江省 · 中国"
            && new City("洪山 · 武汉 · 湖北省 · 中国", 0, 0).Brief == "洪山 · 武汉"
            && City.GeoPartsOf("洪山 · 武汉 · 湖北省 · 中国") == ("武汉", "湖北省")
            && City.GeoPartsOf("伦敦 · 安大略 · 加拿大") == ("伦敦", "安大略")
            && !Geo.IsChina(Seoul("KR"))
            && Geo.IsChina(new City("北京 · 北京市 · 中国", 39.90, 116.41) { CountryCode = "CN", TimeZoneId = "Asia/Shanghai" }));
    }

    private static void Results(Action<string, bool> check)
    {
        var english = PlaceSearch.Merge("London", PlaceSearch.ParseOpenMeteo(OpenMeteoLondon));
        var hangzhou = PlaceSearch.ParseOpenMeteo(OpenMeteoHangzhou);
        check("Place search: parses Open-Meteo results, filters small/non-seat places, and formats AboveLine",
            english.Places.Select(p => p.Above.FirstOrDefault()).SequenceEqual(["England", "Ontario", "Ohio", "Kentucky"])
            && english.Places[0].ToCity() is { Name: "London · England · United Kingdom", CountryCode: "GB", TimeZoneId: "Europe/London" }
            && hangzhou.Any(p => p.Name == "Hangzhou") && hangzhou.All(p => !p.Name.Contains("Airport"))
            && new Place("Yuhang", ["Zhejiang", "Hangzhou"], "China", PlaceKind.County, 30.27, 119.98).AboveLine == "Hangzhou, Zhejiang"
            && PlaceSearch.Province("浙江") == "浙江省" && PlaceSearch.Province("广西") == "广西壮族自治区" && PlaceSearch.Chinese("五常") && !PlaceSearch.Chinese("hangzhou"));
    }

    private sealed class Net
    {
        public readonly List<string> Asked = [];
        public Func<string, HttpResult> Answer = _ => new("{}", 200);
        public bool Later;
        public PlaceFinder Finder() => new(async (source, url, decorate, token) =>
        {
            Asked.Add(Uri.UnescapeDataString(url));
            var answer = Answer(Uri.UnescapeDataString(url));
            if (Later && answer.Status != 0) await Task.Yield();
            return answer;
        });
    }

    private static async Task Requests(Action<string, bool> check)
    {
        static HttpResult Ok(string body) => new(body, 200);
        var net = new Net { Answer = _ => Ok(OpenMeteoLondon) };
        var finder = net.Finder();
        var london = await finder.SearchAsync("London", CancellationToken.None);
        await finder.SearchAsync(" London ", CancellationToken.None);

        var errNet = new Net { Later = true, Answer = _ => new(null, 503) };
        var errFinder = errNet.Finder();
        var refused = await errFinder.SearchAsync("London", CancellationToken.None);
        errNet.Answer = _ => Ok(OpenMeteoLondon);
        bool recovered = !(await errFinder.SearchAsync("London", CancellationToken.None)).Unavailable && errNet.Asked.Count == 2;
        check("Search requests: caches trimmed Open-Meteo queries and does not cache failures",
            net.Asked.Count == 1 && !london.Unavailable && london.Results.Places.Count == 4
            && refused.Unavailable && recovered);
    }

    private static void Located(Action<string, bool> check)
    {
        var seattle = PlaceSearch.ParseBigDataCloud(BigDataCloudSeattle);
        var wuchang = PlaceSearch.ParseBigDataCloud(BigDataCloudWuchang)!;
        check("Located places: BigDataCloud abroad/mainland parsing",
            seattle is { City: "西雅图", Subdivision: "华盛顿州", Country: "美国", CountryCode: "US" }
            && PlaceSearch.AbroadName(seattle) == "西雅图 · 华盛顿州 · 美国"
            && PlaceSearch.AbroadName(new("New York City", "New York", "United States of America", "US", [])) == "New York City · United States of America"
            && wuchang.Levels[6] == "余杭区" && wuchang.Levels[8] == "五常街道"
            && PlaceSearch.MainlandNames(wuchang, true).SequenceEqual(["五常街道", "余杭区", "杭州市", "浙江省"])
            && PlaceSearch.MainlandNames(wuchang, false).SequenceEqual(["杭州市", "浙江省"]));
    }
}
