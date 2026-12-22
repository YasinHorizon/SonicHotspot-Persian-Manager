# راهنمای Sonic Hotspot Patch Builder

`tools/SonicHotspot.PatchBuilder` ابزار داخلی تیم SHRDG برای تبدیل فایل‌های آماده فارسی‌ساز به قالبی است که Sonic Hotspot Persian Manager نصب می‌کند.

## پیش‌نیاز

- .NET 10 SDK
- سورس مخزن SonicHotspot-Persian-Manager
- فایل‌های فارسی‌ساز و فهرست دقیق مسیر مقصد هر فایل نسبت به پوشه بازی

## ساخت پروژه بسته‌ساز

```powershell
dotnet run --project tools/SonicHotspot.PatchBuilder -- init .\MyNewPatch
```

این دستور `patcher.json`، پوشه `payload` و راهنمای فارسی می‌سازد.

## تنظیم patcher.json

- `id`: شناسه یکتا با حروف کوچک انگلیسی، عدد و خط تیره.
- `name`: نام قابل نمایش فارسی‌ساز.
- `version`: شماره نسخه مانند `1.0.0`.
- `gameId`: شناسه موجود در `src/SonicHotspot.Core/Data/games.json`.
- `compatibleGameVersions`: نسخه یا الگوهای واقعی بازی که تستر تأیید کرده است. `*` همه نسخه‌ها را می‌پذیرد و سازگاری را اثبات نمی‌کند.
- `requiredGameFiles`: فایل‌های لازم نسبت به ریشه بازی، مانند `SonicFrontiers.exe`.
- `sourceDirectory`: پوشه حاوی فایل‌های فارسی‌ساز، معمولاً `payload`.
- `files[].source`: مسیر فایل نسبت به `sourceDirectory`.
- `files[].target`: مسیر مقصد فایل نسبت به ریشه نصب بازی.
- `files[].action`: برای جایگزینی فایل موجود `replace` و برای افزودن فایل جدید `add`.
- `files[].originalSha256`: هش‌های شناخته‌شده فایل اصلی بازی، اگر قبلاً از نسخه تمیز همان build استخراج شده‌اند.
- `originalGameDirectory` و `captureOriginalHashes`: اگر یک پوشه تمیز از دقیقاً همان build آزمایش‌شده دارید، ابزار می‌تواند هش فایل‌های `replace` را خودش ثبت کند. پوشه بازی تغییرکرده یا مودشده را به‌عنوان نسخه اصلی معرفی نکنید.

فایل‌های `source` و `target` باید مسیر نسبی امن باشند. مسیرهای مطلق، `..`، لینک نمادین، نام‌های تکراری و مسیرهای ناامن پذیرفته نمی‌شوند.

## ساخت بسته

```powershell
dotnet run --project tools/SonicHotspot.PatchBuilder -- build .\MyNewPatch\patcher.json
```

پوشه `dist` کنار `patcher.json` ساخته می‌شود و شامل موارد زیر است:

- `<id>-<version>.zip`: بسته نصب‌شدنی شامل `manifest.json` و فایل‌های payload.
- `patches.json`: فهرست مناسب پیوست Release. با ساخت چند بسته در یک `dist`، ورودی بسته‌های دیگر حفظ می‌شود و همان شناسه به نسخه تازه به‌روزرسانی می‌شود.
- فایل‌های `.sha256` و `SHA256SUMS.txt`.

## اعتبارسنجی بسته

```powershell
dotnet run --project tools/SonicHotspot.PatchBuilder -- verify .\MyNewPatch\dist\my-patch-1.0.0.zip
```

این دستور بسته را با همان `PatchPackage` مورد استفاده برنامه باز می‌کند و هش تمام فایل‌های payload را مجدداً بررسی می‌کند.

## انتشار در GitHub

در مخزن `YasinHorizon/SonicHotspot-Persian-Patches` یک Release برای نسخه موردنظر بسازید و فایل ZIP همان بسته و `patches.json` داخل پوشه `dist` را به‌عنوان Release Assets اضافه کنید. برای چند فارسی‌ساز در یک Release، ابتدا همه بسته‌ها را با همان پوشه خروجی بسازید تا `patches.json` شامل همه شناسه‌ها باشد.

## نکته سازگاری و تست

Patch Builder فایل‌ها و هش‌ها را می‌سازد، اما سازگاری بازی را حدس نمی‌زند. نسخه بازی و هش فایل‌های اصلی فقط بعد از آزمایش روی همان build توسط تستر ثبت شوند. آزمایش نصب، اجرای بازی، حذف فارسی‌ساز و بازگردانی فایل‌های اصلی همچنان باید توسط تستر انجام شود.

## اجرای نسخه آماده ویندوز بدون نصب SDK

پس از موفقیت Build Artifacts، فایل `SonicHotspotPatchBuilder-...zip` را از Artifact به نام `windows-build` دریافت و استخراج کنید. فایل `SonicHotspot.PatchBuilder.exe` مستقل است و به نصب .NET SDK نیاز ندارد.

```powershell
.\SonicHotspot.PatchBuilder.exe --help
.\SonicHotspot.PatchBuilder.exe init .\MyNewPatch
.\SonicHotspot.PatchBuilder.exe build .\MyNewPatch\patcher.json
```
