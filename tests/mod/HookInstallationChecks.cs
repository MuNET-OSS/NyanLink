using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mono.Cecil;

internal static class HookInstallationChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        System.Console.WriteLine("PASS " + message);
    }

    public static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            Assembly loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item => item.GetName().Name == name);
            if (loaded != null) return loaded;
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "refs", name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        try { Run(); System.Console.WriteLine("HOOK INSTALLATION CHECKS PASSED 6"); return 0; }
        catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        var harmony = new HarmonyLib.Harmony("worldlink.tests.unannotated");
        Check(DummyTarget.Value() == 1, "fixture begins unpatched");
        harmony.CreateClassProcessor(typeof(UnannotatedHooks)).Patch();
        Check(DummyTarget.Value() == 1, "default class processor reproduces missing legacy hooks");
        harmony.PatchAll(typeof(UnannotatedHooks));
        Check(DummyTarget.Value() == 2, "PatchAll(Type) installs method-annotated legacy hooks");
        var info = HarmonyLib.Harmony.GetPatchInfo(typeof(DummyTarget).GetMethod("Value"));
        Check(info.Prefixes.Any(patch => patch.owner == harmony.Id), "installed hook can be verified by owner");
        harmony.UnpatchSelf();
        using (var module = ModuleDefinition.ReadModule(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WorldLink.dll")))
        {
            var core = module.Types.Single(type => type.FullName == "WorldLink.Core");
            var init = core.Methods.Single(method => method.Name == "OnInitializeMelon");
            var calls = init.Body.Instructions.Select(item => item.Operand).OfType<MethodReference>().ToArray();
            Check(calls.Any(method => method.Name == "PatchAll" && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "System.Type"), "final DLL uses correct Harmony overload");
            Check(calls.Any(method => method.Name == "VerifyLegacyHooks"), "final DLL checks original hook installation before success");
        }
    }

    private static class DummyTarget
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Value() { return 1; }
    }

    private static class UnannotatedHooks
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(DummyTarget), "Value")]
        private static bool BeforeValue(ref int __result) { __result = 2; return false; }
    }
}
