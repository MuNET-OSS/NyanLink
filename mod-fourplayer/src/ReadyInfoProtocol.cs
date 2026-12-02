using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.Party.Party;

namespace WorldLink
{
    public enum ReadyHistoryKind { Unknown, Unplayed, Played }

    public sealed class ReadyHistory
    {
        public ReadyHistoryKind Kind;
        public uint Achievement;
        public string DisplayText
        {
            get
            {
                if (Kind == ReadyHistoryKind.Unplayed) return "历史最佳  未游玩";
                if (Kind != ReadyHistoryKind.Played) return "历史最佳  未提供";
                return "历史最佳  " + (Achievement / 10000m).ToString("0.0000", CultureInfo.InvariantCulture) + "%";
            }
        }
    }

    // The four-machine protocol reserves local side 2P as inactive. Its name
    // field is an optional extension envelope, already copied by both the JSON
    // join/update messages and binary PartyMemberInfo serializer. We never mark
    // that side entered or reuse any active player's identity/rating fields.
    // Existing clients leave it blank; new clients show "not provided" for them.
    public static class ReadyInfoProtocol
    {
        private const string Prefix = "WL4H1:";
        private static bool faultLogged;

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            var target = AccessTools.Constructor(typeof(MechaInfo), new[] {
                typeof(IReadOnlyList<UserData>), typeof(IReadOnlyList<MusicDifficultyID>), typeof(int), typeof(int) });
            if (target == null) throw new MissingMethodException("MechaInfo local constructor");
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(ReadyInfoProtocol), nameof(LocalInfoCreated)));
        }

        private static void LocalInfoCreated(MechaInfo __instance)
        {
            if (!HasReservedSlot(__instance)) return;
            try { Attach(__instance, ReadLocal(__instance.MusicID, __instance.FumenDifs[0])); }
            catch (Exception error)
            {
                if (!faultLogged) MelonLoader.MelonLogger.Warning("[NyanLink Ready] Local history unavailable: " + error.GetType().Name);
                faultLogged = true;
            }
        }

        public static ReadyHistory ReadLocal(int musicId, int difficulty)
        {
            if (musicId <= 0 || difficulty < 0 || difficulty > 5) return new ReadyHistory();
            var user = Singleton<UserDataManager>.Instance.GetUserData(0);
            if (user == null || !user.IsEntry || user.ScoreDic == null || difficulty >= user.ScoreDic.Length || user.ScoreDic[difficulty] == null)
                return new ReadyHistory();
            Manager.UserDatas.UserScore score;
            if (!user.ScoreDic[difficulty].TryGetValue(musicId, out score) || score == null || (score.playcount == 0 && score.achivement == 0))
                return new ReadyHistory { Kind = ReadyHistoryKind.Unplayed };
            if (score.achivement > 1010000) return new ReadyHistory();
            return new ReadyHistory { Kind = ReadyHistoryKind.Played, Achievement = score.achivement };
        }

        private static bool HasReservedSlot(MechaInfo info)
        {
            return info != null && info.Entrys != null && info.Entrys.Length == 2 && info.Entrys[0] && !info.Entrys[1]
                && info.UserNames != null && info.UserNames.Length == 2 && info.FumenDifs != null && info.FumenDifs.Length == 2;
        }

        public static bool Attach(MechaInfo info, ReadyHistory history)
        {
            if (!HasReservedSlot(info) || history == null || info.MusicID <= 0 || info.FumenDifs[0] < 0 || info.FumenDifs[0] > 5)
                return false;
            if (history.Kind < ReadyHistoryKind.Unknown || history.Kind > ReadyHistoryKind.Played || history.Achievement > 1010000)
                return false;
            info.UserNames[1] = Prefix + info.MusicID.ToString(CultureInfo.InvariantCulture) + ":" + info.FumenDifs[0].ToString(CultureInfo.InvariantCulture)
                + ":" + ((int)history.Kind).ToString(CultureInfo.InvariantCulture) + ":"
                + (history.Kind == ReadyHistoryKind.Played ? history.Achievement : 0).ToString(CultureInfo.InvariantCulture);
            return true;
        }

        public static ReadyHistory Read(MechaInfo info)
        {
            var unknown = new ReadyHistory();
            if (!HasReservedSlot(info)) return unknown;
            string raw = info.UserNames[1];
            if (string.IsNullOrEmpty(raw) || raw.Length > 80 || !raw.StartsWith(Prefix, StringComparison.Ordinal)) return unknown;
            string[] parts = raw.Split(':');
            int music, difficulty, kind;
            uint achievement;
            if (parts.Length != 5 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out music)
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out difficulty)
                || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out kind)
                || !uint.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out achievement)
                || music <= 0 || music != info.MusicID || difficulty < 0 || difficulty > 5 || difficulty != info.FumenDifs[0]
                || kind < 0 || kind > 2 || achievement > 1010000 || (kind != 2 && achievement != 0)) return unknown;
            return new ReadyHistory { Kind = (ReadyHistoryKind)kind, Achievement = achievement };
        }
    }
}
