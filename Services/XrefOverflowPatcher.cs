using System.Reflection.PortableExecutable;
using InteropToolApp.Models;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace InteropToolApp.Services;

/// <summary>
/// Il2CppInterop의 XrefScanUtilFinder는 <c>mov byte ptr [ebp-N]</c>의 음수 변위를 주소로 읽고
/// <c>(IntPtr)(long)</c>으로 바꾼다. 32비트에서는 이 변환이 범위 검사를 해 OverflowException이 난다.
/// 그 호출(5바이트)을 검사 없는 <c>conv.i</c> + <c>nop</c> 4개로 제자리 치환한다. 64비트 동작은 같다.
/// </summary>
public sealed class XrefOverflowPatcher
{
    public const string BackupSuffix = ".orig";

    private const string TargetType = "Il2CppInterop.Common.XrefScans.XrefScanUtilFinder";
    private const string CheckedConversion = "System.IntPtr System.IntPtr::op_Explicit(System.Int64)";
    private const byte CallOpcode = 0x28;
    private const int CallLength = 5;
    private static readonly byte[] UncheckedConversion = [0xD3, 0x00, 0x00, 0x00, 0x00];

    public static string BackupPathOf(string dllPath) => dllPath + BackupSuffix;

    public DllState Analyze(byte[] image)
    {
        var (vulnerable, patched) = FindSites(image);
        if (vulnerable.Count > 0) return DllState.Vulnerable;
        return patched > 0 ? DllState.Patched : DllState.NotApplicable;
    }

    /// <summary>패치한 새 배열을 돌려준다. 고칠 곳이 없으면 내용이 같은 사본이다.</summary>
    public byte[] Patch(byte[] image)
    {
        var result = (byte[])image.Clone();
        foreach (int offset in FindSites(image).Vulnerable)
            UncheckedConversion.CopyTo(result, offset);
        return result;
    }

    public PatchResult Apply(string dllPath)
    {
        byte[] original = File.ReadAllBytes(dllPath);
        switch (Analyze(original))
        {
            case DllState.Patched:
                // 다시 백업하면 패치된 파일이 원본 백업을 덮어쓴다.
                return new PatchResult(true, "이미 패치되어 있어 바꾸지 않았습니다.");
            case DllState.NotApplicable:
                return new PatchResult(false, "이 버전의 Il2CppInterop에는 고칠 곳이 없습니다.");
        }

        byte[] patched = Patch(original);
        if (Analyze(patched) != DllState.Patched)
            return new PatchResult(false, "패치 결과 검증에 실패해 파일을 바꾸지 않았습니다.");

        // 지금 파일이 진짜 원본이므로, MelonLoader 업데이트 전에 남은 옛 백업은 덮어쓴다.
        WriteAtomically(BackupPathOf(dllPath), original);
        WriteAtomically(dllPath, patched);
        return new PatchResult(true, $"패치했습니다. 원본은 {Path.GetFileName(BackupPathOf(dllPath))}에 있습니다.");
    }

    public PatchResult Rollback(string dllPath)
    {
        string backupPath = BackupPathOf(dllPath);
        if (!File.Exists(backupPath))
            return new PatchResult(false, "원본 백업이 없습니다.");

        byte[] backup = File.ReadAllBytes(backupPath);
        if (!Patch(backup).AsSpan().SequenceEqual(File.ReadAllBytes(dllPath)))
            return new PatchResult(false, "백업이 지금 DLL과 다른 버전이라 되돌리지 않았습니다.");

        WriteAtomically(dllPath, backup);
        File.Delete(backupPath);
        return new PatchResult(true, "원본으로 되돌렸습니다.");
    }

    private static (List<int> Vulnerable, int Patched) FindSites(byte[] image)
    {
        var vulnerable = new List<int>();
        int patched = 0;

        using var moduleStream = new MemoryStream(image, writable: false);
        using var module = ModuleDefinition.ReadModule(moduleStream);
        var type = module.GetType(TargetType);
        if (type is null) return (vulnerable, patched);

        using var peStream = new MemoryStream(image, writable: false);
        var headers = new PEHeaders(peStream);
        foreach (var method in type.Methods.Where(m => m.HasBody))
        {
            int code = CodeOffset(image, headers, method.RVA);
            foreach (var instruction in method.Body.Instructions)
            {
                int at = code + instruction.Offset;
                if (instruction.OpCode == OpCodes.Call
                    && instruction.Operand is MethodReference { FullName: CheckedConversion })
                {
                    if ((uint)at >= (uint)image.Length || image[at] != CallOpcode)
                        throw new BadImageFormatException($"0x{at:X} 위치가 call 명령이 아닙니다.");
                    vulnerable.Add(at);
                }
                else if (instruction.OpCode == OpCodes.Conv_I
                         && at >= 0
                         && image.Length - at >= CallLength
                         && image.AsSpan(at, CallLength).SequenceEqual(UncheckedConversion))
                {
                    patched++;
                }
            }
        }

        return (vulnerable, patched);
    }

    private static int CodeOffset(byte[] image, PEHeaders headers, int rva)
    {
        int index = headers.GetContainingSectionIndex(rva);
        if (index < 0) throw new BadImageFormatException($"RVA 0x{rva:X}가 속한 섹션이 없습니다.");

        var section = headers.SectionHeaders[index];
        int body = section.PointerToRawData + rva - section.VirtualAddress;
        if ((uint)body >= (uint)image.Length)
            throw new BadImageFormatException($"RVA 0x{rva:X} 본문 오프셋(0x{body:X})이 파일 범위를 벗어났습니다.");

        bool tinyHeader = (image[body] & 0x3) == 0x2;
        if (!tinyHeader && body + 1 >= image.Length)
            throw new BadImageFormatException($"RVA 0x{rva:X} 메서드 헤더가 잘렸습니다.");

        return body + (tinyHeader ? 1 : (image[body + 1] >> 4) * 4);
    }

    /// <summary>같은 폴더의 임시 파일에 다 쓴 뒤 바꿔치기해, 도중에 끊겨도 반쪽짜리 DLL이 남지 않게 한다.</summary>
    private static void WriteAtomically(string path, byte[] content)
    {
        string temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, content);
            if (File.Exists(path))
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}
