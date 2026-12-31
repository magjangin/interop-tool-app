using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InteropToolApp.Models;
using InteropToolApp.Services;

namespace InteropToolApp.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly XrefOverflowPatcher _patcher = new();
    private readonly GameScanner _scanner;
    private List<InteropGameReport> _reports = [];

    [ObservableProperty] private string _searchPath = "";
    [ObservableProperty] private bool _only32Bit = true;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _statusMessage = "검사할 준비가 됐습니다.";
    [ObservableProperty] private int _scanDone;
    [ObservableProperty] private int _scanTotal = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(PatchAllCommand), nameof(PatchSelectedCommand), nameof(RollbackSelectedCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(PatchSelectedCommand), nameof(RollbackSelectedCommand), nameof(OpenFolderCommand), nameof(OpenLogCommand))]
    private InteropGameReport? _selectedGame;

    public MainWindowViewModel() => _scanner = new GameScanner(_patcher);

    [ObservableProperty] private ObservableCollection<InteropGameReport> _games = [];
    public bool HasSelection => SelectedGame is not null;

    private bool CanScan => !IsBusy;
    private bool CanPatchAll => !IsBusy && _reports.Any(r => r.CanPatch);
    private bool CanPatchSelected => !IsBusy && SelectedGame is { CanPatch: true };
    private bool CanRollbackSelected => !IsBusy && SelectedGame is { CanRollback: true };
    private bool CanOpenLog => SelectedGame is { } game && File.Exists(GameScanner.LogPathOf(game.GameDir));

    partial void OnOnly32BitChanged(bool value) => RefreshList();

    [RelayCommand(CanExecute = nameof(CanScan), IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct)
    {
        IsBusy = true;
        StatusMessage = "게임을 검사하는 중...";
        (ScanDone, ScanTotal) = (0, 1);
        try
        {
            string path = SearchPath;
            var dirs = await Task.Run(() => GameScanner.ResolveGameDirs(path), ct);
            if (dirs.Count == 0)
            {
                StatusMessage = "게임 폴더를 찾지 못했습니다. 경로를 확인하세요.";
                return;
            }

            bool running = true;
            var progress = new LatestProgress<(int Done, int Total)>(p =>
            {
                if (running && !ct.IsCancellationRequested) (ScanTotal, ScanDone) = (p.Total, p.Done);
            });
            try
            {
                _reports = [.. await _scanner.ScanAsync(dirs, progress, ct)];
            }
            finally
            {
                running = false;
            }
            RefreshList();
            StatusMessage = $"검사 완료 — 폴더 {dirs.Count}개";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "검사를 취소했습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusMessage = $"검사 실패: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanPatchAll))]
    private Task PatchAllAsync() => ModifyAsync(_reports.Where(r => r.CanPatch).ToList(), _patcher.Apply);

    [RelayCommand(CanExecute = nameof(CanPatchSelected))]
    private Task PatchSelectedAsync() => ModifyAsync([SelectedGame!], _patcher.Apply);

    [RelayCommand(CanExecute = nameof(CanRollbackSelected))]
    private Task RollbackSelectedAsync() => ModifyAsync([SelectedGame!], _patcher.Rollback);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenFolder() => Start(SystemToolPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), SelectedGame!.GameDir);

    // .log는 연결된 프로그램이 없는 PC가 있어 메모장으로 연다.
    [RelayCommand(CanExecute = nameof(CanOpenLog))]
    private void OpenLog() => Start(SystemToolPath(Environment.SystemDirectory, "notepad.exe"), GameScanner.LogPathOf(SelectedGame!.GameDir));

    private static string SystemToolPath(string directory, string exeName) =>
        OperatingSystem.IsWindows() && directory.Length > 0 ? Path.Combine(directory, exeName) : exeName;

    private async Task ModifyAsync(IReadOnlyList<InteropGameReport> targets, Func<string, PatchResult> action)
    {
        IsBusy = true;
        try
        {
            // 게임마다 DLL을 백업하고 다시 쓰므로 여러 개면 시간이 걸린다. 어디까지 했는지 보여 준다.
            bool running = true;
            var progress = new LatestProgress<(int Index, string Name)>(p =>
            {
                if (running && IsBusy) StatusMessage = $"처리 중 {p.Index}/{targets.Count}: {p.Name}";
            });
            var outcomes = await Task.Run(() =>
            {
                try
                {
                    return targets.Select((t, i) =>
                    {
                        progress.Report((i + 1, t.GameName));
                        return Modify(t, action);
                    }).ToList();
                }
                finally
                {
                    running = false;
                }
            });
            foreach (var (before, after, _) in outcomes)
            {
                int index = _reports.IndexOf(before);
                if (index >= 0) _reports[index] = after;
            }

            RefreshList();
            var failures = outcomes.Where(o => !o.Result.Success).ToList();
            StatusMessage = outcomes.Count == 1
                ? $"{outcomes[0].Before.GameName}: {outcomes[0].Result.Message}"
                : failures.Count == 0
                    ? $"{outcomes.Count}개 게임을 모두 패치했습니다."
                    : $"성공 {outcomes.Count - failures.Count}개, 실패 {failures.Count}개 — "
                      + string.Join(" / ", failures.Select(f => $"{f.Before.GameName}: {f.Result.Message}"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private (InteropGameReport Before, InteropGameReport After, PatchResult Result) Modify(
        InteropGameReport game, Func<string, PatchResult> action)
    {
        try
        {
            var result = action(game.DllPath!);
            return (game, _scanner.ScanGame(game.GameDir) ?? game, result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return (game, game, new PatchResult(false, $"바꾸지 못했습니다(게임을 끄고 다시 시도): {ex.Message}"));
        }
    }

    private void RefreshList()
    {
        string? selectedDir = SelectedGame?.GameDir;
        Games = new ObservableCollection<InteropGameReport>(_reports.Where(r => r.Is32Bit || !Only32Bit));
        SelectedGame = Games.FirstOrDefault(g => g.GameDir == selectedDir) ?? Games.FirstOrDefault();

        int x86 = _reports.Count(r => r.Is32Bit);
        Summary = $"IL2CPP {_reports.Count}개 중 32비트 {x86}개 · 패치 필요 {_reports.Count(r => r.CanPatch)}개";
        PatchAllCommand.NotifyCanExecuteChanged();
    }

    private sealed class LatestProgress<T>(Action<T> show, int intervalMs = 50) : IProgress<T>
    {
        private readonly object _gate = new();
        private T? _latest;
        private bool _scheduled;

        public void Report(T value)
        {
            lock (_gate)
            {
                _latest = value;
                if (_scheduled) return;
                _scheduled = true;
            }
            _ = Task.Delay(intervalMs).ContinueWith(_ => Dispatcher.UIThread.Post(Flush), TaskScheduler.Default);
        }

        private void Flush()
        {
            T latest;
            lock (_gate)
            {
                latest = _latest!;
                _scheduled = false;
            }
            show(latest);
        }
    }

    private void Start(string program, string argument)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program) { ArgumentList = { argument } });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            StatusMessage = $"열지 못했습니다: {ex.Message}";
        }
    }
}
