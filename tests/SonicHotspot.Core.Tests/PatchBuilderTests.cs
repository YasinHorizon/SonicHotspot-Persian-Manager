using System.Text.Json;
using SonicHotspot.Core;
using SonicHotspot.PatchBuilder;
using Xunit;

namespace SonicHotspot.Core.Tests;

public sealed class PatchBuilderTests
{
    [Fact]
    public async Task Build_creates_a_package_and_release_index_that_the_real_reader_accepts()
    {
        using var env = new TestEnv();
        var root = Path.Combine(env.Root, "builder");
        var payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(Path.Combine(payload, "image", "x64", "raw", "text"));
        await File.WriteAllTextAsync(Path.Combine(payload, "image", "x64", "raw", "text", "fa.pac"), "persian-payload");

        var config = new PatchBuildConfig
        {
            Id = "sonic-frontiers-fa",
            Name = "فارسی‌ساز Sonic Frontiers",
            Version = "1.2.0",
            GameId = "sonic-frontiers",
            Author = "Sonic Hotspot",
            CompatibleGameVersions = new() { "1.2.*" },
            RequiredGameFiles = new() { "SonicFrontiers.exe" },
            Files = new()
            {
                new PatchBuildFile
                {
                    Source = "image/x64/raw/text/fa.pac",
                    Target = "image/x64/raw/text/fa.pac",
                    Action = "replace",
                },
            },
        };
        var configPath = Path.Combine(root, "patcher.json");
        await File.WriteAllTextAsync(configPath, JsonStore.Serialize(config));

        var result = await new PatchPackageBuilder().BuildAsync(configPath);

        Assert.True(File.Exists(result.PackagePath));
        Assert.True(File.Exists(result.IndexPath));
        Assert.Equal(1, result.FileCount);
        Assert.False(result.RequiresCompatibilityConfirmation);

        using var package = PatchPackage.Open(result.PackagePath);
        await package.VerifyPayloadAsync();
        Assert.Equal("sonic-frontiers-fa", package.Manifest.Id);
        Assert.Equal("image/x64/raw/text/fa.pac", package.Manifest.Files.Single().Target);

        var index = JsonStore.Deserialize<PatchIndex>(await File.ReadAllTextAsync(result.IndexPath));
        var entry = Assert.Single(index.Patches);
        Assert.Equal("sonic-frontiers-fa-1.2.0.zip", entry.Asset);
        Assert.Equal(result.Sha256, entry.Sha256);
        Assert.Equal(result.SizeBytes, entry.Size);
    }

    [Fact]
    public async Task Capture_original_hashes_records_the_hash_of_a_clean_game_file()
    {
        using var env = new TestEnv();
        var root = Path.Combine(env.Root, "builder");
        var payload = Path.Combine(root, "payload");
        var originals = Path.Combine(root, "clean-game");
        Directory.CreateDirectory(Path.Combine(payload, "data"));
        Directory.CreateDirectory(Path.Combine(originals, "data"));
        await File.WriteAllTextAsync(Path.Combine(payload, "data", "font.dat"), "replacement-font");
        await File.WriteAllTextAsync(Path.Combine(originals, "data", "font.dat"), "original-font");

        var config = new PatchBuildConfig
        {
            Id = "sonic-frontiers-font",
            Name = "فونت فارسی",
            Version = "1.0.0",
            GameId = "sonic-frontiers",
            CompatibleGameVersions = new() { "*" },
            SourceDirectory = "payload",
            OriginalGameDirectory = "clean-game",
            CaptureOriginalHashes = true,
            Files = new() { new PatchBuildFile { Source = "data/font.dat", Target = "data/font.dat", Action = "replace" } },
        };
        var configPath = Path.Combine(root, "patcher.json");
        await File.WriteAllTextAsync(configPath, JsonStore.Serialize(config));

        var result = await new PatchPackageBuilder().BuildAsync(configPath);
        using var package = PatchPackage.Open(result.PackagePath);

        var file = Assert.Single(package.Manifest.Files);
        Assert.Equal(T.Sha("original-font"), Assert.Single(file.OriginalSha256));
        Assert.False(result.RequiresCompatibilityConfirmation);
    }

    [Fact]
    public async Task Wildcard_compatibility_without_original_hashes_is_flagged_for_confirmation()
    {
        using var env = new TestEnv();
        var root = Path.Combine(env.Root, "builder");
        var payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(payload);
        await File.WriteAllTextAsync(Path.Combine(payload, "font.pac"), "font");

        var config = new PatchBuildConfig
        {
            Id = "sonic-frontiers-font",
            Name = "فونت فارسی",
            Version = "1.0.0",
            GameId = "sonic-frontiers",
            CompatibleGameVersions = new() { "*" },
            Files = new() { new PatchBuildFile { Source = "font.pac", Target = "image/x64/raw/scalablefont/font.pac", Action = "replace" } },
        };
        var configPath = Path.Combine(root, "patcher.json");
        await File.WriteAllTextAsync(configPath, JsonStore.Serialize(config));

        var result = await new PatchPackageBuilder().BuildAsync(configPath);

        Assert.True(result.RequiresCompatibilityConfirmation);
    }

    [Fact]
    public async Task Build_rejects_parent_directory_traversal_in_source_and_target()
    {
        using var env = new TestEnv();
        var root = Path.Combine(env.Root, "builder");
        var payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(payload);
        await File.WriteAllTextAsync(Path.Combine(payload, "fa.pac"), "payload");

        var config = new PatchBuildConfig
        {
            Id = "sonic-frontiers-fa",
            Name = "فارسی‌ساز",
            Version = "1.0.0",
            GameId = "sonic-frontiers",
            CompatibleGameVersions = new() { "*" },
            Files = new() { new PatchBuildFile { Source = "../fa.pac", Target = "data/fa.pac", Action = "replace" } },
        };
        var configPath = Path.Combine(root, "patcher.json");
        await File.WriteAllTextAsync(configPath, JsonStore.Serialize(config));

        await Assert.ThrowsAsync<SonicException>(() => new PatchPackageBuilder().BuildAsync(configPath));
    }

    [Fact]
    public async Task Building_another_patch_merges_it_into_the_existing_release_index()
    {
        using var env = new TestEnv();
        var root = Path.Combine(env.Root, "builder");
        var payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(payload);
        await File.WriteAllTextAsync(Path.Combine(payload, "one.pac"), "one");
        await File.WriteAllTextAsync(Path.Combine(payload, "two.pac"), "two");

        var builder = new PatchPackageBuilder();
        var first = new PatchBuildConfig
        {
            Id = "sonic-frontiers-one", Name = "One", Version = "1.0.0", GameId = "sonic-frontiers",
            CompatibleGameVersions = new() { "1.*" },
            Files = new() { new PatchBuildFile { Source = "one.pac", Target = "data/one.pac", Action = "add" } },
        };
        var second = new PatchBuildConfig
        {
            Id = "sonic-frontiers-two", Name = "Two", Version = "1.0.0", GameId = "sonic-frontiers",
            CompatibleGameVersions = new() { "1.*" },
            Files = new() { new PatchBuildFile { Source = "two.pac", Target = "data/two.pac", Action = "add" } },
        };

        var firstConfig = Path.Combine(root, "first.json");
        var secondConfig = Path.Combine(root, "second.json");
        await File.WriteAllTextAsync(firstConfig, JsonStore.Serialize(first));
        await File.WriteAllTextAsync(secondConfig, JsonStore.Serialize(second));
        var output = Path.Combine(root, "release-assets");

        await builder.BuildAsync(firstConfig, output);
        await builder.BuildAsync(secondConfig, output);

        var index = JsonStore.Deserialize<PatchIndex>(await File.ReadAllTextAsync(Path.Combine(output, "patches.json")));
        Assert.Equal(2, index.Patches.Count);
        Assert.True(File.Exists(Path.Combine(output, "sonic-frontiers-one-1.0.0.zip")));
        Assert.True(File.Exists(Path.Combine(output, "sonic-frontiers-two-1.0.0.zip")));
    }
}
