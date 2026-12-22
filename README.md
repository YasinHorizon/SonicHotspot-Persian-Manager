# Sonic Hotspot Persian Manager

> English version: [README.en.md](README.en.md)

نرم‌افزار ویندوزی **Sonic Hotspot Persian Manager** برای نصب، حذف، مدیریت و به‌روزرسانی فارسی‌سازهای بازی‌های Sonic.

> وضعیت فعلی پروژه در [STATUS.md](STATUS.md) و کارهای باقی‌مانده در [TODO.md](TODO.md) ثبت می‌شود.

## امکانات (هسته آماده و آزمایش‌شده)

- فهرست بازی‌های Sonic از فایل داده (`games.json`) — افزودن بازی جدید بدون تغییر کد
- شناسایی مسیر نصب بازی در Steam و Epic Games + انتخاب دستی مسیر
- نصب فارسی‌ساز با بسته استاندارد (`manifest.json` + فایل‌ها) و اعتبارسنجی کامل
- پشتیبان‌گیری خودکار قبل از هر تغییر، حذف و بازگردانی نسخه اصلی
- بازیابی خودکار پس از قطع ناگهانی (ژورنال نصب)
- دریافت فارسی‌سازها و نسخه‌های جدید برنامه از GitHub Releases با بررسی SHA-256
- گزارش عملیات و خطا به فارسی
- نسخه قابل حمل (فایل `portable.flag` کنار برنامه؛ داده‌ها در پوشه `Data`)

رابط کاربری WPF (فارسی، راست‌چین، تم تیره/روشن) نوشته شده و در انتظار اولین کامپایل و آزمایش روی ویندوز است؛ ببینید [STATUS.md](STATUS.md).

## ساختار مخزن

| مسیر | توضیح |
|---|---|
| `src/SonicHotspot.Core` | منطق اصلی (بدون وابستگی به رابط کاربری؛ قابل آزمایش) |
| `src/SonicHotspot.Presentation` | ViewModelها و جریان‌های کاربری (بدون وابستگی به WPF؛ قابل آزمایش) |
| `src/SonicHotspot.App` | رابط WPF (XAML، تم‌ها، دیالوگ‌ها) |
| `installer/` | اسکریپت Inno Setup (فارسی) |
| `tools/` | ابزارهای توسعه (`check_xaml.py`) |
| `tests/SonicHotspot.Core.Tests` | آزمون‌های واحد و سناریویی |
| `docs/` | قالب بسته فارسی‌ساز، معماری |
| `.github/workflows` | ساخت و آزمون خودکار |

## ساخت و آزمایش

نیازمند [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (نسخه LTS).

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

## قالب بسته فارسی‌ساز

[docs/PACKAGE_FORMAT.md](docs/PACKAGE_FORMAT.md)

## نکته حقوقی

در این مخزن **هیچ بازی یا فایل دارای حق نشر** (بازی، تصاویر رسمی، فایل‌های اصلی) منتشر نمی‌شود؛ فقط کد نرم‌افزار و بسته‌های فارسی‌سازی مجاز.

## ابزار سازندگان فارسی‌ساز

برای ساخت بسته استاندارد، تولید خودکار `manifest.json`، `patches.json` و هش‌های SHA-256 از `tools/SonicHotspot.PatchBuilder` استفاده کنید. راهنمای کامل در [`docs/PATCH_BUILDER.md`](docs/PATCH_BUILDER.md) قرار دارد.
