using SonicHotspot.Presentation;
using Xunit;

namespace SonicHotspot.Core.Tests;

public class PortableTests
{
    static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "sfa-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Flag_file_switches_all_data_to_a_folder_next_to_the_program()
    {
        var exeDir = NewDir();
        try
        {
            File.WriteAllText(Path.Combine(exeDir, AppPaths.PortableFlagFile), "");
            var paths = AppPaths.Resolve(exeDir);
            Assert.True(paths.IsPortable);
            Assert.Equal(Path.Combine(Path.GetFullPath(exeDir), "Data"), paths.Root);
            paths.EnsureCreated();
            Assert.True(Directory.Exists(paths.BackupsDir));
            Assert.StartsWith(paths.Root, paths.SettingsFile);
        }
        finally { TestFs.ForceDelete(exeDir); }
    }

    [Fact]
    public void Without_the_flag_the_normal_per_user_folder_is_used()
    {
        var exeDir = NewDir();
        try
        {
            var paths = AppPaths.Resolve(exeDir);
            Assert.False(paths.IsPortable);
            Assert.Equal(AppPaths.Default().Root, paths.Root);
            Assert.False(Directory.Exists(Path.Combine(exeDir, "Data")));
            Assert.False(AppPaths.Resolve(null).IsPortable);
        }
        finally { TestFs.ForceDelete(exeDir); }
    }

    [Fact]
    public void Unwritable_portable_folder_falls_back_to_the_user_folder()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess) return; // read-only folders only block writes for unprivileged Unix users
        var exeDir = NewDir();
        try
        {
            File.WriteAllText(Path.Combine(exeDir, AppPaths.PortableFlagFile), "");
            File.SetAttributes(exeDir, FileAttributes.ReadOnly);
            var paths = AppPaths.Resolve(exeDir);
            Assert.False(paths.IsPortable);
            Assert.Equal(AppPaths.Default().Root, paths.Root);
        }
        finally { TestFs.ForceDelete(exeDir); }
    }

    [Fact]
    public void Portable_mode_is_shown_in_settings_and_full_install_cycle_stays_inside_the_data_folder()
    {
        var exeDir = NewDir();
        try
        {
            var paths = new AppPaths(Path.Combine(exeDir, "Data"), isPortable: true);
            var svc = new ManagerService(paths, "1.0.0", new ManagerServiceOptions { Process = new FakeProcess(), Versions = new FakeVersions(), Sources = new LocatorSources() });
            var settings = new SettingsViewModel(svc, new OperationHost(new FakeDialogs(), svc.Log), new FakeShell());
            Assert.Contains("قابل حمل", settings.DataModeText);
            Assert.Equal(paths.Root, settings.DataFolder);
            Assert.True(Directory.Exists(paths.InstallsDir));

            var normal = new SettingsViewModel(new ManagerService(new AppPaths(Path.Combine(exeDir, "Other")), "1.0.0"), new OperationHost(new FakeDialogs(), svc.Log), new FakeShell());
            Assert.DoesNotContain("قابل حمل", normal.DataModeText);
        }
        finally { TestFs.ForceDelete(exeDir); }
    }
}
