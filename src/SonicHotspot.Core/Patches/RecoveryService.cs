namespace SonicHotspot.Core;

public sealed record RecoveryReport(int RolledBack, int AlreadyCompleted, List<string> Problems)
{
    public bool NothingToDo => RolledBack == 0 && AlreadyCompleted == 0 && Problems.Count == 0;
}

/// <summary>Run at startup: repairs installs that were interrupted by a crash, power loss or forced close.</summary>
public sealed class RecoveryService
{
    readonly AppPaths _paths;
    readonly InstallStore _store;
    readonly OperationLog _log;

    public RecoveryService(AppPaths paths, InstallStore store, OperationLog log)
    {
        _paths = paths; _store = store; _log = log;
    }

    public async Task<RecoveryReport> RecoverAsync()
    {
        int rolled = 0, completed = 0;
        var problems = new List<string>();
        if (!Directory.Exists(_paths.JournalDir)) return new(0, 0, problems);

        foreach (var file in Directory.EnumerateFiles(_paths.JournalDir, "*.json").ToList())
        {
            TransactionJournal? j;
            try { j = JsonStore.Load<TransactionJournal>(file); }
            catch (SonicException)
            {
                var bad = file + ".corrupt";
                File.Move(file, bad, overwrite: true);
                problems.Add($"فایل ژورنال خراب بود و کنار گذاشته شد: {Path.GetFileName(bad)}");
                continue;
            }
            if (j is null) continue;

            var rec = _store.Get(j.GameId, j.PatchId);
            if (rec is not null && rec.InstallId == j.TransactionId)
            {
                File.Delete(file); // install had finished; only the journal cleanup was missed
                completed++;
                continue;
            }

            OperationLock gl;
            try { gl = OperationLock.Acquire(_paths.LockFor(j.GameId)); }
            catch (SonicException) { problems.Add($"بازیابی {j.PatchId} فعلاً ممکن نیست: عملیات دیگری در حال انجام است."); continue; }
            using (gl)
            {
                _log.Warn($"نصب نیمه‌کاره «{j.PatchId}» پیدا شد؛ بازگردانی…");
                var rb = await RollbackRunner.RunAsync(j, _paths, _log);
                if (rb.Success) { File.Delete(file); rolled++; }
                else problems.AddRange(rb.Problems.Select(p => $"{j.PatchId}: {p}"));
            }
        }
        return new RecoveryReport(rolled, completed, problems);
    }
}
