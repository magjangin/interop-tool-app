# interop-tool-app — 작업자 진입점 (AGENTS.md)

> 최종 갱신: 2026-12-26 (v1.0.0). 32비트 IL2CPP 게임에서 MelonLoader의 어셈블리 생성이 `OverflowException`으로 멈추는 문제를 탐지·패치·롤백하는 오프라인 Avalonia 앱 (`bcl tool app` · `harmony-tool-app` 자매 도구).
> Rust 이식판은 [`interop-tool-app-rs`](https://github.com/magjangin/interop-tool-app-rs)(로컬 `H:\source\repos\interop-tool-app-rs`)다. 패치 바이트·백업 이름·롤백 조건·상태 판정은 두 판이 같아야 하므로 한쪽을 고치면 다른 쪽도 고친다.
> **환경·상태:** .NET `net8.0` · Avalonia `12.2.2` · `CommunityToolkit.Mvvm 8.4.2` · `Mono.Cecil 0.11.6` · 테스트 29개 통과(경고 0개) · GUI 실기 확인(검사·일괄 패치·롤백·재패치).

## 원인과 패치 (Rationale)

- Il2CppInterop의 `XrefScanUtilFinder.FindByteWriteTargetRightAfterCallTo`는 metadata init 호출 뒤 첫 바이트 쓰기의 주소를 `(IntPtr)(long)`으로 바꾼다. x86에서는 `mov byte ptr [ebp-N]`의 음수 변위가 `0xFFFFFFxx`로 읽히고, 32비트 `IntPtr(long)` 변환은 범위 검사를 하므로 예외가 난다.
- **값이 틀려도 되는 이유:** 짝이 되는 `FindLastRcxReadAddressBeforeCallTo`가 x86에서는 늘 0을 돌려주고, 호출 쪽은 둘 중 하나라도 0이면 (0, 0)을 쓴다. 그래서 예외만 없애면 결과는 정상이다.
- **패치:** `XrefScanUtilFinder` 안의 `call IntPtr::op_Explicit(int64)`(5바이트)를 `conv.i` + `nop`×4로 제자리 치환한다. 0.7.3에서는 4곳이다. 64비트 동작은 같다.
- **업그레이드로 안 풀림(소스 확인, 실행은 안 함):** MelonLoader 0.7.4·0.7.5는 Il2CppInterop 1.6.0 계열이고, 2026-12-22 상류 master에 같은 코드가 있다. 상류가 고치면 이 도구는 "고칠 곳 없음"으로 표시한다.

## 핵심 불변 규칙

1. **오프셋을 고정하지 않는다.** 매번 Cecil로 IL을 읽어 자리를 찾는다. 파일은 Cecil로 다시 쓰지 않고 바이트만 바꾼다(다른 부분이 달라지지 않게).
2. **패치된 파일을 백업하지 않는다.** 이미 패치됐으면 아무것도 쓰지 않는다. 미패치 DLL을 패치할 때는 그 파일이 진짜 원본이므로 옛 `.orig`를 덮어쓴다(MelonLoader 업데이트 뒤).
3. **롤백은 `.orig`를 패치한 결과가 지금 DLL과 같을 때만** 한다. 다른 버전 백업으로 되돌리면 로더가 깨진다.
4. **패치 전 로그의 오류를 새 실패로 보이지 않는다.** 로그가 DLL보다 새것일 때만 "패치 후에도 생성 실패"로 본다.
5. 64비트 게임은 DLL을 분석하지도 고치지도 않는다.

## 구조

- [Services/XrefOverflowPatcher.cs](Services/XrefOverflowPatcher.cs): 분석·패치·롤백. 임시 파일에 쓴 뒤 바꿔치기한다.
- [Services/GameScanner.cs](Services/GameScanner.cs): Steam 라이브러리 탐색(레지스트리 + `libraryfolders.vdf`), 비트 수 판별, 로그 판정.
- [Models/InteropModels.cs](Models/InteropModels.cs): `InteropGameReport.Status`가 모든 상태 판정의 한 곳이다.
- [ViewModels/MainWindowViewModel.cs](ViewModels/MainWindowViewModel.cs) · [Views/MainWindow.axaml](Views/MainWindow.axaml): 목록 + 선택 상세 한 화면. 창이 열리면 바로 검사한다.

## 실측 (2026-12-22, `H:\steam`)

- IL2CPP 194개 중 32비트 11개, 모두 MelonLoader 0.7.3(Il2CppInterop 1.5.1-ci.845). 11개 모두 패치했다.
- **실기 확인 2개:** Cursed to Golf(AppID 1726120, build 15259747, Unity 2022.3.10f1)는 패치 전 실패 → 패치 후 생성 성공·타이틀 화면 진입. Braveland Wizard(AppID 333880, build 11372573, Unity 2020.3.30f1)는 패치 후 생성 성공·메인 메뉴 진입. 게임 버전은 고정하지 않았다.
- 나머지 9개(Duncrush, Foretales, Gestalt, I will purify you, Kemono_Teatime, Paper Trail, Private Ward, Soul Demon Hunters, XALADIA)는 패치만 하고 실행하지 않았다.
- 모드를 실제로 넣은 시험은 하지 않았다. 로그의 `Class::Init signatures have been exhausted, using a substitute!`는 Cursed to Golf에서 나온 경고로, 실행에는 지장이 없었다.
- 첫 검사는 디스크 캐시가 비어 있으면 10초 남짓, 그다음부터는 1초 안쪽이다.

## 헷갈리기 쉬운 것 (Dead Ends)

- Cursed to Golf의 `TMP_SubMeshUI.OnDisable` `NullReferenceException`은 MelonLoader를 꺼도 나온다. 패치와 무관하다.
- **Braveland Wizard의 검은 화면은 고장이 아니다.** 이 게임은 포커스가 없으면 멈추는데, MelonLoader 콘솔 등 다른 창이 앞에 있으면 첫 화면 전에 멈춘다. 게임 창을 누르면 몇 초 안에 메뉴가 뜬다. 자동 확인 때는 `UnityWndClass` 창 핸들을 직접 잡아야 한다(exe 이름으로 찾으면 콘솔 창이 찍힌다).
- BepInEx도 Il2CppInterop을 쓰지만 폴더와 로그가 달라 다루지 않는다.

## 빌드 · 테스트 · 실행

```powershell
dotnet build "InteropToolApp.sln" -c Release
dotnet test "InteropToolApp.Tests\InteropToolApp.Tests.csproj" -c Release --no-build
dotnet run --project "InteropToolApp.csproj" -c Release
```

- 실행 파일: `bin\Release\net8.0\InteropToolApp.exe`
- 패치 대상 경로: `<게임>\MelonLoader\net*\Il2CppInterop.Common.dll`

## Git 원격

- 원격은 `origin`(GitHub 공개 레포, `main`의 기본 푸시 대상)과 `local`(`H:/local-repos/interop-tool-app.git` 백업)이다. 커밋한 뒤 둘 다 푸시한다: `git push` 와 `git push local main`.

## 화면 모양 (2026-12-23)

- 게임 목록이 비었을 때 찾는 중인지, 보여 줄 것이 없는지, 무엇을 누르면 되는지 목록 자리에 적는다.
- `Styles/Hwa.axaml`은 도구 31곳이 함께 쓰는 공통 모양이다(버튼·탭 크기, 카드, 순서 번호, 빈 목록 안내). **이 저장소에서만 고치지 말 것.** 이 도구에만 필요한 모양은 `App.axaml`이나 화면 파일에 둔다. 강조색과 바탕색은 `App.axaml`의 `FluentTheme.Palettes`에 있다.
- 빈 목록에는 다음에 할 일을 적는다(`StackPanel Classes="empty"`). 목록 항목 수 바인딩은 `IsVisible="{Binding !#목록이름.ItemCount}"`.
- 화면 확인은 Avalonia.Headless로 실제 앱을 창 없이 띄워 그림으로 뽑아서 했다(어두운 테마). 마우스로 직접 눌러 보는 실기는 하지 않았다.

## 성능 (2026-12-30)

- `GameScanner.ScanAsync`는 게임을 최대 6개씩 함께 검사한다. `interop-tool-app-rs`는 원래 병렬이다. 패치·롤백·상태 판정은 바꾸지 않았다.
- 일괄 패치 중에는 「처리 중 i/n」을 보여 준다. DLL을 바꾸는 일이라 한 개씩 차례로 한다.
- 확인한 것은 빌드와 단위 테스트까지다. 실제 창에서 눌러 보지는 않았다.
- **2026-12-31:** `Games` 목록 갱신을 단건 `.Add()` 대신 일괄 할당(`new ObservableCollection<InteropGameReport>`)으로 바꿨고, `ScanAsync`/`ModifyAsync` 진행률 보고를 50ms 마지막 값만 반영하는 `LatestProgress<T>`로 스로틀링했다(Release 빌드 경고 0, 테스트 29/29 통과).
