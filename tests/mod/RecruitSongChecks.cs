using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.MaiStudio;
using Manager.Party.Party;
using Process;
using WorldLink;
using Util;
using MAI2System;
using Path = System.IO.Path;

internal static class RecruitSongChecks
{
    static int count, lookups;
    static bool loaded;
    static DataManager data;
    static NotesListManager notesManager;
    static SortedDictionary<int, MusicData> songs = new SortedDictionary<int, MusicData>();
    static SortedDictionary<int, NotesWrapper> charts = new SortedDictionary<int, NotesWrapper>();
    static RecruitList rooms = new RecruitList();
    static IManager manager;
    static void Check(bool value, string label) { if (!value) throw new Exception(label); count++; System.Console.WriteLine("PASS " + label); }
    static void Set(object target, string property, object value) { target.GetType().GetProperty(property).GetSetMethod(true).Invoke(target, new[] { value }); }
    static RecruitInfo Room(int id, uint ip = 1)
    {
        var r = new RecruitInfo { GroupID = FourMachineProtocol.RoomGroup, MusicID = id };
        r.MechaInfo.MusicID = id; r.MechaInfo.IpAddress = ip; r.MechaInfo.Entrys[0] = true; r.MechaInfo.FumenDifs[0] = 3;
        return r;
    }
    static bool Data(ref DataManager __result) { __result = data; return false; }
    static bool NotesManager(ref NotesListManager __result) { __result = notesManager; return false; }
    static bool Loaded(ref bool __result) { __result = loaded; return false; }
    static bool Music(int id, ref MusicData __result) { lookups++; songs.TryGetValue(id, out __result); return false; }
    static bool Musics(ref Safe.ReadonlySortedDictionary<int, MusicData> __result) { __result = new Safe.ReadonlySortedDictionary<int, MusicData>(songs); return false; }
    static bool Charts(ref SortedDictionary<int, NotesWrapper> __result) { __result = charts; return false; }
    static bool Manager(ref IManager __result) { __result = manager; return false; }
    static bool Rooms(ref RecruitList __result) { __result = new RecruitList(rooms); return false; }
    static bool Quiet() { return false; }
    static void Patch(HarmonyLib.Harmony h, MethodBase target, string prefix)
    { h.Patch(target, prefix: new HarmonyMethod(typeof(RecruitSongChecks), prefix)); }

    [MethodImpl(MethodImplOptions.NoInlining)] static void Setup()
    {
        data = (DataManager)FormatterServices.GetUninitializedObject(typeof(DataManager));
        notesManager = (NotesListManager)FormatterServices.GetUninitializedObject(typeof(NotesListManager));
        var client = (Client)FormatterServices.GetUninitializedObject(typeof(Client)); GC.SuppressFinalize(client);
        var mt = typeof(Manager.Party.Party.Party).GetNestedType("Manager", BindingFlags.NonPublic);
        manager = (IManager)FormatterServices.GetUninitializedObject(mt); GC.SuppressFinalize(manager);
        AccessTools.Field(mt, "_client").SetValue(manager, client);
        var h = new HarmonyLib.Harmony("worldlink.tests.songfixtures");
        Patch(h, AccessTools.PropertyGetter(typeof(Singleton<DataManager>), "Instance"), "Data");
        Patch(h, AccessTools.PropertyGetter(typeof(Singleton<NotesListManager>), "Instance"), "NotesManager");
        Patch(h, AccessTools.Method(typeof(DataManager), "IsLoaded"), "Loaded");
        Patch(h, AccessTools.Method(typeof(DataManager), "GetMusic"), "Music");
        Patch(h, AccessTools.Method(typeof(DataManager), "GetMusics"), "Musics");
        Patch(h, AccessTools.Method(typeof(NotesListManager), "GetNotesList"), "Charts");
        Patch(h, AccessTools.Method(typeof(Manager.Party.Party.Party), "Get"), "Manager");
        Patch(h, AccessTools.Method(typeof(Client), "GetRecruitListWithoutMe"), "Rooms");
        Patch(h, AccessTools.Method(typeof(MelonLoader.MelonLogger), "Warning", new[] { typeof(string) }), "Quiet");
        RecruitSongSafety.Apply(h);
        Check(HarmonyLib.Harmony.GetPatchInfo(AccessTools.Method(typeof(Client), "GetRecruitListWithoutMe")).Postfixes
            .Any(p => p.PatchMethod.DeclaringType == typeof(RecruitSongSafety)), "visible-room filter installs on actual game method");
    }

    [MethodImpl(MethodImplOptions.NoInlining)] static void Run()
    {
        Core.Config = new WorldLink.Config();
        var song = new MusicData(); Set(song.name, "id", 11296); songs.Add(11296, song);
        var wrapper = new NotesWrapper();
        for (int i = 0; i < 5; i++) { var note = new Notes(); Set(note, "isEnable", true); wrapper.NotesList.Add(note); }
        charts.Add(11296, wrapper);
        var room = Room(11296);
        Check(!RecruitSongSafety.TryGetSong(room, out _, out _) && lookups == 0, "loading gate makes zero song queries");
        loaded = true;
        Check(RecruitSongSafety.TryGetSong(room, out var actual, out var notes) && actual == song && notes == wrapper.NotesList, "loaded song and requested chart are accepted");
        charts.Clear(); lookups = 0;
        Check(!RecruitSongSafety.TryGetSong(room, out _, out _) && lookups == 0, "unbuilt notes catalogue waits without querying music");
        charts.Add(11296, wrapper);
        Check(!RecruitSongSafety.TryGetSong(Room(11931), out _, out _), "missing advertised song rejected without exception");
        Check(!RecruitSongSafety.Validate(11296, 3, null, wrapper.NotesList), "missing metadata rejected");
        Check(!RecruitSongSafety.Validate(11296, 3, song, null), "missing chart array rejected");
        Check(!RecruitSongSafety.Validate(11296, 3, song, wrapper.NotesList.Take(3).ToList()), "short chart array rejected");
        Check(!RecruitSongSafety.Validate(11296, -1, song, wrapper.NotesList)
            && !RecruitSongSafety.Validate(11296, 5, song, wrapper.NotesList), "invalid difficulty rejected");
        Set(wrapper.NotesList[3], "isEnable", false);
        Check(!RecruitSongSafety.TryGetSong(room, out _, out _), "disabled host difficulty rejected");
        Set(wrapper.NotesList[3], "isEnable", true);
        Check(!RecruitSongSafety.Validate(11931, 3, song, wrapper.NotesList), "mismatched resolved song identity rejected");
        Check(!RecruitSongSafety.Validate(10000, 3, song, wrapper.NotesList)
            && !RecruitSongSafety.Validate(20000, 3, song, wrapper.NotesList), "unsupported category boundaries rejected");
        var bad = Room(11296, 2); bad.MechaInfo.MusicID = 999;
        Check(!RecruitSongSafety.TryGetSong(bad, out _, out _), "inconsistent room and machine song IDs rejected");
        rooms.Add(Room(11931, 3)); rooms.Add(room); rooms.Add(bad);
        var filtered = manager.GetRecruitListWithoutMe();
        Check(filtered.Count == 1 && filtered[0] == room && rooms.Count == 3, "actual game getter exposes only valid room without changing source list");

        // Exercise the real mod selection handler with game data types and no Unity renderer.
        var select = (MusicSelectProcess)FormatterServices.GetUninitializedObject(typeof(MusicSelectProcess));
        var visible = new List<MusicSelectProcess.CombineMusicSelectData>();
        Futari.preSetConnectData(select, visible, null);
        Check(visible.Count == 1 && visible[0].musicSelectData[0].MusicData == song && select.IsConnectingMusic,
            "actual selection builder keeps valid song when missing advertisements precede it");
        Check(songs.Count == 1 && charts.Count == 1 && rooms.Count == 3, "selection refresh leaves source songs charts and advertisements intact");
        rooms.Clear(); rooms.Add(Room(11931));
        Futari.preSetConnectData(select, visible, null);
        Check(visible.Count == 1 && visible[0].isWaitConnectScore && !select.IsConnectingMusic,
            "all invalid advertisements yield a waiting slot rather than an empty selection list");
        Check(songs.Count == 1 && charts.Count == 1, "invalid-room refresh retains the local catalogue");
        rooms.Clear(); rooms.Add(room);
        Futari.preSetConnectData(select, visible, null);
        Check(select.IsConnectingMusic && visible[0].musicSelectData[0].MusicData == song, "valid room works after an invalid snapshot");
        loaded = false; lookups = 0;
        Check(manager.GetRecruitListWithoutMe().Count == 0 && lookups == 0, "actual visible-room path also avoids lookups during reload");
        loaded = true;
        foreach (bool freedom in new[] { true, false })
        {
            GameManager.IsFreedomMode = freedom; GameManager.IsCourseMode = !freedom;
            string mode = freedom ? "Freedom" : "Course";
            lookups = 0;
            Check(!RecruitSongSafety.TryGetSong(room, out _, out _) && lookups == 0, mode + " ignores advertisements before reading song data");
            Check(manager.GetRecruitListWithoutMe().Count == 0, mode + " exposes no joinable advertisements");
            var sentinel = visible[0];
            Futari.preSetConnectData(null, visible, null);
            Check(visible.Count == 1 && visible[0] == sentinel, mode + " cannot mutate selection lists even with a valid advertised song");
            bool connect = true;
            Futari.preIsConnectStart(null, null, null, ref connect);
            Check(!connect, mode + " cannot initiate automatic connection-category refresh");
            RecruitInfo selected = room;
            Futari.postRecruitData(null, ref selected); Futari.postPartyExec(null);
            Check(ReferenceEquals(selected, room), mode + " UI hooks do not access uninitialized category or monitor objects");
        }
        GameManager.IsFreedomMode = false; GameManager.IsCourseMode = false;
        Check(RecruitSongSafety.TryGetSong(room, out _, out _), "normal mode accepts valid rooms after leaving solo modes");
        System.Console.WriteLine("RECRUIT SONG CHECKS PASSED " + count);
    }

    public static int RunAll()
    {
        try { Setup(); Run(); return 0; } catch(Exception ex) { System.Console.WriteLine(ex.GetType().FullName + ": " + ex.Message); if(ex.InnerException != null) System.Console.WriteLine(ex.InnerException.GetType().FullName + ": " + ex.InnerException.Message); return 1; }
    }
}
internal static class RecruitSongEntry
{
    static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => {
            string name = new AssemblyName(args.Name).Name;
            var existing = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (existing != null) return existing;
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            foreach (var dir in new[] { "bin", "testrefs", "refs" }) { string p = Path.Combine(root, dir, name + ".dll"); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        return RecruitSongChecks.RunAll();
    }
}
