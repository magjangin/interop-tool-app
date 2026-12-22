namespace InteropToolApp.Models;

/// <summary>Il2CppInterop.Common.dll 안의 32비트 오버플로 지점 상태.</summary>
public enum DllState
{
    /// <summary>범위 검사가 있는 변환이 남아 있어 32비트에서 멈출 수 있다.</summary>
    Vulnerable,
    Patched,
    /// <summary>고칠 곳이 없다(상류가 고쳤거나 구조가 달라짐).</summary>
    NotApplicable
}

public enum GenerationLog
{
    None,
    Success,
    /// <summary>이 도구가 고치는 오버플로로 실패.</summary>
    Overflow,
    OtherError
}

public enum GameStatus
{
    OverflowConfirmed,
    PatchedButFailed,
    NeedsPatch,
    PatchedPending,
    PatchedReady,
    OtherError,
    NotApplicable,
    NoLoader,
    NotAffected
}

public sealed record InteropGameReport(
    string GameName,
    string GameDir,
    bool Is32Bit,
    string? DllPath,
    DllState? Dll,
    string? LoaderVersion,
    string? InteropVersion,
    bool HasAssemblies,
    GenerationLog Log,
    bool LogIsNewerThanDll,
    bool HasBackup)
{
    public GameStatus Status
    {
        get
        {
            if (!Is32Bit) return GameStatus.NotAffected;
            if (Dll is null) return GameStatus.NoLoader;
            if (Dll == DllState.Vulnerable)
                return Log == GenerationLog.Overflow ? GameStatus.OverflowConfirmed : GameStatus.NeedsPatch;

            // 패치 전에 남은 로그의 오류로 "여전히 실패"라고 하지 않는다.
            bool failed = LogIsNewerThanDll && Log is GenerationLog.Overflow or GenerationLog.OtherError;
            if (Dll == DllState.NotApplicable) return failed ? GameStatus.OtherError : GameStatus.NotApplicable;
            if (failed) return GameStatus.PatchedButFailed;
            return HasAssemblies ? GameStatus.PatchedReady : GameStatus.PatchedPending;
        }
    }

    public bool CanPatch => Is32Bit && Dll == DllState.Vulnerable;
    public bool CanRollback => Dll == DllState.Patched && HasBackup;

    public string ArchText => Is32Bit ? "32비트" : "64비트";
    public string LoaderText => DllPath is null ? "MelonLoader 없음" : $"ML {LoaderVersion ?? "?"} · Interop {InteropVersion ?? "?"}";

    public string StatusText => Status switch
    {
        GameStatus.OverflowConfirmed => "오버플로 오류 확인 (패치 필요)",
        GameStatus.PatchedButFailed => "패치 후에도 생성 실패",
        GameStatus.NeedsPatch => "미패치 (패치 권장)",
        GameStatus.PatchedPending => "패치 완료 · 게임 1회 실행 필요",
        GameStatus.PatchedReady => "패치 완료 · 어셈블리 생성됨",
        GameStatus.OtherError => "다른 원인의 생성 오류",
        GameStatus.NotApplicable => "고칠 곳 없음",
        GameStatus.NoLoader => "MelonLoader 미설치",
        _ => "해당 없음 (64비트)"
    };

    public string StatusColor => Status switch
    {
        GameStatus.OverflowConfirmed or GameStatus.PatchedButFailed or GameStatus.OtherError => "#FF7B72",
        GameStatus.NeedsPatch => "#E3B341",
        GameStatus.PatchedPending => "#79C0FF",
        GameStatus.PatchedReady => "#7EE787",
        _ => "#8B949E"
    };

    public string Explanation => Status switch
    {
        GameStatus.OverflowConfirmed =>
            "최근 로그에 Il2CppInterop의 오버플로 오류가 있습니다. 패치한 뒤 게임을 한 번 실행하면 어셈블리를 다시 만듭니다.",
        GameStatus.PatchedButFailed =>
            "패치는 들어갔지만 그 뒤 실행에서도 생성에 실패했습니다. 다른 원인이니 로그를 확인하세요.",
        GameStatus.NeedsPatch =>
            "32비트 게임이라 어셈블리를 만들 때 오버플로로 멈출 수 있습니다. 미리 패치해 두면 됩니다.",
        GameStatus.PatchedPending =>
            "게임을 한 번 실행하면 MelonLoader가 Il2CppAssemblies를 만듭니다. 첫 실행은 수십 초 걸릴 수 있습니다.",
        GameStatus.PatchedReady => "정상입니다. 모드를 넣어 쓸 수 있습니다.",
        GameStatus.OtherError => "이 도구가 고치는 오버플로가 아닌 다른 오류입니다. 로그를 확인하세요.",
        GameStatus.NotApplicable => "이 버전의 Il2CppInterop에는 문제의 코드가 없습니다.",
        GameStatus.NoLoader => "MelonLoader를 설치한 뒤 다시 검사하세요.",
        _ => "이 오류는 32비트 게임에서만 납니다."
    };
}

public sealed record PatchResult(bool Success, string Message);
