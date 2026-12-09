using System.Windows;

namespace AppLauncher.ViewModels;

public static class Dialogs
{
    public static bool Confirm(string message, string title = "APP 啟動器") =>
        MessageBox.Show(Application.Current?.MainWindow!, message, title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>開「選擇要刪除的版本」視窗，按「刪除」回傳 true。</summary>
    public static bool ChooseVersionsToDelete(DeleteVersionsViewModel vm) =>
        new DeleteVersionsWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog() == true;

    /// <summary>開「選擇資料夾」視窗，按「開啟」回傳 true。</summary>
    public static bool ChooseFolder(FolderPickerViewModel vm) =>
        new FolderPickerWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog() == true;

    /// <summary>開「安裝位置」視窗，按「下載／搬到這裡」回傳 true。</summary>
    public static bool ChooseInstallLocation(InstallLocationViewModel vm) =>
        new InstallLocationWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog() == true;

    public static void Error(string message, string title = "APP 啟動器") =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
}
