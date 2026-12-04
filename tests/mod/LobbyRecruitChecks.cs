using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading;
using HarmonyLib;
using Manager.Party.Party;
using WorldLink;

internal static class LobbyRecruitChecks
{
    private static int count;
    private static void Check(bool ok, string name)
    { if (!ok) throw new Exception("FAIL " + name); count++; System.Console.WriteLine("PASS " + name); }

    private static RecruitInfo Room(uint ip, DateTime received, DateTime? start = null)
    {
        var info = new RecruitInfo { GroupID = FourMachineProtocol.RoomGroup, MusicID = 11968,
            StartTime = start ?? received, RecvTime = received };
        info.MechaInfo.IpAddress = ip; info.MechaInfo.MusicID = info.MusicID;
        info.MechaInfo.Entrys[0] = true;
        return info;
    }

    [MethodImpl(MethodImplOptions.NoInlining)] private static void Update(Recruit recruit, DateTime now) { recruit.Update(now); }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Update(Client client) { client.Update(); }
    private static Type mailboxType;
    private static object NewMailbox() { return Activator.CreateInstance(mailboxType, true); }
    private static bool Publish(object mailbox, string text) { return (bool)mailboxType.GetMethod("Publish").Invoke(mailbox, new object[] { text }); }
    private static string Take(object mailbox)
    {
        object[] args = { null };
        return (bool)mailboxType.GetMethod("TryTake").Invoke(mailbox, args) ? (string)args[0] : null;
    }
    private static void Close(object mailbox) { mailboxType.GetMethod("Close").Invoke(mailbox, null); }

    [MethodImpl(MethodImplOptions.NoInlining)] private static void Run()
    {
        mailboxType = typeof(LobbyRecruitSync).Assembly.GetType("WorldLink.LobbySnapshotMailbox", true);
        DateTime now = new DateTime(2026, 12, 2, 12, 0, 0);
        var baseline = new Recruit("baseline");
        baseline.GetList().Add(null);
        bool reproduced = false;
        try { Update(baseline, now); } catch (NullReferenceException) { reproduced = true; }
        Check(reproduced, "actual unpatched game Recruit.Update reproduces the reported null-reference crash");

        baseline.GetList().Clear();
        baseline.Add(Room(1, now)); baseline.Add(Room(2, now.AddSeconds(-61)));
        baseline.Add(Room(3, now)); baseline.Add(Room(4, now.AddSeconds(-70)));
        Update(baseline, now);
        Check(baseline.GetList().Select(r => r.IpU32).SequenceEqual(new uint[] { 3, 4 }),
            "actual unpatched game removes a fresh room and retains an expired room");

        var harmony = new HarmonyLib.Harmony("worldlink.tests.lobby");
        LobbyRecruitSync.Apply(harmony);
        Check(harmony.GetPatchedMethods().Count() == 3, "all actual client-update, disposal and recruit-expiry hooks install");
    }

    [MethodImpl(MethodImplOptions.NoInlining)] private static void RunRemaining()
    {
        DateTime now = new DateTime(2026, 12, 2, 12, 0, 0);
        var fixedRecruit = new Recruit("fixed");
        fixedRecruit.GetList().Add(null);
        fixedRecruit.GetList().Add(Room(1, now));
        fixedRecruit.GetList().Add(Room(2, now.AddSeconds(-61)));
        fixedRecruit.GetList().Add(null);
        fixedRecruit.GetList().Add(Room(3, now.AddSeconds(-59)));
        fixedRecruit.GetList().Add(Room(4, now.AddSeconds(-60)));
        fixedRecruit.GetList().Add(Room(5, now.AddSeconds(-70)));
        Update(fixedRecruit, now);
        Check(fixedRecruit.GetList().Select(r => r.IpU32).SequenceEqual(new uint[] { 1, 3 }),
            "patched actual game update removes nulls and correct expired indexes, preserving fresh rooms and order");
        var badTime = Room(10, now);
        AccessTools.Field(typeof(RecruitInfo), "_recvTimeTicks").SetValue(badTime, -1L);
        fixedRecruit.GetList().Add(badTime);
        fixedRecruit.GetList().Add(Room(11, DateTime.MaxValue));
        Update(fixedRecruit, now);
        Check(fixedRecruit.GetList().Select(r => r.IpU32).SequenceEqual(new uint[] { 1, 3, 11 }),
            "invalid timestamps are removed and DateTime.MaxValue cannot overflow expiry arithmetic");
        Update(fixedRecruit, DateTime.MaxValue);
        Check(fixedRecruit.GetList().Count == 1 && fixedRecruit.GetList()[0].IpU32 == 11, "expiry at maximum DateTime remains safe");
        Update(new Recruit("empty"), now);
        Check(true, "empty room list update is safe");

        var older = Room(20, now, now.AddSeconds(-5));
        var latest = Room(20, now, now);
        var otherProtocol = Room(21, now); otherProtocol.GroupID = 1;
        var badLayout = Room(22, now); badLayout.MechaInfo.Entrys[1] = true;
        var badSong = Room(23, now); badSong.MechaInfo.MusicID++;
        var badStart = Room(24, now); AccessTools.Field(typeof(RecruitInfo), "_startTimeTicks").SetValue(badStart, -1L);
        var normalized = LobbyRecruitSync.Normalize(new[] { latest, older, null, otherProtocol, badLayout, badSong, badStart, Room(25, now) });
        Check(normalized.Count == 2 && ReferenceEquals(normalized[20], latest) && normalized.ContainsKey(25),
            "duplicate identities select newest room; invalid, foreign protocol and two-player records are rejected");
        Check(LobbyRecruitSync.Normalize(null).Count == 0, "empty normalization is supported");

        object mailbox = NewMailbox();
        Check(Take(mailbox) == null, "a mailbox starts without a snapshot");
        Check(!Publish(mailbox, null) && Take(mailbox) == null, "failed HTTP request cannot publish a successful empty snapshot");
        Check(Publish(mailbox, "") && Take(mailbox) == "", "successful empty HTTP body remains distinguishable from failure");
        bool blocked = false;
        var wrongThread = new Thread(() => {
            Publish(mailbox, "worker text");
            try { Take(mailbox); }
            catch (TargetInvocationException ex) { blocked = ex.InnerException is InvalidOperationException; }
        });
        wrongThread.Start(); wrongThread.Join();
        Check(blocked && Take(mailbox) == "worker text", "HTTP worker can publish text but cannot consume or apply it");
        var producer = new Thread(() => { for (int i = 0; i < 10000; i++) Publish(mailbox, i.ToString()); });
        producer.Start(); producer.Join();
        Check(Take(mailbox) == "9999" && Take(mailbox) == null, "10000 pending responses coalesce to exactly one newest snapshot");
        Publish(mailbox, "before close"); Close(mailbox);
        Check(!Publish(mailbox, "late HTTP completion") && Take(mailbox) == null, "closing discards pending work and rejects late responses");
        var waiterMailbox = NewMailbox();
        var waiting = new ManualResetEvent(false); bool exited = false;
        var waiter = new Thread(() => { waiting.Set(); exited = !(bool)mailboxType.GetMethod("WaitForPoll").Invoke(waiterMailbox, new object[] { 10000 }); });
        waiter.Start(); waiting.WaitOne(); Close(waiterMailbox);
        Check(waiter.Join(1000) && exited, "disposal wakes the poller immediately instead of waiting ten seconds");
        waiting.Dispose();

        var client = (Client)FormatterServices.GetUninitializedObject(typeof(Client));
        GC.SuppressFinalize(client);
        var disposed = AccessTools.Field(typeof(Client), "_alreadyDisposed");
        disposed.SetValue(client, true);
        Update(client);
        Check(true, "actual disposed Client.Update is skipped before dereferencing released game objects");
        var registry = (IDictionary)AccessTools.Field(typeof(LobbyRecruitSync), "clients").GetValue(null);
        Futari.stopping = false;
        LobbyRecruitSync.Start(client);
        var oldState = registry[client];
        object oldMailbox = oldState.GetType().GetField("Mailbox").GetValue(oldState);
        LobbyRecruitSync.Start(client);
        Check(registry.Count == 1 && !Publish(oldMailbox, "late old generation"), "replacing a client poller closes the old generation");
        var newState = registry[client];
        object newMailbox = newState.GetType().GetField("Mailbox").GetValue(newState);
        client.Dispose();
        Check(registry.Count == 0 && !Publish(newMailbox, "late disposed client"), "actual client disposal hook removes poller and rejects late responses");
        LobbyRecruitSync.Start(client);
        newState = registry[client]; newMailbox = newState.GetType().GetField("Mailbox").GetValue(newState);
        LobbyRecruitSync.Shutdown();
        Check(registry.Count == 0 && !Publish(newMailbox, "late shutdown"), "plugin shutdown closes every poller");
        Futari.stopping = true; LobbyRecruitSync.Start(client);
        Check(registry.Count == 0, "no new polling is started during shutdown");
        Futari.stopping = false;
        new HarmonyLib.Harmony("worldlink.tests.lobby").UnpatchSelf();
        System.Console.WriteLine("LOBBY RECRUIT CHECKS PASSED " + count);
    }

    private static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => {
            string name = new AssemblyName(args.Name).Name;
            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (loaded != null) return loaded;
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            foreach (string dir in new[] { "bin", "testrefs", "refs" }) {
                string path = Path.Combine(root, dir, name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path);
            } return null;
        };
        try { Run(); RunRemaining(); return 0; }
        catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }
}
