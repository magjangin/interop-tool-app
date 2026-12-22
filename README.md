[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

# Interop Tool App (`interop-tool-app`)

**32비트(x86) IL2CPP 게임**에서 MelonLoader가 어셈블리를 만들다 멈추는 문제를 찾아 고치는 오프라인 Avalonia 데스크톱 도구입니다. (`bcl tool app`, `harmony-tool-app`의 자매 도구) Rust판은 [`interop-tool-app-rs`](https://github.com/magjangin/interop-tool-app-rs)입니다.

`MelonLoader\Latest.log`에 이런 오류가 있으면 이 도구가 고치는 문제입니다.

```text
[Il2CppAssemblyGenerator] Error Generating Interop Assemblies!
System.OverflowException: Arithmetic operation resulted in an overflow.
   at Il2CppInterop.Common.XrefScans.XrefScanUtilFinder.FindByteWriteTargetRightAfterCallTo(...)
```

## 주요 기능

- **라이브러리 검사:** 모든 Steam 라이브러리에서 32비트 IL2CPP 게임을 찾고 패치 여부, 생성 결과, 로그 오류를 보여 줍니다. 게임 폴더 하나만 넣어도 됩니다.
- **패치:** 게임별로, 또는 한 번에 모두 패치합니다. 바꾸는 파일은 `MelonLoader\net*\Il2CppInterop.Common.dll` 하나입니다.
- **되돌리기:** 원본을 `.orig`로 남기고 버튼 하나로 복원합니다. MelonLoader를 업데이트해 버전이 달라진 백업은 쓰지 않습니다.

패치한 뒤 게임을 한 번 실행하면 어셈블리가 만들어집니다. MelonLoader를 다시 설치하거나 업데이트하면 패치가 사라지므로 다시 검사하세요.

## 빌드 및 실행

```powershell
dotnet build "InteropToolApp.sln" -c Release
dotnet test "InteropToolApp.Tests\InteropToolApp.Tests.csproj" -c Release --no-build
dotnet run --project "InteropToolApp.csproj" -c Release
```
