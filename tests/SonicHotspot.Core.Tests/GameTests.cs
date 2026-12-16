using Xunit;

namespace SonicHotspot.Core.Tests;

public class GameTests
{
    [Fact]
    public void Vdf_parser_reads_nested_blocks_and_escapes()
    {
        var n = VdfParser.Parse("\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"  \"D:\\\\Games\\\\Steam\"\n }\n}\n");
        Assert.Equal("D:\\Games\\Steam", n.Node("libraryfolders")!.Node("0")!.Str("path"));
        Assert.Throws<FormatException>(() => VdfParser.Parse("\"a\" { \"b\" "));
    }

    [Fact]
    public void Built_in_catalog_is_valid_and_unique()
    {
        var cat = GameCatalog.Load();
        Assert.True(cat.Games.Count >= 5);
        Assert.Equal(cat.Games.Count, cat.Games.Select(g => g.Id).Distinct().Count());
        Assert.All(cat.Games, g => { Assert.True(GameCatalog.IsValidId(g.Id)); Assert.NotEmpty(g.ExecutableNames); Assert.False(string.IsNullOrWhiteSpace(g.NameFa)); });
        Assert.NotNull(cat.Find("sonic-frontiers"));
    }

    [Fact]
    public void User_games_extend_override_and_bad_entries_are_ignored()
    {
        using var env = new TestEnv();
        var dir = Path.Combine(env.Root, "games.d");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "new.json"), "{ \"id\": \"sonic-fan-game\", \"name\": \"Fan Game\", \"executableNames\": [\"fan.exe\"] }");
        File.WriteAllText(Path.Combine(dir, "override.json"), "[{ \"id\": \"sonic-mania\", \"name\": \"Mania (custom)\", \"executableNames\": [\"Mania.exe\"] }]");
        File.WriteAllText(Path.Combine(dir, "bad.json"), "{ nope");
        File.WriteAllText(Path.Combine(dir, "evil.json"), "{ \"id\": \"evil\", \"name\": \"E\", \"executableNames\": [\"../../evil.exe\"] }");

        var cat = GameCatalog.Load(dir);
        Assert.NotNull(cat.Find("sonic-fan-game"));
        Assert.Equal("Mania (custom)", cat.Find("sonic-mania")!.Name);
        Assert.Null(cat.Find("evil"));
    }

    [Fact]
    public void Validator_accepts_real_folder_and_rejects_bad_ones()
    {
        using var env = new TestEnv();
        var v = new GameValidator(new FakeVersions { Version = "3.2.1" });
        var ok = v.Validate(env.Game, env.GameDir);
        Assert.True(ok.IsValid);
        Assert.Equal("3.2.1", ok.Version);
        Assert.False(v.Validate(env.Game, null).IsValid);
        Assert.False(v.Validate(env.Game, Path.Combine(env.Root, "nope")).IsValid);
        Assert.False(v.Validate(env.Game, env.Root).IsValid);               // exe not inside
        Assert.False(v.Validate(env.Game, Path.GetPathRoot(env.Root)).IsValid); // drive / filesystem root
    }

    [Fact]
    public void Registry_persists_paths()
    {
        using var env = new TestEnv();
        var file = Path.Combine(env.Root, "paths.json");
        new GameRegistry(file).Set("sonic-test", env.GameDir);
        Assert.Equal(Path.GetFullPath(env.GameDir), new GameRegistry(file).Get("SONIC-TEST"));
        var r = new GameRegistry(file); r.Remove("sonic-test");
        Assert.Null(new GameRegistry(file).Get("sonic-test"));
    }

    [Fact]
    public void Steam_library_scan_finds_game_in_secondary_library()
    {
        using var env = new TestEnv();
        var steam = Path.Combine(env.Root, "Steam");
        var lib2 = Path.Combine(env.Root, "Lib2");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(lib2, "steamapps", "common", "SonicTestDir"));
        File.WriteAllText(Path.Combine(lib2, "steamapps", "common", "SonicTestDir", "SonicTest.exe"), "exe");
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\" { \"0\" { \"path\" \"" + steam.Replace("\\", "\\\\") + "\" } \"1\" { \"path\" \"" + lib2.Replace("\\", "\\\\") + "\" } }");
        File.WriteAllText(Path.Combine(lib2, "steamapps", "appmanifest_999.acf"),
            "\"AppState\" { \"appid\" \"999\" \"name\" \"SONIC TEST™\" \"installdir\" \"SonicTestDir\" }");
        var game = env.Game with { SteamNames = new() { "Sonic Test" } };

        var found = new GameLocator(new LocatorSources { SteamRoots = { steam } }, new GameValidator(new FakeVersions { Version = "1.0.0" })).Detect(new[] { game });

        var d = Assert.Single(found);
        Assert.Equal("Steam", d.Store);
        Assert.Equal(Path.Combine(lib2, "steamapps", "common", "SonicTestDir"), d.Folder);
    }

    [Fact]
    public void Epic_manifest_scan_finds_game_and_skips_folders_without_exe()
    {
        using var env = new TestEnv();
        var manifests = Path.Combine(env.Root, "Manifests");
        Directory.CreateDirectory(manifests);
        File.WriteAllText(Path.Combine(manifests, "a.item"), $"{{ \"DisplayName\": \"Sonic Test\", \"InstallLocation\": {System.Text.Json.JsonSerializer.Serialize(env.GameDir)} }}");
        var emptyDir = Path.Combine(env.Root, "emptygame");
        Directory.CreateDirectory(emptyDir);
        File.WriteAllText(Path.Combine(manifests, "b.item"), $"{{ \"DisplayName\": \"Sonic Test\", \"InstallLocation\": {System.Text.Json.JsonSerializer.Serialize(emptyDir)} }}");
        File.WriteAllText(Path.Combine(manifests, "c.item"), "{ broken");

        var found = new GameLocator(new LocatorSources { EpicManifestsDir = manifests }).Detect(new[] { env.Game with { EpicNames = new() { "Sonic Test" } } });

        var d = Assert.Single(found);
        Assert.Equal("Epic", d.Store);
        Assert.Equal(Path.GetFullPath(env.GameDir), d.Folder);
    }

    [Fact]
    public void Version_helpers_work()
    {
        Assert.True(VersionUtil.Compare("v1.10.0", "1.9.9") > 0);
        Assert.True(VersionUtil.Compare("1.0.0-beta", "1.0.0") == 0);
        Assert.True(VersionUtil.MatchesPattern("1.2.3", "1.*"));
        Assert.False(VersionUtil.MatchesPattern("2.0.0", "1.*"));
        Assert.True(VersionUtil.MatchesPattern("1.2.3", "1.2.3"));
        Assert.False(VersionUtil.TryParse("abc", out _));
    }
}
