using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using InteropToolApp.ViewModels;

namespace InteropToolApp.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Vm?.ScanCommand.Execute(null);
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "게임 폴더 또는 Steam 라이브러리 폴더 선택",
                AllowMultiple = false
            });

            if (folders.Count > 0 && Vm is { } vm && folders[0].TryGetLocalPath() is { } path)
            {
                vm.SearchPath = path;
                vm.ScanCommand.Execute(null);
            }
        }
        catch (Exception ex)
        {
            if (Vm is { } vm) vm.StatusMessage = $"폴더 선택 오류: {ex.Message}";
        }
    }
}
