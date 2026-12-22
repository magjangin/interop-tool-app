[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

> This is a translation of the Korean README.

# Interop Tool App (`interop-tool-app`)

An offline Avalonia desktop tool that finds and fixes **32-bit (x86) IL2CPP games** where MelonLoader fails while generating its assemblies. (A sister tool of `bcl tool app` and `harmony-tool-app`) The Rust port is [`interop-tool-app-rs`](https://github.com/magjangin/interop-tool-app-rs).

If `MelonLoader\Latest.log` contains the error below, this is the problem the tool fixes.

```text
[Il2CppAssemblyGenerator] Error Generating Interop Assemblies!
System.OverflowException: Arithmetic operation resulted in an overflow.
   at Il2CppInterop.Common.XrefScans.XrefScanUtilFinder.FindByteWriteTargetRightAfterCallTo(...)
```

## Key features

- **Library scan:** finds 32-bit IL2CPP games in every Steam library and shows whether each is patched, whether its assemblies were generated, and any error in the log. You can also enter a single game folder.
- **Patch:** patches one game or all of them at once. The only file changed is `MelonLoader\net*\Il2CppInterop.Common.dll`.
- **Rollback:** keeps the original as `.orig` and restores it with one button. It refuses a backup whose version no longer matches after a MelonLoader update.

Run the game once after patching to generate the assemblies. Reinstalling or updating MelonLoader removes the patch, so scan again afterwards. The app's interface is in Korean.

## Build and run

```powershell
dotnet build "InteropToolApp.sln" -c Release
dotnet test "InteropToolApp.Tests\InteropToolApp.Tests.csproj" -c Release --no-build
dotnet run --project "InteropToolApp.csproj" -c Release
```
