# قالب بسته فارسی‌ساز (نسخه ۱)

بسته یک فایل **ZIP** است:

```
manifest.json
files/...            ← فایل‌هایی که نصب می‌شوند (هر مسیری داخل ZIP مجاز است، ولی فقط فایل‌های معرفی‌شده در manifest نصب می‌شوند)
```

## manifest.json

> مثال زیر فقط **نمونه ساختار** است، نه یک فارسی‌ساز واقعی.

```json
{
  "schemaVersion": 1,
  "id": "example-patch-fa",
  "name": "نام فارسی‌ساز",
  "version": "1.0.0",
  "gameId": "sonic-frontiers",
  "compatibleGameVersions": ["1.*"],
  "requiredGameFiles": ["SonicFrontiers.exe"],
  "releaseDate": "2026-01-01",
  "author": "نام سازنده",
  "description": "توضیح کوتاه",
  "files": [
    {
      "source": "files/localization/fa.bin",
      "target": "data/localization/fa.bin",
      "action": "replace",
      "sha256": "<SHA-256 فایل داخل بسته>",
      "originalSha256": ["<SHA-256 مجاز فایل اصلی بازی (اختیاری ولی توصیه می‌شود)>"]
    },
    {
      "source": "files/fonts/vazir.ttf",
      "target": "data/fonts/vazir.ttf",
      "action": "add",
      "sha256": "<SHA-256>"
    }
  ]
}
```

| فیلد | توضیح |
|---|---|
| `id`, `gameId` | حروف کوچک انگلیسی، عدد و خط تیره (۲ تا ۶۳ نویسه). `gameId` باید با `id` یکی از بازی‌های فهرست بازی‌ها یکی باشد |
| `version` | مثل `1.2.0` |
| `compatibleGameVersions` | الگوهای نسخه بازی؛ `*` به معنی هر چیزی. خالی = بدون محدودیت |
| `requiredGameFiles` | فایل‌هایی (نسبت به پوشه بازی) که باید وجود داشته باشند |
| `files[].action` | `replace`: فایل موجود جایگزین می‌شود (نسخه اصلی پشتیبان‌گیری می‌شود). `add`: فایل جدید اضافه می‌شود (اگر از قبل وجود داشته باشد نصب رد می‌شود) |
| `files[].sha256` | الزامی؛ پیش از نصب و بعد از نصب بررسی می‌شود |
| `files[].originalSha256` | اختیاری؛ اگر داده شود فایل اصلی بازی باید یکی از این هش‌ها را داشته باشد (قوی‌ترین بررسی سازگاری) |

## قوانین امنیتی که برنامه اعمال می‌کند

- مسیرهای مطلق، `..`، درایو (`C:`)، جریان‌های جایگزین (`:`)، نام‌های رزروشده ویندوز و عبور از میان‌بر/پیوند نمادین رد می‌شوند.
- ورودی مشکوک در ZIP، فایل تکراری، حجم یا نسبت فشرده‌سازی غیرعادی → بسته رد می‌شود.
- بسته‌ای که فایل اجرایی/کتابخانه دارد (`exe`, `dll`, `bat`, `asi`, …) فقط با تأیید صریح کاربر نصب می‌شود. برنامه هیچ فایلی را اجرا نمی‌کند.
- الگوی عمومی `*` به معنی پذیرش همه نسخه‌ها است، اما سازگاری را اثبات نمی‌کند. اگر بسته فقط از `*` استفاده کند و برای همه فایل‌های جایگزین‌شونده هش فایل اصلی ارائه ندهد، نصب فقط با تأیید صریح کاربر انجام می‌شود.
- اگر نسخه بازی قابل شناسایی نباشد و هش فایل‌های اصلی هم در بسته نباشد، نصب فقط با تأیید صریح کاربر انجام می‌شود.

## انتشار روی GitHub Releases

هر Release در مخزن فارسی‌سازها شامل:

1. یک یا چند فایل `*.zip` (بسته‌ها)
2. فایل `patches.json`:

```json
{
  "schemaVersion": 1,
  "patches": [
    {
      "id": "example-patch-fa",
      "name": "نام فارسی‌ساز",
      "gameId": "sonic-frontiers",
      "version": "1.0.0",
      "compatibleGameVersions": ["1.*"],
      "description": "توضیح",
      "releaseDate": "2026-01-01",
      "asset": "example-patch-fa-1.0.0.zip",
      "sha256": "<SHA-256 فایل zip>",
      "size": 123456
    }
  ]
}
```

برنامه فقط از `https://github.com` و `*.githubusercontent.com` دانلود می‌کند، هش و حجم را با `patches.json` مقایسه می‌کند و سپس `id`/`gameId`/`version` داخل manifest را با ورودی فهرست تطبیق می‌دهد.

## افزودن بازی جدید (بدون تغییر کد)

فایل JSON در پوشه `%LocalAppData%\SonicHotspot\PersianManager\games.d\` قرار دهید:

```json
{
  "id": "sonic-new-game",
  "name": "Sonic New Game",
  "nameFa": "نام فارسی",
  "executableNames": ["Game.exe"],
  "steamNames": ["Sonic New Game"],
  "epicNames": ["Sonic New Game"],
  "accentColor": "#2D8CFF"
}
```
