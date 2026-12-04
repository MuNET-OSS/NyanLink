using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class NormalizeFixture
{
    private static int Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using (var source = AssemblyDefinition.ReadAssembly(args[0], parameters))
        {
            source.MainModule.Attributes |= ModuleAttributes.ILOnly;
            source.Write(args[1]);
            using (var normalized = AssemblyDefinition.ReadAssembly(args[1], parameters))
            {
                var methods = AllTypes(normalized.MainModule.Types).SelectMany(type => type.Methods)
                    .ToDictionary(method => method.FullName);
                int count = 0;
                foreach (var method in AllTypes(source.MainModule.Types).SelectMany(type => type.Methods))
                {
                    MethodDefinition copy = methods[method.FullName];
                    if (!method.HasBody)
                    {
                        if (copy.HasBody) throw new Exception("Unexpected body " + method.FullName);
                        continue;
                    }
                    if (Signature(method) != Signature(copy))
                        throw new Exception("Method IL changed " + method.FullName);
                    count++;
                }
                System.Console.WriteLine("Normalized test-only assembly; identical IL semantics for " + count + " method bodies.");
            }
        }
        return 0;
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> roots)
    {
        foreach (var type in roots)
        {
            yield return type;
            foreach (var nested in AllTypes(type.NestedTypes)) yield return nested;
        }
    }

    private static string Signature(MethodDefinition method)
    {
        string locals = string.Join("|", method.Body.Variables.Select(variable => variable.VariableType.FullName));
        string instructions = string.Join("\n", method.Body.Instructions.Select(instruction =>
            instruction.OpCode.Name + " " + Operand(instruction.Operand)));
        string handlers = string.Join("\n", method.Body.ExceptionHandlers.Select(handler =>
            handler.HandlerType + " " + Operand(handler.TryStart) + " " + Operand(handler.TryEnd) + " " +
            Operand(handler.HandlerStart) + " " + Operand(handler.HandlerEnd) + " " +
            Operand(handler.FilterStart) + " " + Operand(handler.CatchType)));
        return method.Body.InitLocals + "\n" + locals + "\n" + instructions + "\n" + handlers;
    }

    private static string Operand(object value)
    {
        if (value == null) return "null";
        var targets = value as Instruction[];
        if (targets != null) return string.Join(",", targets.Select(target => target.Offset));
        var instruction = value as Instruction;
        if (instruction != null) return "label:" + instruction.Offset;
        var local = value as VariableDefinition;
        if (local != null) return "local:" + local.Index;
        var parameter = value as ParameterDefinition;
        if (parameter != null) return "arg:" + parameter.Index;
        var reference = value as MemberReference;
        if (reference != null) return reference.FullName;
        return value.ToString();
    }
}
