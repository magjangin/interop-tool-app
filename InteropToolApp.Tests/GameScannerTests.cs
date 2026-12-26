using InteropToolApp.Models;
using InteropToolApp.Services;

namespace InteropToolApp.Tests;

public sealed class GameScannerTests : IDisposable
{
    private const string OverflowLog = """
        [22:16:54.341] [ERROR] [Il2CppAssemblyGenerator] Error Generating Interop Assemblies!
        System.AggregateException: One or more errors occurred. (Arithmetic operation resulted in an overflow.)
         ---> System.OverflowException: Arithmetic operation resulted in an overflow.
           at Il2CppInterop.Common.XrefScans.XrefScanUtilFinder.FindByteWriteTargetRightAfterCallTo(IntPtr codeStart, IntPtr callTarget)
        """;

    private const string OtherErrorLog = """
        [ERROR] [Il2CppAssemblyGenerator] Error Generating Interop Assemblies!
        System.IO.IOException: disk full
        [22:22:11.987] Loading Mods...
        """;

    private readonly TempDir _dir = new();
    private readonly XrefOverflowPatcher _patcher = new();
    private readonly GameScanner _scanner;

    public GameScannerTests() => _scanner = new GameScanner(_patcher);

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void ScanGame_IgnoresFoldersThatAreNotIl2Cpp()
    {
        _dir.Write(@"Mono\Game_Data\Managed\Assembly-CSharp.dll", "x");
        _dir.Write(@"Broken\GameAssembly.dll", "not a pe file");

        Assert.Null(_scanner.ScanGame(Path.Combine(_dir.Root, "Mono")));
        Assert.Null(_scanner.ScanGame(Path.Combine(_dir.Root, "Broken")));
    }

    [Fact]
    public void ScanGame_LeavesSixtyFourBitGamesAlone()
    {
        string game = MakeGame(x86: false);

        var report = _scanner.ScanGame(game)!;

        Assert.Equal(GameStatus.NotAffected, report.Status);
        Assert.False(report.CanPatch);
    }

    [Fact]
    public void ScanGame_WithoutLoader_CannotBePatched()
    {
        string game = MakeGame(x86: true, loader: false);

        var report = _scanner.ScanGame(game)!;

        Assert.Equal(GameStatus.NoLoader, report.Status);
        Assert.False(report.CanPatch);
    }

    [Fact]
    public void Status_FollowsPatchAndGenerationThroughTheWholeCycle()
    {
        string game = MakeGame(x86: true);
        Assert.Equal(GameStatus.NeedsPatch, _scanner.ScanGame(game)!.Status);

        string log = _dir.Write(@"Game\MelonLoader\Latest.log", OverflowLog);
        var broken = _scanner.ScanGame(game)!;
        Assert.Equal(GameStatus.OverflowConfirmed, broken.Status);

        // 패치 전에 남은 오류 로그는 새 실패가 아니다.
        _patcher.Apply(broken.DllPath!);
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(GameStatus.PatchedPending, _scanner.ScanGame(game)!.Status);

        // 패치 뒤에 새로 난 오류는 알려야 한다.
        _dir.Write(@"Game\MelonLoader\Latest.log", OtherErrorLog);
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(5));
        Assert.Equal(GameStatus.PatchedButFailed, _scanner.ScanGame(game)!.Status);

        _dir.Write(@"Game\MelonLoader\Latest.log", "[Il2CppAssemblyGenerator] Assembly Generation Successful!");
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(5));
        _dir.Write(@"Game\MelonLoader\Il2CppAssemblies\Assembly-CSharp.dll", "x");
        var ready = _scanner.ScanGame(game)!;
        Assert.Equal(GameStatus.PatchedReady, ready.Status);
        Assert.True(ready.CanRollback);
    }

    [Fact]
    public void ReadGenerationLog_WorksWhileGameIsWriting()
    {
        string log = _dir.Write("Latest.log", OverflowLog);
        using var held = new FileStream(log, FileMode.Open, FileAccess.Write, FileShare.Read);

        Assert.Equal(GenerationLog.Overflow, GameScanner.ReadGenerationLog(log));
    }

    [Fact]
    public async Task ScanAsync_SkipsBrokenGame_AndPutsProblemsFirst()
    {
        MakeGame(x86: false, name: "A64");
        MakeGame(x86: true, name: "Needs");
        MakeGame(x86: true, name: "Corrupt");
        _dir.Write(@"Corrupt\MelonLoader\net6\Il2CppInterop.Common.dll", "not a dll");

        var reports = await _scanner.ScanAsync(GameScanner.ResolveGameDirs(_dir.Root));

        Assert.Equal(["Needs", "A64"], reports.Select(r => r.GameName));
    }

    [Fact]
    public void ResolveGameDirs_AcceptsSteamCommonAndSingleGame()
    {
        string game = MakeGame(x86: true, name: @"Steam\steamapps\common\Game");
        string steam = Path.Combine(_dir.Root, "Steam");

        Assert.Equal([game], GameScanner.ResolveGameDirs(steam));
        Assert.Equal([game], GameScanner.ResolveGameDirs(Path.Combine(steam, "steamapps")));
        Assert.Equal([game], GameScanner.ResolveGameDirs(Path.Combine(steam, "steamapps", "common")));
        Assert.Equal([game], GameScanner.ResolveGameDirs($"\"{game}\""));
        Assert.Equal([game], GameScanner.ResolveGameDirs($"{game}{Path.DirectorySeparatorChar}"));
        Assert.Empty(GameScanner.ResolveGameDirs(Path.Combine(_dir.Root, "없는 폴더")));
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("CON")]
    [InlineData("PRN")]
    [InlineData("AUX")]
    [InlineData("NUL")]
    [InlineData("CONIN$")]
    [InlineData("CONOUT$")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    [InlineData(@"C:\Games\NUL.txt")]
    [InlineData(@"C:\Games\COM1.")]
    public void ResolveGameDirs_IgnoresEmptyQuotesAndReservedDeviceNames(string input)
    {
        Assert.Empty(GameScanner.ResolveGameDirs(input));
    }

    [Fact]
    public void ParseLibraryFolders_ReadsEscapedPaths()
    {
        const string vdf = """
            "libraryfolders" { "0" { "path"		"C:\\Program Files (x86)\\Steam" } "1" { "path"		"H:\\steam" } }
            """;

        Assert.Equal([@"C:\Program Files (x86)\Steam", @"H:\steam"], GameScanner.ParseLibraryFolders(vdf));
    }

    private string MakeGame(bool x86, bool loader = true, string name = "Game")
    {
        // 비트 수만 읽으므로 작은 관리 DLL의 COFF Machine 값만 바꿔 쓴다.
        byte[] pe = InteropDllFixture.Create();
        BitConverter.GetBytes((ushort)(x86 ? 0x14C : 0x8664)).CopyTo(pe, BitConverter.ToInt32(pe, 0x3C) + 4);
        _dir.Write(Path.Combine(name, "GameAssembly.dll"), pe);
        if (loader)
            _dir.Write(Path.Combine(name, @"MelonLoader\net6\Il2CppInterop.Common.dll"), InteropDllFixture.Create());
        return Path.Combine(_dir.Root, name);
    }
}
