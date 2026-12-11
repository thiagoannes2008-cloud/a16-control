using A16Control.Core;

namespace A16Control.Tests;

public class UpdaterTests
{
    // ---------- ParseTag ----------

    [Theory]
    [InlineData("v2.3.0", 2, 3, 0)]
    [InlineData("2.3", 2, 3, 0)]
    [InlineData("v2.3.0-beta", 2, 3, 0)]
    [InlineData("2.2.0+abc", 2, 2, 0)]
    [InlineData("V2.4.1", 2, 4, 1)]
    [InlineData("  v2.5.0  ", 2, 5, 0)]
    public void ParseTag_VersionesValidas(string tag, int major, int minor, int build)
    {
        var v = Updater.ParseTag(tag);
        Assert.NotNull(v);
        Assert.Equal(new Version(major, minor, build), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("basura")]
    [InlineData("v")]
    public void ParseTag_NoVersion_DevuelveNull(string? tag) => Assert.Null(Updater.ParseTag(tag));

    // ---------- IsNewer ----------

    [Fact]
    public void IsNewer_Compara()
    {
        Assert.True(Updater.IsNewer(new Version(2, 3, 0), new Version(2, 2, 0)));
        Assert.False(Updater.IsNewer(new Version(2, 2, 0), new Version(2, 2, 0)));
        Assert.False(Updater.IsNewer(new Version(2, 2, 0), new Version(2, 2, 0, 0)));
        Assert.False(Updater.IsNewer(new Version(2, 1, 9), new Version(2, 2, 0)));
    }

    // ---------- ParseRelease ----------

    const string GoodUrl = "https://github.com/thiagoannes2008-cloud/a16-control/releases/download/v2.3.0/A16Control.exe";

    static string ReleaseJson(string assetName = "A16Control.exe", string url = GoodUrl, bool prerelease = false, string tag = "v2.3.0") => $$"""
        {
          "tag_name": "{{tag}}",
          "name": "A16 Control {{tag}}",
          "draft": false,
          "prerelease": {{(prerelease ? "true" : "false")}},
          "html_url": "https://github.com/thiagoannes2008-cloud/a16-control/releases/tag/{{tag}}",
          "body": "Novedades:\n- Actualizaciones automáticas",
          "assets": [
            {
              "name": "A16Control.pdb",
              "size": 1234,
              "browser_download_url": "https://github.com/thiagoannes2008-cloud/a16-control/releases/download/{{tag}}/A16Control.pdb"
            },
            {
              "name": "{{assetName}}",
              "size": 73400320,
              "browser_download_url": "{{url}}"
            }
          ]
        }
        """;

    [Fact]
    public void ParseRelease_DatosCorrectos()
    {
        var info = Updater.ParseRelease(ReleaseJson());
        Assert.NotNull(info);
        Assert.Equal(new Version(2, 3, 0), info!.Version);
        Assert.Equal("v2.3.0", info.Tag);
        Assert.Equal(GoodUrl, info.DownloadUrl);
        Assert.Equal(73400320L, info.Size);
        Assert.Equal("https://github.com/thiagoannes2008-cloud/a16-control/releases/tag/v2.3.0", info.PageUrl);
        Assert.Equal("Novedades:\n- Actualizaciones automáticas", info.Notes);
    }

    [Fact]
    public void ParseRelease_SinElExe_Null() =>
        Assert.Null(Updater.ParseRelease(ReleaseJson(assetName: "Otra.zip")));

    [Fact]
    public void ParseRelease_Prerelease_Null() =>
        Assert.Null(Updater.ParseRelease(ReleaseJson(prerelease: true)));

    [Theory]
    [InlineData("https://github.com/otro-usuario/a16-control/releases/download/v2.3.0/A16Control.exe")]
    [InlineData("https://github.com/thiagoannes2008-cloud/a16-control-falso/releases/download/v2.3.0/A16Control.exe")]
    [InlineData("http://github.com/thiagoannes2008-cloud/a16-control/releases/download/v2.3.0/A16Control.exe")]
    [InlineData("https://evil.example/thiagoannes2008-cloud/a16-control/A16Control.exe")]
    public void ParseRelease_UrlDeOtroSitio_Null(string url) =>
        Assert.Null(Updater.ParseRelease(ReleaseJson(url: url)));

    [Fact]
    public void ParseRelease_TagNoValido_Null() =>
        Assert.Null(Updater.ParseRelease(ReleaseJson(tag: "latest")));

    [Fact]
    public void ParseRelease_SinCamposOpcionales_UsaValoresPorDefecto()
    {
        string json = $$"""{ "tag_name": "v2.3.0", "assets": [ { "name": "A16Control.exe", "browser_download_url": "{{GoodUrl}}" } ] }""";
        var info = Updater.ParseRelease(json);
        Assert.NotNull(info);
        Assert.Equal(0L, info!.Size);
        Assert.Equal(Updater.RepoUrl, info.PageUrl);
        Assert.Equal("", info.Notes);
    }

    // ---------- Swap / CleanUp ----------

    sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "a16upd_" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
    }

    [Fact]
    public void Swap_PoneElNuevoYDejaOld()
    {
        using var dir = new TempDir();
        string exe = Path.Combine(dir.Path, "A16Control.exe");
        string nw = exe + ".new";
        File.WriteAllText(exe, "viejo");
        File.WriteAllText(nw, "nuevo");

        Updater.Swap(exe, nw);

        Assert.Equal("nuevo", File.ReadAllText(exe));
        Assert.True(File.Exists(exe + ".old"));
        Assert.Equal("viejo", File.ReadAllText(exe + ".old"));
        Assert.False(File.Exists(nw));
    }

    [Fact]
    public void Swap_ConOldAnterior_LoSustituye()
    {
        using var dir = new TempDir();
        string exe = Path.Combine(dir.Path, "A16Control.exe");
        File.WriteAllText(exe, "v2");
        File.WriteAllText(exe + ".old", "v1");
        File.WriteAllText(exe + ".new", "v3");

        Updater.Swap(exe, exe + ".new");

        Assert.Equal("v3", File.ReadAllText(exe));
        Assert.Equal("v2", File.ReadAllText(exe + ".old"));
    }

    [Fact]
    public void Swap_SiFaltaElNuevo_DejaTodoComoEstaba()
    {
        using var dir = new TempDir();
        string exe = Path.Combine(dir.Path, "A16Control.exe");
        File.WriteAllText(exe, "viejo");

        Assert.ThrowsAny<IOException>(() => Updater.Swap(exe, exe + ".new"));

        Assert.Equal("viejo", File.ReadAllText(exe));
        Assert.False(File.Exists(exe + ".old"));
    }

    [Fact]
    public void CleanUp_BorraOldYNew()
    {
        using var dir = new TempDir();
        string exe = Path.Combine(dir.Path, "A16Control.exe");
        File.WriteAllText(exe, "actual");
        File.WriteAllText(exe + ".old", "viejo");
        File.WriteAllText(exe + ".new", "a medias");

        Updater.CleanUp(exe);

        Assert.False(File.Exists(exe + ".old"));
        Assert.False(File.Exists(exe + ".new"));
        Assert.Equal("actual", File.ReadAllText(exe));
        Updater.CleanUp(exe);   // sin restos no falla
    }

    // ---------- KeyboardSettings.AddRecent ----------

    [Fact]
    public void AddRecent_NoDuplica_ElUltimoPrimero()
    {
        var k = new KeyboardSettings();
        k.AddRecent("#ff0000");
        k.AddRecent("#00FF00");
        k.AddRecent("#FF0000");
        Assert.Equal(new[] { "#FF0000", "#00FF00" }, k.RecentColors);

        k.AddRecent("#00ff00");
        Assert.Equal(new[] { "#00FF00", "#FF0000" }, k.RecentColors);
    }

    [Fact]
    public void AddRecent_MaximoMaxRecent()
    {
        var k = new KeyboardSettings();
        for (int i = 0; i < KeyboardSettings.MaxRecent + 5; i++) k.AddRecent($"#0000{i:X2}");
        Assert.Equal(KeyboardSettings.MaxRecent, k.RecentColors.Count);
        Assert.Equal($"#0000{KeyboardSettings.MaxRecent + 4:X2}", k.RecentColors[0]);
        Assert.Equal(KeyboardSettings.MaxRecent, k.RecentColors.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    // ---------- AppSettings.Import ----------

    [Fact]
    public void Import_AccentInvalido_PorDefecto()
    {
        var s = AppSettings.Import("""{ "Accent": "rojo" }""");
        Assert.NotNull(s);
        Assert.Equal(AppSettings.DefaultAccent, s!.Accent);
    }

    [Fact]
    public void Import_AccentSystem_SeConserva()
    {
        var s = AppSettings.Import("""{ "Accent": "System" }""");
        Assert.Equal("System", s!.Accent);
    }

    [Fact]
    public void Import_AccentHex_SeConserva()
    {
        var s = AppSettings.Import("""{ "Accent": "#FF8800" }""");
        Assert.Equal("#FF8800", s!.Accent);
    }

    [Fact]
    public void Import_SinAccent_PorDefecto()
    {
        var s = AppSettings.Import("""{ "Theme": "Dark" }""");
        Assert.Equal(AppSettings.DefaultAccent, s!.Accent);
    }

    [Fact]
    public void Import_AccentNull_PorDefecto()
    {
        var s = AppSettings.Import("""{ "Accent": null }""");
        Assert.Equal(AppSettings.DefaultAccent, s!.Accent);
    }

    [Fact]
    public void Import_VentanaDemasiadoPequena_Null()
    {
        var s = AppSettings.Import("""{ "Window": { "Left": 100, "Top": 100, "Width": 10, "Height": 600 } }""");
        Assert.Null(s!.Window);
    }

    [Fact]
    public void Import_VentanaValida_SeConserva()
    {
        var s = AppSettings.Import("""{ "Window": { "Left": 100, "Top": 50, "Width": 1200, "Height": 800, "Maximized": true } }""");
        Assert.NotNull(s!.Window);
        Assert.Equal(1200, s.Window!.Width);
        Assert.True(s.Window.Maximized);
    }

    [Fact]
    public void Import_RecentColors_SeLimpian()
    {
        var s = AppSettings.Import("""{ "Keyboard": { "RecentColors": ["#FF0000", "rojo", "#12345", "#GGGGGG", null, "#00ff00"] } }""");
        Assert.Equal(new[] { "#FF0000", "#00ff00" }, s!.Keyboard.RecentColors);
    }

    [Fact]
    public void Import_RecentColors_SeRecortanAMaxRecent()
    {
        var colors = string.Join(",", Enumerable.Range(0, 20).Select(i => $"\"#0000{i:X2}\""));
        var s = AppSettings.Import($$"""{ "Keyboard": { "RecentColors": [{{colors}}] } }""");
        Assert.Equal(KeyboardSettings.MaxRecent, s!.Keyboard.RecentColors.Count);
        Assert.Equal("#000000", s.Keyboard.RecentColors[0]);
    }

    [Fact]
    public void Import_UpdateCheck_IdaYVuelta()
    {
        var a = new AppSettings { AutoUpdateCheck = false, LastUpdateCheck = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc) };
        var b = AppSettings.Import(a.Export());
        Assert.False(b!.AutoUpdateCheck);
        Assert.Equal(a.LastUpdateCheck, b.LastUpdateCheck);
    }

    [Fact]
    public void Import_JsonRoto_Null() => Assert.Null(AppSettings.Import("{ esto no es json"));

    [Theory]
    [InlineData("#1FB6FF", true)]
    [InlineData("#abcdef", true)]
    [InlineData("1FB6FF", false)]
    [InlineData("#1FB6F", false)]
    [InlineData("#1FB6FFF", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData(null, false)]
    public void IsHexColor(string? s, bool ok) => Assert.Equal(ok, AppSettings.IsHexColor(s));
}
