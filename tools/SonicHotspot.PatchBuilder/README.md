# Sonic Hotspot Patch Builder

ابزار خط فرمان داخلی برای سازندگان فارسی‌سازها.

## دستورات

```powershell
# ساخت پوشه پروژه و patcher.json نمونه
dotnet run --project tools/SonicHotspot.PatchBuilder -- init .\MyNewPatch

# ساخت ZIP و patches.json
dotnet run --project tools/SonicHotspot.PatchBuilder -- build .\MyNewPatch\patcher.json

# اعتبارسنجی یک ZIP موجود
dotnet run --project tools/SonicHotspot.PatchBuilder -- verify .\MyNewPatch\dist\my-patch-1.0.0.zip
```

راهنمای کامل: `docs/PATCH_BUILDER.md`.

نسخه آماده ویندوز نیز از Artifact به نام `windows-build` در GitHub Actions، داخل فایل `SonicHotspotPatchBuilder-*.zip` قرار می‌گیرد. فایل EXE داخل آن self-contained است و به .NET SDK نیاز ندارد.
