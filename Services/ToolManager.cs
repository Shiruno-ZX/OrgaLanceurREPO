using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OrgaLanceur.Services;

public sealed class ToolManager
{
    private sealed record ReleaseAsset(string Name, string Url);

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly string _toolsDir;
    public string YtDlpPath => Path.Combine(_toolsDir, "yt-dlp.exe");
    public string FfmpegPath => Path.Combine(_toolsDir, "ffmpeg.exe");
    public string FfprobePath => Path.Combine(_toolsDir, "ffprobe.exe");

    public ToolManager()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _toolsDir = Path.Combine(localAppData, "VideoAVI", "Tools");
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OrgaLanceur", "1.3.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task EnsureInstalledAsync(IProgress<string>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(_toolsDir);

        if (!File.Exists(YtDlpPath))
        {
            await InstallOrUpdateYtDlpAsync(progress, token, force: true);
        }

        if (!File.Exists(FfmpegPath) || !File.Exists(FfprobePath))
        {
            await InstallOrUpdateFfmpegAsync(progress, token, force: true);
        }
    }

    public async Task UpdateAllAsync(IProgress<string>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(_toolsDir);
        await InstallOrUpdateYtDlpAsync(progress, token, force: false);
        await InstallOrUpdateFfmpegAsync(progress, token, force: false);
    }

    private async Task InstallOrUpdateYtDlpAsync(IProgress<string>? progress, CancellationToken token, bool force)
    {
        progress?.Report("Vérification de la dernière version de yt-dlp…");
        var release = await GetLatestReleaseAsync("yt-dlp/yt-dlp", token);
        var versionFile = Path.Combine(_toolsDir, "yt-dlp.version");
        var currentVersion = File.Exists(versionFile) ? (await File.ReadAllTextAsync(versionFile, token)).Trim() : "";

        if (!force && File.Exists(YtDlpPath) && string.Equals(currentVersion, release.Tag, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var assetUrl = release.Assets.FirstOrDefault(a => string.Equals(a.Name, "yt-dlp.exe", StringComparison.OrdinalIgnoreCase))?.Url
                       ?? throw new InvalidOperationException("L'exécutable yt-dlp.exe est introuvable dans la dernière publication GitHub.");

        progress?.Report($"Téléchargement de yt-dlp ({release.Tag})…");
        var tmpFile = Path.Combine(_toolsDir, "yt-dlp.exe.tmp");
        await DownloadFileAsync(assetUrl, tmpFile, token);
        File.Move(tmpFile, YtDlpPath, overwrite: true);
        await File.WriteAllTextAsync(versionFile, release.Tag, token);
    }

    private async Task InstallOrUpdateFfmpegAsync(IProgress<string>? progress, CancellationToken token, bool force)
    {
        progress?.Report("Vérification de la dernière version de FFmpeg…");
        var release = await GetLatestReleaseAsync("BtbN/FFmpeg-Builds", token);
        var versionFile = Path.Combine(_toolsDir, "ffmpeg.version");
        var currentVersion = File.Exists(versionFile) ? (await File.ReadAllTextAsync(versionFile, token)).Trim() : "";

        if (!force && File.Exists(FfmpegPath) && File.Exists(FfprobePath) && string.Equals(currentVersion, release.Tag, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var assetUrl = release.Assets.FirstOrDefault(a => string.Equals(a.Name, "ffmpeg-master-latest-win64-gpl.zip", StringComparison.OrdinalIgnoreCase))?.Url
                       ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith("win64-gpl.zip", StringComparison.OrdinalIgnoreCase))?.Url
                       ?? throw new InvalidOperationException("L'archive FFmpeg Windows 64 bits est introuvable dans la dernière publication GitHub.");

        progress?.Report($"Téléchargement de FFmpeg ({release.Tag})…");
        var tmpZip = Path.Combine(_toolsDir, "ffmpeg.zip.tmp");
        try
        {
            await DownloadFileAsync(assetUrl, tmpZip, token);
            progress?.Report("Extraction de ffmpeg.exe et ffprobe.exe…");
            using var archive = ZipFile.OpenRead(tmpZip);
            ExtractBinary(archive, "ffmpeg.exe", FfmpegPath);
            ExtractBinary(archive, "ffprobe.exe", FfprobePath);
            await File.WriteAllTextAsync(versionFile, release.Tag, token);
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
        }
    }

    private static void ExtractBinary(ZipArchive archive, string binaryName, string destinationPath)
    {
        var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals(binaryName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Le fichier {binaryName} est absent de l'archive FFmpeg téléchargée.");
        var tmpDest = destinationPath + ".tmp";
        entry.ExtractToFile(tmpDest, overwrite: true);
        File.Move(tmpDest, destinationPath, overwrite: true);
    }

    private static async Task DownloadFileAsync(string url, string destinationPath, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await input.CopyToAsync(output, token);
    }

    private static async Task<(string Tag, ReleaseAsset[] Assets)> GetLatestReleaseAsync(string repo, CancellationToken token)
    {
        var apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";
        using var response = await Http.GetAsync(apiUrl, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);

        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "latest";
        var assets = root.GetProperty("assets").EnumerateArray()
            .Select(a => new ReleaseAsset(
                a.GetProperty("name").GetString() ?? "",
                a.GetProperty("browser_download_url").GetString() ?? ""
            ))
            .Where(a => !string.IsNullOrEmpty(a.Name) && !string.IsNullOrEmpty(a.Url))
            .ToArray();

        return (tag, assets);
    }
}
