using System.Text;
using SonicHotspot.Core;

namespace SonicHotspot.PatchBuilder;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "init":
                    if (args.Length < 2) throw new ArgumentException("مسیر پوشه پروژه را وارد کنید.");
                    CreateProjectTemplate(args[1]);
                    return 0;

                case "build":
                    if (args.Length < 2) throw new ArgumentException("مسیر patcher.json را وارد کنید.");
                    var output = args.Length >= 3 ? args[2] : null;
                    var result = await new PatchPackageBuilder().BuildAsync(args[1], output);
                    Console.WriteLine();
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("بسته با موفقیت ساخته و با موتور اصلی برنامه اعتبارسنجی شد.");
                    Console.ResetColor();
                    Console.WriteLine($"ZIP: {result.PackagePath}");
                    Console.WriteLine($"Index: {result.IndexPath}");
                    Console.WriteLine($"فایل‌ها: {result.FileCount}");
                    Console.WriteLine($"حجم: {FormatSize(result.SizeBytes)}");
                    Console.WriteLine($"SHA-256: {result.Sha256}");
                    if (result.RequiresCompatibilityConfirmation)
                    {
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine("هشدار: نسخه بازی یا هش فایل‌های اصلی برای اثبات سازگاری کافی نیست. برنامه هنگام نصب تأیید صریح می‌خواهد.");
                        Console.ResetColor();
                    }
                    Console.WriteLine("برای GitHub Release، فایل ZIP و patches.json را بارگذاری کنید.");
                    return 0;

                case "verify":
                    if (args.Length < 2) throw new ArgumentException("مسیر فایل ZIP را وارد کنید.");
                    await VerifyAsync(args[1]);
                    return 0;

                default:
                    throw new ArgumentException($"دستور ناشناخته است: {args[0]}");
            }
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine("خطا: " + ex.Message);
            Console.ResetColor();
            return 1;
        }
    }

    private static async Task VerifyAsync(string path)
    {
        using var package = PatchPackage.Open(path);
        await package.VerifyPayloadAsync();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("بسته معتبر است. Manifest و SHA-256 تمام فایل‌ها تأیید شدند.");
        Console.ResetColor();
        Console.WriteLine($"نام: {package.Manifest.Name}");
        Console.WriteLine($"بازی: {package.Manifest.GameId}");
        Console.WriteLine($"نسخه: {package.Manifest.Version}");
        Console.WriteLine($"تعداد فایل‌ها: {package.Manifest.Files.Count}");
        Console.WriteLine($"SHA-256 ZIP: {await package.ComputeSha256Async()}");
    }

    private static void CreateProjectTemplate(string path)
    {
        var root = Path.GetFullPath(path);
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "payload"));
        var configPath = Path.Combine(root, "patcher.json");
        if (File.Exists(configPath))
            throw new IOException($"فایل از قبل وجود دارد و بازنویسی نشد: {configPath}");

        var template = new PatchBuildConfig
        {
            Id = "sonic-frontiers-persian",
            Name = "نام فارسی‌ساز",
            Version = "1.0.0",
            GameId = "sonic-frontiers",
            Author = "Sonic Hotspot Research & Development Group (SHRDG)",
            Description = "توضیحات فارسی‌ساز را وارد کنید.",
            ReleaseDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CompatibleGameVersions = new() { "*" },
            RequiredGameFiles = new() { "SonicFrontiers.exe" },
            SourceDirectory = "payload",
            CaptureOriginalHashes = false,
            Files = new()
            {
                new PatchBuildFile
                {
                    Source = "image/x64/raw/text/example.pac",
                    Target = "image/x64/raw/text/example.pac",
                    Action = "replace",
                },
            },
        };
        WriteConfig(configPath, JsonStore.Serialize(template));
        File.WriteAllText(Path.Combine(root, "README-BUILDER-FA.txt"), BuilderReadme, new UTF8Encoding(false));
        Console.WriteLine($"پروژه بسته‌ساز ساخته شد: {root}");
        Console.WriteLine("فایل‌های فارسی‌ساز را داخل payload قرار دهید و مسیرهای patcher.json را کامل کنید.");
    }

    private static void WriteConfig(string path, string content) => File.WriteAllText(path, content, new UTF8Encoding(false));

    private const string BuilderReadme = """
Sonic Hotspot Patch Builder
===========================

1) فایل‌های فارسی‌ساز را در پوشه payload قرار دهید.
2) patcher.json را باز کنید.
3) برای هر فایل، Source را نسبت به payload و Target را نسبت به ریشه بازی وارد کنید.
4) Action را برای فایل موجود بازی replace و برای فایل جدید add قرار دهید.
5) برای ثبت هش فایل اصلی، یک نسخه تمیز و بدون تغییر از همان نسخه بازی در OriginalGameDirectory قرار دهید و CaptureOriginalHashes را true کنید.
6) CompatibleGameVersions را با نسخه واقعی بازی که تستر تأیید کرده پر کنید. از * فقط وقتی اطلاعات سازگاری ندارید استفاده کنید. wildcard به‌تنهایی سازگاری را ثابت نمی‌کند.
7) در پوشه ابزار فرمان زیر را اجرا کنید:

   dotnet run --project tools/SonicHotspot.PatchBuilder -- build "مسیر\patcher.json"

خروجی در dist ساخته می‌شود:
- شناسه-نسخه.zip
- patches.json
- فایل‌های SHA256 و SHA256SUMS.txt

برای هر GitHub Release در مخزن فارسی‌سازها، ZIP و patches.json همان انتشار را به‌عنوان Asset بارگذاری کنید.
قبل از انتشار، بسته را با دستور verify بررسی کنید و نصب واقعی را به تستر بسپارید.
""";

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} بایت";

        double value = bytes / 1024.0;
        string[] units = { "کیلوبایت", "مگابایت", "گیگابایت", "ترابایت" };
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Sonic Hotspot Patch Builder");
        Console.WriteLine();
        Console.WriteLine("دستورها:");
        Console.WriteLine("  init <folder>                 ساخت پوشه و فایل تنظیمات نمونه");
        Console.WriteLine("  build <patcher.json> [dist]   ساخت ZIP، manifest، patches.json و SHA-256");
        Console.WriteLine("  verify <package.zip>          بررسی Manifest و هش تمام فایل‌های بسته");
    }
}
