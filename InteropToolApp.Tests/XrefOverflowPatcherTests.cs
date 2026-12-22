using System.Reflection;
using InteropToolApp.Models;
using InteropToolApp.Services;

namespace InteropToolApp.Tests;

public sealed class XrefOverflowPatcherTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly XrefOverflowPatcher _patcher = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Patch_ReplacesEveryConversion_AndKeepsLength()
    {
        byte[] original = InteropDllFixture.Create();

        byte[] patched = _patcher.Patch(original);

        Assert.Equal(DllState.Vulnerable, _patcher.Analyze(original));
        Assert.Equal(DllState.Patched, _patcher.Analyze(patched));
        Assert.Equal(original.Length, patched.Length);
        // 21곳 × 5바이트를 넘게 건드리면 엉뚱한 곳까지 바꾼 것이다.
        Assert.InRange(original.Zip(patched).Count(p => p.First != p.Second), 21, 21 * 5);
    }

    [Theory]
    [InlineData("Small", 1234L)]
    [InlineData("Large", -5L)]
    public void PatchedCode_StillRuns_WithSameResult(string method, long value)
    {
        var assembly = Assembly.Load(_patcher.Patch(InteropDllFixture.Create()));

        var result = assembly.GetType(InteropDllFixture.TypeName)!.GetMethod(method)!.Invoke(null, [value]);

        Assert.Equal(new IntPtr(value), result);
    }

    [Fact]
    public void Analyze_IgnoresDllWithoutTheProblem()
    {
        Assert.Equal(DllState.NotApplicable, _patcher.Analyze(InteropDllFixture.Create(withConversions: false)));
        Assert.Equal(DllState.NotApplicable, _patcher.Analyze(InteropDllFixture.Create(typeName: "Other.Finder")));
    }

    [Fact]
    public void ApplyThenRollback_RestoresOriginalBytes_EvenWhenReadOnly()
    {
        byte[] original = InteropDllFixture.Create();
        string dll = _dir.Write("a.dll", original);
        File.SetAttributes(dll, FileAttributes.ReadOnly);

        Assert.True(_patcher.Apply(dll).Success);
        Assert.Equal(DllState.Patched, _patcher.Analyze(File.ReadAllBytes(dll)));
        Assert.Equal(original, File.ReadAllBytes(XrefOverflowPatcher.BackupPathOf(dll)));

        Assert.True(_patcher.Rollback(dll).Success);
        Assert.Equal(original, File.ReadAllBytes(dll));
        Assert.Equal(["a.dll"], Directory.GetFiles(_dir.Root).Select(Path.GetFileName));
    }

    [Fact]
    public void ApplyTwice_KeepsOriginalBackup()
    {
        byte[] original = InteropDllFixture.Create();
        string dll = _dir.Write("a.dll", original);

        _patcher.Apply(dll);
        Assert.True(_patcher.Apply(dll).Success);

        Assert.Equal(original, File.ReadAllBytes(XrefOverflowPatcher.BackupPathOf(dll)));
    }

    [Fact]
    public void Apply_AfterLoaderUpdate_ReplacesStaleBackup()
    {
        string dll = _dir.Write("a.dll", InteropDllFixture.Create(version: 1));
        _patcher.Apply(dll);
        byte[] updated = InteropDllFixture.Create(version: 2);
        File.WriteAllBytes(dll, updated);

        _patcher.Apply(dll);

        Assert.Equal(updated, File.ReadAllBytes(XrefOverflowPatcher.BackupPathOf(dll)));
    }

    [Fact]
    public void Rollback_RefusesBackupOfAnotherVersion()
    {
        byte[] current = _patcher.Patch(InteropDllFixture.Create(version: 2));
        string dll = _dir.Write("a.dll", current);
        _dir.Write("a.dll.orig", InteropDllFixture.Create(version: 1));

        Assert.False(_patcher.Rollback(dll).Success);
        Assert.Equal(current, File.ReadAllBytes(dll));
    }

    [Fact]
    public void Apply_WhenGameHoldsTheDll_LeavesItUntouched()
    {
        byte[] original = InteropDllFixture.Create();
        string dll = _dir.Write("a.dll", original);

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => _patcher.Apply(dll));

        Assert.Equal(original, File.ReadAllBytes(dll));
        Assert.Empty(Directory.GetFiles(_dir.Root, "*.tmp"));
    }
}
