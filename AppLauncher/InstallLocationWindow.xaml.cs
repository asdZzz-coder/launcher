using System.IO;
using System.Windows;
using AppLauncher.Services;
using AppLauncher.ViewModels;
using Microsoft.Win32;

namespace AppLauncher;

/// <summary>選 APP 的安裝位置。按「下載／搬到這裡」且資料夾可以用時 DialogResult 為 true，選的資料夾在 InstallLocationViewModel.Folder。</summary>
public partial class InstallLocationWindow : Window
{
    private readonly InstallLocationViewModel _vm;

    public InstallLocationWindow(InstallLocationViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => FolderBox.Focus();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = $"選擇「{_vm.AppName}」要裝在哪個資料夾" };
        if (Directory.Exists(_vm.Folder)) dialog.InitialDirectory = _vm.Folder;
        if (dialog.ShowDialog(this) == true) _vm.Folder = dialog.FolderName;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Validate()) DialogResult = true;
    }
}
