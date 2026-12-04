using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.MaiStudio;
using Manager.Party.Party;

namespace WorldLink
{
    // Lobby advertisements are untrusted hints, not entries in the local song list.
    public static class RecruitSongSafety
    {
        private static readonly Dictionary<int, DateTime> warnings = new Dictionary<int, DateTime>();

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Client), "GetRecruitListWithoutMe"),
                postfix: new HarmonyMethod(typeof(RecruitSongSafety), nameof(FilterVisibleRooms)));
        }

        public static bool CatalogLoaded() { return Singleton<DataManager>.Instance.IsLoaded(); }
        public static bool AllowsRecruitment() { return !GameManager.IsFreedomMode && !GameManager.IsCourseMode; }

        public static bool TryGetSong(RecruitInfo room, out MusicData music, out List<Notes> notes)
        {
            music = null; notes = null;
            if (!AllowsRecruitment() || room == null || room.GroupID != FourMachineProtocol.RoomGroup
                || !FourMachineProtocol.IsSinglePlayerMachine(room.MechaInfo)
                || room.MusicID != room.MechaInfo.MusicID || !CatalogLoaded()) return false;
            var data = Singleton<DataManager>.Instance;
            var charts = Singleton<NotesListManager>.Instance.GetNotesList();
            // NotesList is populated later than DataManager. Wait for the next snapshot.
            if (charts == null || charts.Count == 0) return false;
            try
            {
                music = data.GetMusic(room.MusicID);
                if (!charts.TryGetValue(room.MusicID, out var entry) || entry == null)
                    return Reject(room, "no local notes entry", data.GetMusics().Count, charts.Count);
                notes = entry.NotesList;
                if (!Validate(room.MusicID, room.MechaInfo.FumenDifs[0], music, notes))
                    return Reject(room, "missing/unsupported song or host difficulty", data.GetMusics().Count, charts.Count);
                return true;
            }
            catch (Exception ex)
            {
                return Reject(room, "local lookup failed: " + ex.GetType().Name, -1, charts.Count);
            }
        }

        public static bool Validate(int id, int difficulty, MusicData music, List<Notes> notes)
        {
            // This adapter constructs only ordinary standard/DX selections, never utage.
            return id > 0 && id != 10000 && id < 20000 && music != null && music.GetID() == id
                && notes != null && notes.Count >= 5 && difficulty >= 0 && difficulty < notes.Count
                && difficulty <= 4 && notes.All(note => note != null)
                && notes[difficulty].isEnable;
        }

        private static bool Reject(RecruitInfo room, string reason, int songs, int charts)
        {
            DateTime last;
            if (!warnings.TryGetValue(room.MusicID, out last) || DateTime.UtcNow - last >= TimeSpan.FromSeconds(30))
            {
                if (warnings.Count >= 256) warnings.Clear();
                warnings[room.MusicID] = DateTime.UtcNow;
                MelonLoader.MelonLogger.Warning("[NyanLink Recruit] Ignored advertisement: music=" + room.MusicID
                    + ", host=" + room.MechaInfo.UserNames[0] + ", difficulty=" + room.MechaInfo.FumenDifs[0]
                    + ", reason=" + reason + ", localSongs=" + songs + ", localNotes=" + charts
                    + ". Local song lists are retained.");
            }
            return false;
        }

        public static RecruitList Filter(IEnumerable<RecruitInfo> source, Func<RecruitInfo, bool> usable)
        {
            var result = new RecruitList();
            if (source != null)
                foreach (var room in source)
                    if (room != null && usable(room)) result.Add(room);
            return result;
        }

        private static void FilterVisibleRooms(ref RecruitList __result)
        {
            // Return a new list; never remove entries from the native client's backing list.
            __result = Filter(__result, room => TryGetSong(room, out _, out _));
        }
    }
}
