using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace A16Control.Core;

public sealed record UpdateInfo(Version Version, string Tag, string DownloadUrl, long Size, string PageUrl, string Notes);

/// <summary>
/// Busca versiones nuevas en las releases de GitHub y se actualiza sola: descarga el .exe nuevo junto al actual,
/// renombra el que está en marcha (Windows lo permite) y pone el nuevo en su sitio con el mismo nombre.
/// No envía ningún dato del usuario: solo pide la última release pública.
/// </summary>
public static class Updater
{
    public const string Repo = "thiagoannes2008-cloud/a16-control";
    public const string RepoUrl = "https://github.com/" + Repo;
    const string AssetName = "A16Control.exe";

    /// <summary>"v2.3.0" → 2.3.0 (sin la parte de compilación). null si no es una versión.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string t = tag.Trim().TrimStart('v', 'V');
        int cut = t.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) t = t[..cut];
        if (!Version.TryParse(t, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static bool IsNewer(Version remote, Version current) =>
        remote > new Version(current.Major, current.Minor, Math.Max(0, current.Build));

    /// <summary>Lee la respuesta de /releases/latest. null si no trae el .exe.</summary>
    public static UpdateInfo? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        var version = ParseTag(tag);
        if (version == null || !root.TryGetProperty("assets", out var assets)) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase)) return null;
            return new UpdateInfo(version, tag, url, a.TryGetProperty("size", out var s) ? s.GetInt64() : 0,
                root.TryGetProperty("html_url", out var h) ? h.GetString() ?? RepoUrl : RepoUrl,
                root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "");
        }
        return null;
    }

    static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("A16Control-updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Devuelve la release si es más nueva que la versión actual; null si no hay nada o si falla.</summary>
    public static async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            using var http = NewClient();
            string json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
            var info = ParseRelease(json);
            Log.W(info == null ? "Actualizaciones: la última release no trae el .exe" : $"Actualizaciones: última {info.Version}, esta {current}");
            return info != null && IsNewer(info.Version, current) ? info : null;
        }
        catch (Exception e)
        {
            Log.W("Actualizaciones: no se pudo comprobar: " + e.Message);
            return null;
        }
    }

    /// <summary>Descarga el .exe nuevo al lado del actual (<c>A16Control.exe.new</c>) y comprueba que está entero.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, string exePath, IProgress<double>? progress, CancellationToken ct = default)
    {
        string tmp = exePath + ".new";
        using var http = NewClient();
        using var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? info.Size;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        var len = new FileInfo(tmp).Length;
        if (info.Size > 0 && len != info.Size) { File.Delete(tmp); throw new IOException($"La descarga está incompleta ({len} de {info.Size} bytes)."); }
        var ver = ParseTag(FileVersionInfo.GetVersionInfo(tmp).ProductVersion);
        if (ver == null || ver != info.Version) { File.Delete(tmp); throw new IOException("El archivo descargado no es la versión esperada."); }
        return tmp;
    }

    /// <summary>Pone el .exe descargado en lugar del actual. El que está en marcha queda como .old y se borra en el próximo arranque.</summary>
    public static void Swap(string exePath, string newFile)
    {
        string old = exePath + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(exePath, old);
        try { File.Move(newFile, exePath); }
        catch
        {
            File.Move(old, exePath);   // dejarlo todo como estaba
            throw;
        }
    }

    /// <summary>Borra los restos de una actualización anterior.</summary>
    public static void CleanUp(string exePath)
    {
        foreach (var f in new[] { exePath + ".old", exePath + ".new" })
            try { if (File.Exists(f)) File.Delete(f); } catch { }
    }
}
