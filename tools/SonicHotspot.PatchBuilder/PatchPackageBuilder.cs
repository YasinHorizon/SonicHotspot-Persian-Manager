using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SonicHotspot.Core;

namespace SonicHotspot.PatchBuilder;

public sealed record PatchBuildResult(
    string PackagePath,
    string IndexPath,
    string Sha256,
    long SizeBytes,
    int FileCount,
    bool RequiresCompatibilityConfirmation);

/// <summary>
/// Builds the ZIP + manifest.json format consumed by SonicHotspot.Core, validates the finished ZIP with the real
/// PatchPackage reader, and updates a Release-ready patches.json index in the output folder.
/// </summary>
public sealed class PatchPackageBuilder
{
    private static readonly Regex SafeVersion = new(
        @"^\d+(?:\.\d+){1,3}(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public async Task<PatchBuildResult> BuildAsync(
        string configPath,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(configPath))
            throw new ArgumentException("مسیر فایل تنظیمات مشخص نشده است.", nameof(configPath));

        var configFullPath = Path.GetFullPath(configPath);
        if (!File.Exists(configFullPath))
            throw new FileNotFoundException("فایل patcher.json پیدا نشد.", configFullPath);

        PatchBuildConfig config;
        try
        {
            config = JsonStore.Deserialize<PatchBuildConfig>(await File.ReadAllTextAsync(configFullPath, cancellationToken));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("ساختار patcher.json معتبر نیست.", ex);
        }

        var configDirectory = Path.GetDirectoryName(configFullPath)!;
        var sourceRoot = ResolveConfigPath(configDirectory, config.SourceDirectory, "SourceDirectory");
        if (!Directory.Exists(sourceRoot))
            throw new DirectoryNotFoundException($"پوشه فایل‌های فارسی‌ساز پیدا نشد: {sourceRoot}");
        RejectReparsePoint(sourceRoot, "پوشه فایل‌های فارسی‌ساز");

        string? originalRoot = null;
        if (config.CaptureOriginalHashes)
        {
            if (string.IsNullOrWhiteSpace(config.OriginalGameDirectory))
                throw new InvalidOperationException("برای ثبت هش فایل‌های اصلی، OriginalGameDirectory را در patcher.json مشخص کنید.");
            originalRoot = ResolveConfigPath(configDirectory, config.OriginalGameDirectory, "OriginalGameDirectory");
            if (!Directory.Exists(originalRoot))
                throw new DirectoryNotFoundException($"پوشه نسخه اصلی بازی پیدا نشد: {originalRoot}");
            RejectReparsePoint(originalRoot, "پوشه نسخه اصلی بازی");
        }

        ValidateConfig(config);
        var manifestFiles = new List<ManifestFile>(config.Files.Count);
        var sourcePaths = new List<(string Relative, string FullPath)>();
        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in config.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceRelative = PathGuard.NormalizeRelative(file.Source);
            var targetRelative = PathGuard.NormalizeRelative(file.Target);
            if (!seenSources.Add(sourceRelative))
                throw new InvalidOperationException($"مسیر منبع تکراری است: {sourceRelative}");
            if (!seenTargets.Add(targetRelative))
                throw new InvalidOperationException($"مسیر مقصد تکراری است: {targetRelative}");

            var sourceFullPath = PathGuard.ResolveInside(sourceRoot, sourceRelative);
            if (!File.Exists(sourceFullPath))
                throw new FileNotFoundException($"فایل منبع در payload وجود ندارد: {sourceRelative}", sourceFullPath);
            RejectReparsePoint(sourceFullPath, "فایل منبع");

            var action = ParseAction(file.Action, targetRelative);
            var originalHashes = ValidateHashes(file.OriginalSha256, targetRelative).ToList();

            if (action == InstallAction.Add && originalHashes.Count > 0)
                throw new InvalidOperationException($"برای فایل Add نباید OriginalSha256 ثبت شود: {targetRelative}");

            if (config.CaptureOriginalHashes && action == InstallAction.Replace)
            {
                var originalFullPath = PathGuard.ResolveInside(originalRoot!, targetRelative);
                if (!File.Exists(originalFullPath))
                    throw new FileNotFoundException(
                        $"فایل اصلی در پوشه نسخه تمیز بازی پیدا نشد: {targetRelative}. اگر فایل جدید است، Action را add قرار دهید.",
                        originalFullPath);
                RejectReparsePoint(originalFullPath, "فایل اصلی بازی");
                var originalHash = await HashUtil.Sha256FileAsync(originalFullPath, cancellationToken);
                if (!originalHashes.Contains(originalHash, StringComparer.OrdinalIgnoreCase))
                    originalHashes.Add(originalHash);
            }

            var payloadHash = await HashUtil.Sha256FileAsync(sourceFullPath, cancellationToken);
            manifestFiles.Add(new ManifestFile
            {
                Source = "files/" + sourceRelative,
                Target = targetRelative,
                Action = action,
                Sha256 = payloadHash,
                OriginalSha256 = originalHashes,
            });
            sourcePaths.Add((sourceRelative, sourceFullPath));
        }

        var manifest = new PatchManifest
        {
            SchemaVersion = 1,
            Id = config.Id.Trim(),
            Name = config.Name.Trim(),
            Version = config.Version.Trim(),
            GameId = config.GameId.Trim(),
            Author = string.IsNullOrWhiteSpace(config.Author) ? null : config.Author.Trim(),
            Description = string.IsNullOrWhiteSpace(config.Description) ? null : config.Description.Trim(),
            ReleaseDate = config.ReleaseDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
            CompatibleGameVersions = config.CompatibleGameVersions.Select(x => x.Trim()).ToList(),
            RequiredGameFiles = config.RequiredGameFiles.Select(PathGuard.NormalizeRelative).ToList(),
            Files = manifestFiles,
        };

        var outputRoot = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(configDirectory, "dist")
            : Path.GetFullPath(Path.IsPathRooted(outputDirectory)
                ? outputDirectory
                : Path.Combine(configDirectory, outputDirectory));
        Directory.CreateDirectory(outputRoot);

        var assetName = $"{manifest.Id}-{manifest.Version}.zip";
        var packagePath = Path.Combine(outputRoot, assetName);
        var tempPackagePath = packagePath + ".building";
        TryDelete(tempPackagePath);

        try
        {
            await using (var fileStream = new FileStream(tempPackagePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(fileStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var manifestEntry = archive.CreateEntry(PatchPackage.ManifestName, CompressionLevel.Optimal);
                await using (var manifestStream = manifestEntry.Open())
                {
                    var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonStore.Options);
                    await manifestStream.WriteAsync(manifestBytes, cancellationToken);
                }

                foreach (var (relative, fullPath) in sourcePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = archive.CreateEntry("files/" + relative, CompressionLevel.Optimal);
                    await using var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    await using var output = entry.Open();
                    await input.CopyToAsync(output, cancellationToken);
                }
            }

            // Validate the artifact through the same reader used by the real application.
            using (var package = PatchPackage.Open(tempPackagePath))
                await package.VerifyPayloadAsync(ct: cancellationToken);

            File.Move(tempPackagePath, packagePath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPackagePath);
            throw;
        }

        var packageHash = await HashUtil.Sha256FileAsync(packagePath, cancellationToken);
        var packageSize = new FileInfo(packagePath).Length;
        var indexPath = Path.Combine(outputRoot, PatchRepositoryClient.IndexAssetName);
        UpdateIndex(indexPath, new PatchIndexEntry
        {
            Id = manifest.Id,
            Name = manifest.Name,
            GameId = manifest.GameId,
            Version = manifest.Version,
            CompatibleGameVersions = manifest.CompatibleGameVersions,
            Description = manifest.Description,
            ReleaseDate = manifest.ReleaseDate,
            Asset = assetName,
            Sha256 = packageHash,
            Size = packageSize,
        });

        var indexHash = await HashUtil.Sha256FileAsync(indexPath, cancellationToken);
        await WriteTextAtomicAsync(packagePath + ".sha256", $"{packageHash}  {assetName}{Environment.NewLine}", cancellationToken);
        await WriteTextAtomicAsync(indexPath + ".sha256", $"{indexHash}  {PatchRepositoryClient.IndexAssetName}{Environment.NewLine}", cancellationToken);
        await UpdateChecksumsAsync(outputRoot, cancellationToken);

        var replaceFiles = manifest.Files.Where(x => x.Action == InstallAction.Replace).ToList();
        var allReplacedFilesHaveOriginalHashes = replaceFiles.Count > 0 && replaceFiles.All(x => x.OriginalSha256.Count > 0);
        var needsCompatibilityConfirmation =
            manifest.CompatibleGameVersions.Any(x => x.Trim() == "*") && !allReplacedFilesHaveOriginalHashes;

        return new PatchBuildResult(packagePath, indexPath, packageHash, packageSize, manifest.Files.Count, needsCompatibilityConfirmation);
    }

    private static void ValidateConfig(PatchBuildConfig config)
    {
        if (config.SchemaVersion != 1)
            throw new InvalidOperationException($"نسخه ساختار patcher.json پشتیبانی نمی‌شود: {config.SchemaVersion}");
        if (!GameCatalog.IsValidId(config.Id))
            throw new InvalidOperationException("شناسه فارسی‌ساز معتبر نیست؛ فقط حروف کوچک انگلیسی، عدد و خط تیره مجاز است.");
        if (!GameCatalog.IsValidId(config.GameId))
            throw new InvalidOperationException("شناسه بازی معتبر نیست.");
        if (GameCatalog.Load().Find(config.GameId) is null)
            throw new InvalidOperationException($"بازی «{config.GameId}» در games.json تعریف نشده است. ابتدا بازی را به کاتالوگ اضافه کنید.");
        if (string.IsNullOrWhiteSpace(config.Name))
            throw new InvalidOperationException("نام فارسی‌ساز خالی است.");
        if (!SafeVersion.IsMatch(config.Version.Trim()) || !VersionUtil.TryParse(config.Version, out _))
            throw new InvalidOperationException("نسخه باید مانند 1.0.0 یا 1.0.1-beta باشد.");
        if (config.Files is null || config.Files.Count == 0)
            throw new InvalidOperationException("حداقل یک فایل در بخش Files لازم است.");
        if (config.Files.Count > 10_000)
            throw new InvalidOperationException("تعداد فایل‌ها از حد مجاز بیشتر است.");
        if (config.CompatibleGameVersions is null || config.CompatibleGameVersions.Count == 0)
            throw new InvalidOperationException("حداقل یک الگوی نسخه بازی لازم است. اگر نسخه دقیق را نمی‌دانید، از * استفاده کنید تا برنامه هنگام نصب تأیید بخواهد.");
        if (config.CompatibleGameVersions.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("الگوی نسخه بازی نباید خالی باشد.");
        if (config.RequiredGameFiles is null)
            throw new InvalidOperationException("RequiredGameFiles نمی‌تواند null باشد.");
        foreach (var required in config.RequiredGameFiles)
            PathGuard.NormalizeRelative(required);
    }

    private static InstallAction ParseAction(string? action, string target)
    {
        if (string.Equals(action, "replace", StringComparison.OrdinalIgnoreCase)) return InstallAction.Replace;
        if (string.Equals(action, "add", StringComparison.OrdinalIgnoreCase)) return InstallAction.Add;
        throw new InvalidOperationException($"Action باید replace یا add باشد: {target}");
    }

    private static IEnumerable<string> ValidateHashes(IEnumerable<string>? hashes, string target)
    {
        foreach (var hash in hashes ?? Array.Empty<string>())
        {
            if (!HashUtil.IsValidSha256(hash))
                throw new InvalidOperationException($"OriginalSha256 معتبر نیست: {target}");
            yield return hash.ToLowerInvariant();
        }
    }

    private static string ResolveConfigPath(string configDirectory, string configuredPath, string field)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            throw new InvalidOperationException($"مقدار {field} خالی است.");
        return Path.GetFullPath(Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(configDirectory, configuredPath));
    }

    private static void RejectReparsePoint(string path, string label)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException($"{label} از نوع Symbolic Link/Junction است و برای بسته‌سازی پذیرفته نمی‌شود: {path}");
    }

    private static void UpdateIndex(string indexPath, PatchIndexEntry entry)
    {
        PatchIndex index;
        if (File.Exists(indexPath))
        {
            index = JsonStore.Deserialize<PatchIndex>(File.ReadAllText(indexPath));
            if (index.SchemaVersion != 1)
                throw new InvalidDataException("نسخه patches.json موجود پشتیبانی نمی‌شود.");
        }
        else
        {
            index = new PatchIndex();
        }

        index.Patches.RemoveAll(x => x.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
        index.Patches.Add(entry);
        index.Patches.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        JsonStore.Save(indexPath, index);
    }

    private static async Task UpdateChecksumsAsync(string outputRoot, CancellationToken cancellationToken)
    {
        var files = Directory.EnumerateFiles(outputRoot, "*.zip", SearchOption.TopDirectoryOnly)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var lines = new List<string>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hash = await HashUtil.Sha256FileAsync(file, cancellationToken);
            lines.Add($"{hash}  {Path.GetFileName(file)}");
        }
        var indexPath = Path.Combine(outputRoot, PatchRepositoryClient.IndexAssetName);
        if (File.Exists(indexPath))
        {
            var hash = await HashUtil.Sha256FileAsync(indexPath, cancellationToken);
            lines.Add($"{hash}  {PatchRepositoryClient.IndexAssetName}");
        }
        await WriteTextAtomicAsync(Path.Combine(outputRoot, "SHA256SUMS.txt"), string.Join(Environment.NewLine, lines) + Environment.NewLine, cancellationToken);
    }

    private static async Task WriteTextAtomicAsync(string path, string content, CancellationToken cancellationToken)
    {
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
    }
}
