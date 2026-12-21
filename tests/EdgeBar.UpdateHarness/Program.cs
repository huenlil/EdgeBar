using System.Security.Cryptography;
using EdgeBar.Core;
using EdgeBar.Updates;

if (PortableUpdate.TryRun(args, out var helperExit)) { Environment.ExitCode = helperExit; return; }
var testRoot = Environment.GetEnvironmentVariable("EDGEBAR_UPDATE_TEST_ROOT");
var mutexPrefix = Environment.GetEnvironmentVariable("EDGEBAR_UPDATE_TEST_MUTEX");
if (string.IsNullOrWhiteSpace(testRoot) || !File.Exists(Path.Combine(testRoot, ".update-test-root")) || mutexPrefix is null) return;
using var instance = new Mutex(true, @"Local\" + mutexPrefix + Environment.UserName);
var result = Path.Combine(testRoot, "result.txt");
try
{
    var data = Path.Combine(testRoot, "user-data"); var store = new SettingsStore(data);
    using var http = new HttpClient(new FeedHandler(Path.Combine(testRoot, "feed")));
    var backend = GitHubUpdates.Create(new Uri("https://feed.test/" + UpdateManifest.FileName), (_, package) => new Uri("https://feed.test/" + package.File), http, data);
    var updates = new AppUpdates(backend, data);
    if (!updates.CanInstall || backend.Mode != UpdateMode.Portable) throw new Exception("Portable copy was not recognized: " + AppContext.BaseDirectory);
    if (updates.RestartFailed) { File.WriteAllText(result, $"KEPT {updates.CurrentVersion} {updates.Stage}: {updates.Error}"); return; }
    if (updates.CurrentVersion == "0.1.1")
    {
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(store.FilePath)));
        if (hash != File.ReadAllText(Path.Combine(testRoot, "settings.sha256"))) throw new Exception("Settings changed across the update.");
        if (updates.Stage != AppUpdateStage.Idle || updates.Release is not null) throw new Exception("The applied update is offered again.");
        File.WriteAllText(result, "PASS portable 0.1.0 downloaded and verified 0.1.1, the helper replaced files, app restarted, settings unchanged");
        return;
    }
    if (updates.CurrentVersion != "0.1.0") throw new Exception("Unexpected test version " + updates.CurrentVersion);
    var settings = new AppSettings { Width = 910, Height = 270, Theme = SettingsTheme.Light };
    store.Save(settings);
    File.WriteAllText(Path.Combine(testRoot, "settings.sha256"), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(store.FilePath))));
    await updates.CheckAsync(true);
    if (updates.Release?.Version != "0.1.1") throw new Exception("New test version not detected: " + updates.Error);
    await updates.DownloadAsync();
    if (updates.Stage != AppUpdateStage.Ready) throw new Exception("Download failed: " + updates.Error);
    if (!updates.PrepareRestart(() => store.Save(settings))) throw new Exception("Update launch failed: " + updates.Error);
}
catch (Exception ex) { File.WriteAllText(result, "FAIL " + ex); Environment.ExitCode = 1; }

internal sealed class FeedHandler(string folder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, Path.GetFileName(request.RequestUri!.AbsolutePath));
        return Task.FromResult(File.Exists(path)
            ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(path)) }
            : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
