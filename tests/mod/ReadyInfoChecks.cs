using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DB;
using HarmonyLib;
using Manager.Party.Party;
using WorldLink;
using WorldLinkBots;

internal static class ReadyInfoChecks
{
    private static int count;
    private static void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); count++; System.Console.WriteLine("PASS " + name); }
    private static MechaInfo Machine(uint id, int diff)
    {
        var result = new MechaInfo { IsJoin = true, IpAddress = id, MusicID = 10235 };
        result.Entrys[0] = true; result.UserNames[0] = "Player" + id;
        result.FumenDifs[0] = diff; result.IconIDs[0] = 100 + (int)id;
        return result;
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Run()
    {
        PartyWireCodec.Initialize();
        var a = Machine(30, 3);
        Check(ReadyInfoProtocol.Read(a).Kind == ReadyHistoryKind.Unknown, "older client with empty extension is unknown, not zero score");
        Check(ReadyInfoProtocol.Attach(a, new ReadyHistory { Kind = ReadyHistoryKind.Played, Achievement = 1001234 }), "attach actual historical best");
        Check(ReadyInfoProtocol.Read(a).Achievement == 1001234, "retain all four decimal score places");
        Check(a.UserNames[0] == "Player30" && a.IconIDs[0] == 130 && a.FumenDifs[0] == 3 && !a.Entrys[1] && a.UserIDs[1] == 0,
            "active identity, difficulty, icon, account IDs and inactive 2P flag remain unchanged");
        Check(FourMachineProtocol.IsSinglePlayerMachine(a), "optional history retains valid four-machine single-player layout");
        Check(ReadyInfoProtocol.Read(new MechaInfo(a)).Achievement == 1001234, "game MechaInfo copy constructor preserves history");
        var joined = (RequestJoin)PartyWireCodec.Decode(PartyWireCodec.Encode(new RequestJoin { GroupID = FourMachineProtocol.RoomGroup, MechaInfo = a })).Payload;
        Check(ReadyInfoProtocol.Read(joined.MechaInfo).Achievement == 1001234, "RequestJoin JSON framing preserves history");
        var update = (UpdateMechaInfo)PartyWireCodec.Decode(PartyWireCodec.Encode(new UpdateMechaInfo(a))).Payload;
        Check(ReadyInfoProtocol.Read(update.MechaInfo).Achievement == 1001234, "difficulty update JSON framing preserves history");
        var all = new PartyMemberInfo();
        all.MechaInfo[0] = a; all.MechaInfo[1] = Machine(10, 2); all.MechaInfo[2] = Machine(40, 1); all.MechaInfo[3] = Machine(20, 0);
        ReadyInfoProtocol.Attach(all.MechaInfo[1], new ReadyHistory { Kind = ReadyHistoryKind.Unplayed });
        ReadyInfoProtocol.Attach(all.MechaInfo[2], new ReadyHistory { Kind = ReadyHistoryKind.Played, Achievement = 0 });
        ReadyInfoProtocol.Attach(all.MechaInfo[3], new ReadyHistory { Kind = ReadyHistoryKind.Played, Achievement = 1010000 });
        var received = (PartyMemberInfo)PartyWireCodec.Decode(PartyWireCodec.Encode(all)).Payload;
        Check(ReadyInfoProtocol.Read(received.MechaInfo[0]).Achievement == 1001234 && ReadyInfoProtocol.Read(received.MechaInfo[3]).Achievement == 1010000,
            "binary four-member broadcast retains all independent historical bests");
        Check(ReadyInfoProtocol.Read(received.MechaInfo[1]).Kind == ReadyHistoryKind.Unplayed && ReadyInfoProtocol.Read(received.MechaInfo[2]).Kind == ReadyHistoryKind.Played,
            "unplayed and played with zero achievement remain different");
        var cloned = (PartyMemberInfo)received.Clone();
        Check(ReadyInfoProtocol.Read(cloned.MechaInfo[3]).Achievement == 1010000, "host roster clone retains extension");
        a.FumenDifs[0] = 2;
        Check(ReadyInfoProtocol.Read(a).Kind == ReadyHistoryKind.Unknown, "old difficulty history never displays for a changed chart");
        a.FumenDifs[0] = 3; a.MusicID++;
        Check(ReadyInfoProtocol.Read(a).Kind == ReadyHistoryKind.Unknown, "old song history never displays for a new song");
        a.MusicID--;
        foreach (string invalid in new[] { "WL4H1:10235:3:2:1010001", "WL4H1:10235:3:2:-1", "WL4H1:10235:3:7:0", "WL4H1:10235:3:1:123", "WL4H1:10235:3:2:1:extra", new string('x', 100), "WL4H1:10235:3:2:NaN" })
        { a.UserNames[1] = invalid; Check(ReadyInfoProtocol.Read(a).Kind == ReadyHistoryKind.Unknown, "reject malformed/unbounded history " + invalid.Substring(0, Math.Min(38, invalid.Length))); }
        a.Entrys[1] = true; a.UserNames[1] = "Actual second player";
        Check(!ReadyInfoProtocol.Attach(a, new ReadyHistory { Kind = ReadyHistoryKind.Unplayed }) && a.UserNames[1] == "Actual second player", "never overwrite an active second player");
        var states = new PartyMemberState();
        states.SetState(0, PartyPartyClientStateID.Joined); states.SetState(1, PartyPartyClientStateID.FinishSetting);
        states.SetState(2, PartyPartyClientStateID.ToReady); states.SetState(3, PartyPartyClientStateID.Request);
        var rows = ReadyInfoOverlay.BuildRows(received, states, 30);
        Check(rows.Select(r => r.Address).SequenceEqual(new uint[] { 30, 10, 20, 40 }), "local first and sorted remote identities match gameplay slot mapping");
        Check(rows.Select(r => r.Ready).SequenceEqual(new[] { false, true, false, true }), "readiness is matched by original member index, not visual order");
        Check(rows.Select(r => r.Difficulty).SequenceEqual(new[] { 3, 2, 0, 1 }), "each player keeps their chosen difficulty");
        Check(rows.Select(r => r.IconId).SequenceEqual(new[] { 130, 110, 120, 140 }), "each player keeps their resource icon ID");
        Check(rows[2].History.Achievement == 1010000 && rows[1].History.Kind == ReadyHistoryKind.Unplayed, "history stays attached to its player after sorting");
        received.MechaInfo[2].IsJoin = false;
        Check(ReadyInfoOverlay.BuildRows(received, states, 30).Length == 3, "departed member immediately disappears");
        Check(ReadyInfoOverlay.BuildRows(null, null, 30).Length == 0 && ReadyInfoOverlay.BuildRows(received, null, 30).All(r => !r.Ready), "missing roster/state is handled without inventing readiness");
        Check(!ReadyInfoOverlay.IsReadyState(PartyPartyClientStateID.Disconnected) && !ReadyInfoOverlay.IsReadyState(PartyPartyClientStateID.Error)
            && !ReadyInfoOverlay.IsReadyState(PartyPartyClientStateID.Play), "disconnected/error/playing are not preparation-ready states");
        var previousCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
        try { System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            Check(new ReadyHistory { Kind = ReadyHistoryKind.Played, Achievement = 1001234 }.DisplayText.Contains("100.1234%"), "display keeps invariant four-place percentage"); }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = previousCulture; }
        var harmony = new HarmonyLib.Harmony("ready.tests.hooks");
        ReadyInfoProtocol.Apply(harmony);
        Check(harmony.GetPatchedMethods().Any(), "history constructor hook installs on actual game metadata");
        foreach (var type in new[] { typeof(Process.MusicSelectProcess), typeof(Process.EntryProcess), typeof(Process.GameProcess) })
            Check(AccessTools.Method(type, "OnStart") != null && AccessTools.Method(type, "OnRelease") != null,
                type.Name + " lifecycle targets resolve; native Unity body execution requires the game");
        Check(AccessTools.Method(typeof(Process.MusicSelectProcess), "OnUpdate") != null, "preparation update target resolves");
        foreach (string method in new[] { "GetButtonDown", "GetButtonPush" })
            Check(AccessTools.Method(typeof(Manager.InputManager), method, new[] { typeof(int), typeof(Manager.InputManager.ButtonSetting) }) != null, "exact input overload resolves: " + method);
        harmony.UnpatchSelf();
        var readMode = AccessTools.Method(typeof(LocalTestControl), "ReadEntryMode");
        Check((int)readMode.Invoke(null, new object[] { null }) == -1, "missing entry state cannot masquerade as a confirmation phase");
        foreach (var stateType in new[] { typeof(Process.Entry.State.ConfirmNewUser), typeof(Process.Entry.State.ConfirmEntry) })
        {
            var stateObject = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(stateType);
            var phaseField = AccessTools.Field(stateType, "_mode");
            var phase = Activator.CreateInstance(phaseField.FieldType, new object[] { null, null });
            phaseField.SetValue(stateObject, phase);
            var modeProperty = AccessTools.Property(phase.GetType(), "Mode");
            modeProperty.SetValue(phase, Enum.ToObject(modeProperty.PropertyType, 0), null);
            int before = (int)readMode.Invoke(null, new[] { stateObject });
            modeProperty.SetValue(phase, Enum.ToObject(modeProperty.PropertyType, 1), null);
            int after = (int)readMode.Invoke(null, new[] { stateObject });
            Check(before == 0 && after == 1, stateType.Name + " exposes real subphase changes for stale-confirmation rejection");
        }
        System.Console.WriteLine("READY INFO CHECKS PASSED " + count);
    }
    private static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => {
            string name = new AssemblyName(args.Name).Name;
            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (loaded != null) return loaded;
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            foreach (string dir in new[] { "bin", "testrefs", "refs", "../worldlink-bots/bin" }) {
                string path = Path.Combine(root, dir, name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path);
                path = Path.ChangeExtension(path, ".exe"); if (File.Exists(path)) return Assembly.LoadFrom(path);
            } return null;
        };
        try { Run(); return 0; } catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }
}
