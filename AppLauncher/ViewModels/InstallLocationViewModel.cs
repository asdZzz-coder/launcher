using System.IO;
using AppLauncher.Models;
using AppLauncher.Services;

namespace AppLauncher.ViewModels;

/// <summary>
/// 選 APP 要裝在哪個資料夾：第一次下載時詢問，或從「⋯」選單變更（已下載的版本會一起搬過去）。
/// 程式實際放在選的資料夾裡的 &lt;id&gt; 資料夾。
/// </summary>
public sealed class InstallLocationViewModel : ObservableObject
{
    private readonly AppDefinition _app;
    private readonly AppStore _store;
    private string _folder;
    private string? _error;

    /// <param name="current">目前的安裝位置（選的資料夾，不含 &lt;id&gt;）。</param>
    /// <param name="defaultFolder">預設位置。</param>
    /// <param name="installedCount">已下載幾個版本；大於 0 表示是變更位置，會搬移。</param>
    public InstallLocationViewModel(AppDefinition app, AppStore store, string current, string defaultFolder, int installedCount)
    {
        _app = app;
        _store = store;
        _folder = current;
        DefaultFolder = defaultFolder;
        InstalledCount = installedCount;
        UseDefaultCommand = new RelayCommand(() => Folder = DefaultFolder, () => !IsDefault);
    }

    public string AppName => _app.Name;
    public string DefaultFolder { get; }
    public int InstalledCount { get; }
    public bool IsMove => InstalledCount > 0;

    public string Title => IsMove ? $"變更「{AppName}」的安裝位置" : $"「{AppName}」要裝在哪裡？";

    public string Hint => IsMove
        ? $"已下載的 {InstalledCount} 個版本會一起搬到新位置。你在程式裡的資料不在這裡，不會受影響。"
        : "之後的更新也會裝在同一個地方，要換位置可以從卡片的「⋯」選單 →「變更安裝位置…」。";

    public string ConfirmText => IsMove ? "搬到這裡" : "下載";

    /// <summary>使用者選的資料夾。</summary>
    public string Folder
    {
        get => _folder;
        set
        {
            if (!SetProperty(ref _folder, value?.Trim() ?? "")) return;
            Error = null;
            OnPropertyChanged(nameof(Target));
            OnPropertyChanged(nameof(IsDefault));
            RelayCommand.Refresh();
        }
    }

    /// <summary>程式實際會放的資料夾。</summary>
    public string Target
    {
        get
        {
            try { return Path.IsPathFullyQualified(Folder) ? AppStore.AppDirectoryIn(Folder, _app) : ""; }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
        }
    }

    public bool IsDefault => Path.IsPathFullyQualified(Folder) &&
                             LauncherSettings.SameFolder(Folder, DefaultFolder);

    public string? Error { get => _error; private set => SetProperty(ref _error, value); }

    public RelayCommand UseDefaultCommand { get; }

    /// <summary>按「下載／搬到這裡」：檢查資料夾能不能用，不行時顯示原因並回傳 false。</summary>
    public bool Validate()
    {
        try { Error = _store.CheckInstallFolder(_app, Folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Error = "資料夾路徑不正確，請重新選擇";
        }
        return Error == null;
    }
}
