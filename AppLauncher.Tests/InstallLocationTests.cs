using System.IO.Compression;
using AppLauncher.Models;
using AppLauncher.Services;
using AppLauncher.ViewModels;

namespace AppLauncher.Tests;

/// <summary>每個 APP 自己選安裝位置。</summary>
public sealed class InstallLocationTests : IDisposable
{
    private static readonly AppDefinition CarLog = new("carlog", "車輛紀錄", "asdZzz-coder/car", "\\.zip$", "CarLog.exe");

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "AppLauncherTests-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppStore _store;

    public InstallLocationTests()
    {
        Directory.CreateDirectory(_temp);
        _store = new AppStore(Path.Combine(_temp, "apps"), id => _folders.GetValueOrDefault(id));
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }

    private string Zip()
    {
        var path = Path.Combine(_temp, "a.zip");
        if (!File.Exists(path))
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("Application Files/CarLog_1_0/CarLog.exe").Open()))
                writer.Write("MZ");
        return path;
    }

    private string Folder(string name) => Path.Combine(_temp, name);

    [Fact]
    public void Install_GoesIntoChosenFolder_UnderAppId()
    {
        _folders["carlog"] = Folder("D-Apps");

        var v = _store.Install(CarLog, "v1.0.0", "a.zip", Zip());

        Assert.StartsWith(Path.Combine(Folder("D-Apps"), "carlog") + Path.DirectorySeparatorChar, v.ExePath);
        Assert.Equal("v1.0.0", Assert.Single(_store.GetInstalled(CarLog)).Tag);
        Assert.False(Directory.Exists(Path.Combine(_temp, "apps", "carlog")));
    }

    [Fact]
    public void NoChoice_UsesDefaultRoot()
    {
        var v = _store.Install(CarLog, "v1.0.0", "a.zip", Zip());
        Assert.StartsWith(Path.Combine(_temp, "apps", "carlog"), v.ExePath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // 不同磁碟：複製後刪除
    public void MoveApp_MovesAllVersions(bool copy)
    {
        _store.Install(CarLog, "v1.0.0", "a.zip", Zip());
        _store.Install(CarLog, "v1.1.0", "a.zip", Zip());
        var oldDir = _store.AppDirectory(CarLog);

        _store.MoveApp(CarLog, Folder("new place"), alwaysCopy: copy);
        _folders["carlog"] = Folder("new place");

        Assert.False(Directory.Exists(oldDir));
        var installed = _store.GetInstalled(CarLog);
        Assert.Equal(["v1.1.0", "v1.0.0"], installed.Select(v => v.Tag));
        Assert.All(installed, v => Assert.True(File.Exists(v.ExePath)));
        Assert.Empty(Directory.GetDirectories(Folder("new place")).Where(d => Path.GetFileName(d).StartsWith('.')));
    }

    [Fact]
    public void MoveApp_RunningVersion_FailsAndKeepsEverything()
    {
        var v = _store.Install(CarLog, "v1.0.0", "a.zip", Zip());

        using (File.Open(v.ExePath, FileMode.Open, FileAccess.Read, FileShare.Read)) // 模擬程式還開著
            Assert.ThrowsAny<IOException>(() => _store.MoveApp(CarLog, Folder("new place")));

        Assert.True(File.Exists(v.ExePath));
        Assert.Single(_store.GetInstalled(CarLog));
    }

    [Fact]
    public void CheckInstallFolder_RejectsBadChoices()
    {
        Assert.NotNull(_store.CheckInstallFolder(CarLog, "relative\\path"));
        Assert.NotNull(_store.CheckInstallFolder(CarLog, ""));

        // 目標已經有別的東西
        Directory.CreateDirectory(Path.Combine(Folder("busy"), "carlog"));
        File.WriteAllText(Path.Combine(Folder("busy"), "carlog", "mine.txt"), "x");
        Assert.Contains("已經有東西", _store.CheckInstallFolder(CarLog, Folder("busy")));

        // 目前安裝位置裡面
        _store.Install(CarLog, "v1.0.0", "a.zip", Zip());
        Assert.NotNull(_store.CheckInstallFolder(CarLog, Path.Combine(_store.AppDirectory(CarLog), "sub")));

        Assert.Null(_store.CheckInstallFolder(CarLog, Folder("fine")));
        Assert.True(Directory.Exists(Folder("fine")));
        Assert.Empty(Directory.GetFileSystemEntries(Folder("fine"))); // 試寫的檔案有刪掉
    }

    [Fact]
    public void DeleteAll_KeepsFilesTheLauncherDidNotPut()
    {
        _folders["carlog"] = Folder("D-Apps");
        _store.Install(CarLog, "v1.0.0", "a.zip", Zip());
        var appDir = _store.AppDirectory(CarLog);
        File.WriteAllText(Path.Combine(appDir, "notes.txt"), "使用者自己放的");

        _store.DeleteAll(CarLog);

        Assert.Empty(_store.GetInstalled(CarLog));
        Assert.True(File.Exists(Path.Combine(appDir, "notes.txt")));
    }

    [Fact]
    public void CleanupLeftovers_AlsoCleansChosenFolders()
    {
        _folders["carlog"] = Folder("D-Apps");
        var staging = Path.Combine(_store.AppDirectory(CarLog), ".staging-1234");
        Directory.CreateDirectory(staging);

        _store.CleanupLeftovers([CarLog]);

        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public void Settings_RememberInstallFolders()
    {
        var path = Path.Combine(_temp, "settings.json");
        var settings = new LauncherSettings();
        settings.InstallFolders["CarLog"] = @"D:\Apps";
        settings.Save(path);

        var loaded = LauncherSettings.Load(path);

        Assert.Equal(@"D:\Apps", loaded.GetInstallFolder("carlog")); // 不分大小寫
        Assert.Null(loaded.GetInstallFolder("ledger"));
    }

    [Fact]
    public void Dialog_ShowsTargetAndValidates()
    {
        var vm = new InstallLocationViewModel(CarLog, _store, Path.Combine(_temp, "apps"), Path.Combine(_temp, "apps"), installedCount: 0);

        Assert.True(vm.IsDefault);
        Assert.Equal("下載", vm.ConfirmText);

        vm.Folder = Folder("D-Apps");
        Assert.False(vm.IsDefault);
        Assert.Equal(Path.Combine(Folder("D-Apps"), "carlog"), vm.Target);
        Assert.True(vm.Validate());

        vm.Folder = "not a full path";
        Assert.Equal("", vm.Target);
        Assert.False(vm.Validate());
        Assert.NotNull(vm.Error);

        vm.UseDefaultCommand.Execute(null);
        Assert.True(vm.IsDefault);
        Assert.Null(vm.Error);

        var move = new InstallLocationViewModel(CarLog, _store, Folder("D-Apps"), Path.Combine(_temp, "apps"), installedCount: 2);
        Assert.Equal("搬到這裡", move.ConfirmText);
        Assert.Contains("2 個版本", move.Hint);
    }
}
