using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using InteropToolApp.Models;
using Microsoft.Win32;

namespace InteropToolApp.Services;

public sealed partial class GameScanner(XrefOverflowPatcher patcher)
{
    private const string InteropDll = "Il2CppInterop.Common.dll";

    /// <summary>IL2CPP 게임이 아니면 null.</summary>
    public InteropGameReport? ScanGame(string gameDir)
    {
        gameDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDir));
        string gameAssembly = Path.Combine(gameDir, "GameAssembly.dll");
        if (!File.Exists(gameAssembly) || ReadMachine(gameAssembly) is not { } machine)
            return null;

        string name = Path.GetFileName(gameDir);
        bool is32Bit = machine == Machine.I386;
        string melonDir = Path.Combine(gameDir, "MelonLoader");
        string? dllPath = FindInteropDll(melonDir);
        if (dllPath is null)
            return new InteropGameReport(name, gameDir, is32Bit, null, null, null, null, false, GenerationLog.None, false, false);

        string logPath = LogPathOf(gameDir);
        return new InteropGameReport(
            name,
            gameDir,
            is32Bit,
            dllPath,
            is32Bit ? patcher.Analyze(File.ReadAllBytes(dllPath)) : null,
            ReadVersion(Path.Combine(Path.GetDirectoryName(dllPath)!, "MelonLoader.dll")),
            ReadVersion(dllPath),
            File.Exists(Path.Combine(melonDir, "Il2CppAssemblies", "Assembly-CSharp.dll")),
            is32Bit ? ReadGenerationLog(logPath) : GenerationLog.None,
            File.Exists(logPath) && File.GetLastWriteTimeUtc(logPath) > File.GetLastWriteTimeUtc(dllPath),
            File.Exists(XrefOverflowPatcher.BackupPathOf(dllPath)));
    }

    public Task<IReadOnlyList<InteropGameReport>> ScanAsync(
        IReadOnlyList<string> gameDirs,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken ct = default) => Task.Run<IReadOnlyList<InteropGameReport>>(() =>
    {
        var reports = new InteropGameReport?[gameDirs.Count];
        int done = 0;
        var gate = new object();

        // 대부분 디스크를 기다리는 작업이라 함께 읽되, 하드디스크가 버티도록 6개까지만 돌린다.
        var parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6),
            CancellationToken = ct
        };
        try
        {
            Parallel.For(0, gameDirs.Count, parallel, ScanOne);
        }
        catch (AggregateException ex)
        {
            // 부르는 쪽은 원래 예외 종류로 안내 문구를 고른다.
            ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
        }

        return reports.OfType<InteropGameReport>().OrderBy(r => r.Status).ThenBy(r => r.GameName, StringComparer.CurrentCultureIgnoreCase).ToList();

        void ScanOne(int i)
        {
            try
            {
                reports[i] = ScanGame(gameDirs[i]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
            {
                // 깨지거나 잠긴 게임 하나 때문에 전체 검사를 멈추지 않는다.
                Trace.WriteLine($"{gameDirs[i]}: {ex.Message}");
            }

            // 세는 것과 알리는 것을 묶어야 진행률이 뒤로 가지 않는다.
            lock (gate)
            {
                done++;
                if (done % 20 == 0 || done == gameDirs.Count) progress?.Report((done, gameDirs.Count));
            }
        }
    }, ct);

    /// <summary>비어 있으면 모든 Steam 라이브러리. 게임 폴더, common, steamapps, Steam 폴더를 모두 받는다.</summary>
    public static IReadOnlyList<string> ResolveGameDirs(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return DiscoverSteamLibraries()
                .Select(library => Path.Combine(library, "steamapps", "common"))
                .Where(Directory.Exists)
                .SelectMany(Directory.GetDirectories)
                .ToList();

        string? root = TryNormalizePath(input.Trim().Trim('"'));
        if (root is null || !Directory.Exists(root)) return [];
        if (File.Exists(Path.Combine(root, "GameAssembly.dll"))) return [root];

        foreach (string relative in new[] { @"steamapps\common", "common" })
        {
            string common = Path.Combine(root, relative);
            if (Directory.Exists(common)) return Directory.GetDirectories(common);
        }

        return Directory.GetDirectories(root);
    }

    public static IReadOnlyList<string> ParseLibraryFolders(string vdf) =>
        LibraryPathRegex().Matches(vdf).Select(m => m.Groups["path"].Value.Replace(@"\\", @"\")).ToList();

    public static string LogPathOf(string gameDir) => Path.Combine(gameDir, "MelonLoader", "Latest.log");

    public static GenerationLog ReadGenerationLog(string logPath)
    {
        if (!File.Exists(logPath)) return GenerationLog.None;

        // 게임이 실행 중이면 로그가 열려 있으므로 공유 모드로 읽는다.
        using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        bool failed = false, overflow = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.Contains("Assembly Generation Successful!") || line.Contains("No Generation Needed"))
                return GenerationLog.Success;
            if (line.Contains("Error Generating Interop Assemblies!")) failed = true;
            else if (failed && line.Contains("OverflowException")) overflow = true;
            else if (overflow && line.Contains("XrefScanUtilFinder")) return GenerationLog.Overflow;
            else if (line.Contains("Loading Mods...")) break; // 생성 단계가 끝났다
        }

        return failed ? GenerationLog.OtherError : GenerationLog.None;
    }

    private static string? FindInteropDll(string melonDir) =>
        !Directory.Exists(melonDir)
            ? null
            : Directory.GetDirectories(melonDir, "net*")
                .Select(dir => Path.Combine(dir, InteropDll))
                .FirstOrDefault(File.Exists);

    private static Machine? ReadMachine(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return new PEHeaders(stream).CoffHeader.Machine;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static string? ReadVersion(string path) =>
        File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0] : null;

    private static IReadOnlyList<string> DiscoverSteamLibraries()
    {
        if (!OperatingSystem.IsWindows()) return [];
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return [];

        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var libraries = File.Exists(vdf) ? ParseLibraryFolders(File.ReadAllText(vdf)) : [];
        return libraries.Append(steam)
            .Select(TryNormalizePath)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string full;
        try
        {
            full = Path.GetFullPath(path.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (OperatingSystem.IsWindows() && (full.StartsWith(@"\\.\", StringComparison.Ordinal) || ContainsReservedDeviceName(full)))
            return null;

        return Path.TrimEndingDirectorySeparator(full);
    }

    private static bool ContainsReservedDeviceName(string fullPath)
    {
        string? root = Path.GetPathRoot(fullPath);
        string rest = root is { Length: > 0 } ? fullPath[root.Length..] : fullPath;
        foreach (string segment in rest.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = segment.TrimEnd(' ', '.');
            int cut = trimmed.IndexOfAny(['.', ':']);
            string stem = cut >= 0 ? trimmed[..cut] : trimmed;
            if (IsReservedDeviceName(stem)) return true;
        }

        return false;
    }

    private static bool IsReservedDeviceName(string name)
    {
        if (name.Length is < 3 or > 7) return false;
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
            return true;

        return name.Length == 4
               && name[3] is >= '1' and <= '9'
               && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("\"path\"\\s+\"(?<path>[^\"]+)\"", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LibraryPathRegex();
}
