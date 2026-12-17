# معماری

```
SonicHotspot.Core  (net10.0، بدون UI)
 ├─ Infrastructure  AppPaths, JsonStore (نوشتن اتمیک), OperationLog, OperationLock, HashUtil, VersionUtil
 ├─ Security        PathGuard (تنها نقطه تصمیم‌گیری درباره مسیرها)
 ├─ Games           GameCatalog, GameValidator, GameLocator (Steam/Epic), GameRegistry, VdfParser
 ├─ Patches         PatchPackage, InstallEngine, UninstallEngine, RecoveryService, BackupService,
 │                  InstallStore, PatchLibrary, Transaction/RollbackRunner
 └─ Online          GitHubClient, Downloader, PatchRepositoryClient, AppUpdateChecker
```

```
SonicHotspot.Presentation (net10.0، بدون WPF)  ← MVVM: MainViewModel، ۹ صفحه، OperationHost (تنها جای گرفتن استثناها)، PatchWorkflow (تأییدها + فراخوانی Core)
SonicHotspot.App (net10.0-windows، WPF)        ← XAML، تم‌ها، DialogService، ShellService
```

ViewModelها فقط به `IDialogService` / `IShellService` وابسته‌اند؛ در آزمون‌ها نسخه جعلی آن‌ها استفاده می‌شود.

## جریان نصب

1. Preflight (سازگاری، تداخل، اجرای بازی، فضای خالی) — هیچ تغییری نمی‌دهد
2. اعتبارسنجی SHA-256 همه فایل‌های بسته
3. ثبت ژورنال → پشتیبان‌گیری از فایل‌های اصلی (با تأیید هش) → ثبت پوشه‌هایی که ساخته می‌شوند
4. نوشتن هر فایل در `*.sfa-tmp` کنار مقصد، بررسی هش، سپس جابه‌جایی
5. بررسی نهایی هش روی دیسک → ثبت `InstallRecord` → حذف ژورنال

هر خطا یا لغو → `RollbackRunner` (idempotent). قطع ناگهانی → `RecoveryService` هنگام اجرای بعدی.

## حذف

`PlanAsync` (فقط تحلیل) → تأیید کاربر → اجرا. فایل‌هایی که بعد از نصب تغییر کرده‌اند (به‌روزرسانی بازی/ویرایش کاربر) حفظ می‌شوند، مگر کاربر صریحاً «بازگردانی اجباری» بخواهد. عملیات حذف idempotent است.

## داده‌های برنامه

`%LocalAppData%\SonicHotspot\PersianManager\` — `installs/`, `backups/`, `journal/`, `library/`, `logs/`, `games.d/`, `settings.json`, `game-paths.json`

## آزمون

همه سناریوهای بخش «تست و کیفیت» مشخصات پروژه (نصب موفق، حذف، بازگردانی، نسخه ناسازگار، مسیر اشتباه، بسته خراب، قطع حین نصب، اجرای مجدد پس از بسته‌شدن ناگهانی) در `tests/SonicHotspot.Core.Tests` پوشش داده شده‌اند.
