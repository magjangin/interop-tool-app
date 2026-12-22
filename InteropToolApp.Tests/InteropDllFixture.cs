using Mono.Cecil;
using Mono.Cecil.Cil;

namespace InteropToolApp.Tests;

/// <summary>실제 DLL과 같은 형식 이름·변환 호출을 가진 작은 어셈블리를 만든다.</summary>
internal static class InteropDllFixture
{
    public const string TypeName = "Il2CppInterop.Common.XrefScans.XrefScanUtilFinder";

    public static byte[] Create(bool withConversions = true, string typeName = TypeName, int version = 1)
    {
        var name = new AssemblyNameDefinition("Il2CppInterop.Common", new Version(1, 0, version));
        using var assembly = AssemblyDefinition.CreateAssembly(name, "Il2CppInterop.Common", ModuleKind.Dll);
        var module = assembly.MainModule;
        int dot = typeName.LastIndexOf('.');
        var type = new TypeDefinition(typeName[..dot], typeName[(dot + 1)..],
            TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object);
        module.Types.Add(type);

        var conversion = module.ImportReference(typeof(IntPtr).GetMethod("op_Explicit", [typeof(long)]));
        AddMethod("Small", 1);
        AddMethod("Large", 20);

        using var stream = new MemoryStream();
        assembly.Write(stream);
        return stream.ToArray();

        void AddMethod(string methodName, int count)
        {
            var method = new MethodDefinition(methodName, MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.IntPtr);
            method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int64));
            type.Methods.Add(method);
            var il = method.Body.GetILProcessor();
            for (int i = 0; i < count; i++)
            {
                if (i > 0) il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldarg_0);
                if (withConversions) il.Emit(OpCodes.Call, conversion);
                else il.Emit(OpCodes.Conv_I);
            }

            il.Emit(OpCodes.Ret);
        }
    }
}
