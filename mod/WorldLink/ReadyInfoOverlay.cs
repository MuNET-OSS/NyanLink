using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DB;
using HarmonyLib;
using Manager.Party.Party;
using Process;
using UnityEngine;

namespace WorldLink
{
    public sealed class ReadyPlayerRow
    {
        public uint Address;
        public int Number;
        public string Name;
        public int Difficulty;
        public int IconId;
        public bool Ready;
        public bool Local;
        public ReadyHistory History;
    }

    public static class ReadyInfoOverlay
    {
        private static MusicSelectProcess owner;
        private static ReadyInfoRenderer renderer;
        private static float nextUpdate;
        private static bool failed;
        public static MusicSelectProcess Current { get { return owner; } }

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(MusicSelectProcess), "OnStart"), postfix: H(nameof(Begin)));
            var update = H(nameof(Update)); update.priority = Priority.Last;
            harmony.Patch(AccessTools.Method(typeof(MusicSelectProcess), "OnUpdate"), postfix: update);
            harmony.Patch(AccessTools.Method(typeof(MusicSelectProcess), "OnRelease"), prefix: H(nameof(End)));
        }
        private static HarmonyMethod H(string name) { return new HarmonyMethod(typeof(ReadyInfoOverlay), name); }
        private static void Begin(MusicSelectProcess __instance) { Reset(); owner = __instance; }
        private static void End(MusicSelectProcess __instance) { if (ReferenceEquals(owner, __instance)) Reset(); }

        public static bool IsReadyState(PartyPartyClientStateID state)
        {
            return state >= PartyPartyClientStateID.FinishSetting && state <= PartyPartyClientStateID.Sync;
        }

        public static ReadyPlayerRow[] BuildRows(PartyMemberInfo members, PartyMemberState states, uint local)
        {
            if (members == null || members.MechaInfo == null) return new ReadyPlayerRow[0];
            var rows = new List<ReadyPlayerRow>();
            for (int index = 0; index < members.MechaInfo.Length && index < 4; index++)
            {
                var info = members.MechaInfo[index];
                if (info == null || !info.IsJoin || !FourMachineProtocol.IsSinglePlayerMachine(info)) continue;
                var state = states == null || states.StateList == null || index >= states.StateList.Length
                    ? PartyPartyClientStateID.Invalid : states.GetState(index);
                rows.Add(new ReadyPlayerRow { Address = info.IpAddress, Local = info.IpAddress == local, Name = info.UserNames[0] ?? "",
                    Difficulty = info.FumenDifs[0], IconId = info.IconIDs[0], Ready = IsReadyState(state), History = ReadyInfoProtocol.Read(info) });
            }
            rows = rows.OrderBy(row => row.Local ? 0 : 1).ThenBy(row => row.Address).ToList();
            for (int index = 0; index < rows.Count; index++) rows[index].Number = index + 1;
            return rows.ToArray();
        }

        private static void Update(MusicSelectProcess __instance)
        {
            if (!ReferenceEquals(owner, __instance) || failed || Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + .2f;
            try
            {
                if (!RecruitSongSafety.AllowsRecruitment())
                { if (renderer != null) renderer.Hide(); return; }
                var party = Manager.Party.Party.Party.Get();
                if (party == null || (!party.IsHost() && !party.IsClient()) || __instance.ConnectMusicAllDecide)
                { if (renderer != null) renderer.Hide(); return; }
                uint local = FutariExt.MyStubIP();
                var members = party.GetPartyMemberInfo();
                var rows = BuildRows(members, party.GetPartyMemberState(), local);
                foreach (var row in rows.Where(row => row.Local))
                {
                    var info = members.MechaInfo.First(member => member != null && member.IpAddress == local);
                    row.History = ReadyInfoProtocol.ReadLocal(info.MusicID, row.Difficulty);
                    if (__instance.IsPreparationCompletes != null && __instance.IsPreparationCompletes.Length > 0)
                        row.Ready = row.Ready || __instance.IsPreparationCompletes[0];
                }
                if (rows.Length == 0) { if (renderer != null) renderer.Hide(); return; }
                if (renderer == null) renderer = new ReadyInfoRenderer(owner);
                renderer.Show(rows);
            }
            catch (Exception error)
            {
                failed = true;
                ReleaseRenderer();
                MelonLoader.MelonLogger.Warning("[NyanLink Ready] Display disabled for this selection: " + error.GetType().Name + ": " + error.Message);
            }
        }

        public static void Reset()
        {
            owner = null; nextUpdate = 0; failed = false;
            ReleaseRenderer();
        }
        private static void ReleaseRenderer()
        {
            var previous = renderer; renderer = null;
            if (previous == null) return;
            try { previous.Release(); }
            catch (Exception error) { MelonLoader.MelonLogger.Warning("[NyanLink Ready] Cleanup: " + error.GetType().Name); }
        }
    }
}
