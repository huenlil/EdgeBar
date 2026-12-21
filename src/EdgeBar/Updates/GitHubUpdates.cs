using System.IO;
using System.Net.Http;
using EdgeBar.Core;

namespace EdgeBar.Updates;

internal static class GitHubUpdates
{
    public const string RepositoryUrl = "https://github.com/huenlil/EdgeBar";
    public static string BuildVersion => ApplicationVersion.Current;
    private static readonly HttpClient Http = CreateClient();

    public static InstallerUpdateBackend Create(string dataDirectory) => Create(
        new Uri(RepositoryUrl + "/releases/latest/download/" + UpdateManifest.FileName),
        (manifest, package) => new Uri($"{RepositoryUrl}/releases/download/v{manifest.Version}/{package.File}"),
        Http,
        dataDirectory,
        new Uri(RepositoryUrl + "/releases/download/beta-channel/" + UpdateManifest.FileName));

    internal static InstallerUpdateBackend Create(Uri manifest, Func<UpdateManifest, UpdatePackage, Uri> package, HttpClient http, string dataDirectory,
        Uri? betaManifest = null, DownloadRoutes? routes = null) =>
        new(http, manifest, package, BuildVersion, Path.Combine(dataDirectory, "updates"), Mode(AppContext.BaseDirectory), betaManifest: betaManifest,
            routes: routes);

    internal static UpdateMode Mode(string directory) =>
        PortableUpdate.IsPortable(directory) ? UpdateMode.Portable : UpdateMode.None;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EdgeBar/" + BuildVersion);
        return client;
    }
}
