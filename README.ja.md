[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

> この文書は韓国語 README の翻訳です。

# Interop Tool App (`interop-tool-app`)

**32ビット（x86）IL2CPP ゲーム**で、MelonLoader がアセンブリの生成中に止まる問題を見つけて直す、オフラインの Avalonia デスクトップツールです。（`bcl tool app`、`harmony-tool-app` の姉妹ツール）Rust 版は [`interop-tool-app-rs`](https://github.com/magjangin/interop-tool-app-rs) です。

`MelonLoader\Latest.log` に次のエラーがあれば、このツールで直せる問題です。

```text
[Il2CppAssemblyGenerator] Error Generating Interop Assemblies!
System.OverflowException: Arithmetic operation resulted in an overflow.
   at Il2CppInterop.Common.XrefScans.XrefScanUtilFinder.FindByteWriteTargetRightAfterCallTo(...)
```

## 主な機能

- **ライブラリの検査:** すべての Steam ライブラリから32ビット IL2CPP ゲームを探し、パッチの有無、生成結果、ログのエラーを表示します。ゲームフォルダーを1つだけ指定することもできます。
- **パッチ:** ゲームごとに、またはまとめてパッチします。変更するファイルは `MelonLoader\net*\Il2CppInterop.Common.dll` だけです。
- **元に戻す:** 原本を `.orig` として残し、ボタンひとつで復元します。MelonLoader の更新でバージョンが変わったバックアップは使いません。

パッチ後にゲームを一度起動すると、アセンブリが生成されます。MelonLoader を再インストールまたは更新するとパッチは消えるので、もう一度検査してください。画面の表示は韓国語です。

## ビルドと実行

```powershell
dotnet build "InteropToolApp.sln" -c Release
dotnet test "InteropToolApp.Tests\InteropToolApp.Tests.csproj" -c Release --no-build
dotnet run --project "InteropToolApp.csproj" -c Release
```
