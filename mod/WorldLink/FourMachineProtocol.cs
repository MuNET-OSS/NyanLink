using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.Party.Party;
using PartyLink;

namespace WorldLink
{
    // Four independent machines, one entered player on each machine's 1P side.
    public static class FourMachineProtocol
    {
        public const int MachineCapacity = 4;
        public const int LocalPlayerCapacity = 2;
        public const int RoomGroup = 0x4e4c3401;
        public const uint WireVersion = 0x4e4c3401;
        public const int PacketCapacity = 16384;
        private const string HarmonyId = "worldlink.fourmachine.protocol.v1";
        public static readonly Guid SupportedGameModule = new Guid("24f6a64f-2eeb-42d4-b6f9-ae17d637d569");
        private static bool initialized;
        private static readonly Dictionary<FieldInfo, int> originalCapacities = new Dictionary<FieldInfo, int>();

        public static void Initialize()
        {
            if (initialized) return;
            if (typeof(Host).Module.ModuleVersionId != SupportedGameModule)
                throw new NotSupportedException("Four-machine mode requires the game build used to validate this patch.");
            var harmony = new HarmonyLib.Harmony(HarmonyId);
            try
            {
                SetCapacity(typeof(PartyLink.Party), "c_maxMecha", MachineCapacity);
                foreach (string name in new[] { "c_packetBufferSize", "c_encodeBufferSize", "c_serializeBufferSize", "c_deserializeBufferSize" })
                    SetCapacity(typeof(Packet), name, PacketCapacity);
                SetCapacity(typeof(SizeDef), "CBufferSize", PacketCapacity);
                SetCapacity(typeof(SocketBase), "c_recvBufferSize", PacketCapacity * 2);
                foreach (ConstructorInfo constructor in typeof(PartyPlayInfo).GetConstructors())
                    harmony.Patch(constructor, postfix: PatchMethod("AfterPartyPlayInfoConstructor"));
                Patch(harmony, typeof(PartyPlayInfo), "CopyFrom", "CopyPartyPlayInfo", null);
                foreach (ConstructorInfo constructor in typeof(RecruitInfo).GetConstructors())
                    harmony.Patch(constructor, postfix: PatchMethod("AfterRecruitConstructor"));
                foreach (ConstructorInfo constructor in typeof(RequestJoin).GetConstructors())
                    harmony.Patch(constructor, postfix: PatchMethod("AfterRequestJoinConstructor"));
                Patch(harmony, typeof(Client), "RecvStartRecruit", "ReceiveStartRecruit", null);
                Patch(harmony, typeof(Client), "RecvFinishRecruit", "ReceiveFinishRecruit", null);
                Patch(harmony, typeof(Host), "RequestJoin", "BeforeRequestJoin", null);
                Patch(harmony, typeof(Member), "RecvMechaInfo", "BeforeUpdateMechaInfo", null);
                Patch(harmony, typeof(Host), "SendPartyPlayInfo", "SendPartyPlayInfo", null);
                Patch(harmony, typeof(Host), "Enter_FinishRecruit", "RemoveUnjoinedConnections", null);
                Patch(harmony, typeof(Host), "Execute_Play", "RemoveUnjoinedConnections", null);
                Patch(harmony, typeof(Packet), "getAppRomVersion", "GetWireVersion", null);
                Patch(harmony, typeof(Packet), "getAppDataVersion", "GetWireVersion", null);
                initialized = true;
            }
            catch
            {
                harmony.UnpatchSelf();
                RestoreCapacities();
                throw;
            }
        }

        // Startup rollback only. It must run before game connection objects are created.
        public static void Rollback()
        {
            if (!initialized) return;
            new HarmonyLib.Harmony(HarmonyId).UnpatchSelf();
            RestoreCapacities();
            initialized = false;
        }

        private static void SetCapacity(System.Type type, string name, int value)
        {
            FieldInfo field = AccessTools.Field(type, name);
            if (field == null) throw new MissingFieldException(type.FullName, name);
            originalCapacities.Add(field, (int)field.GetValue(null));
            field.SetValue(null, value);
            if ((int)field.GetValue(null) != value)
                throw new InvalidOperationException("Cannot initialize protocol capacity " + type.FullName + "." + name);
        }

        private static void RestoreCapacities()
        {
            foreach (KeyValuePair<FieldInfo, int> item in originalCapacities)
                item.Key.SetValue(null, item.Value);
            originalCapacities.Clear();
        }

        private static HarmonyMethod PatchMethod(string name)
        {
            return new HarmonyMethod(typeof(FourMachineProtocol).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static void Patch(HarmonyLib.Harmony harmony, System.Type type, string name, string prefix, string postfix)
        {
            MethodInfo method = AccessTools.Method(type, name);
            if (method == null) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, prefix == null ? null : PatchMethod(prefix),
                postfix == null ? null : PatchMethod(postfix));
        }

        private static bool GetWireVersion(ref uint __result)
        {
            __result = WireVersion;
            return false;
        }

        public static bool IsCompatiblePacket(Packet packet)
        {
            return packet != null && packet.getRomVersion() == WireVersion
                && packet.getDataVersion() == WireVersion;
        }

        private static void AfterPartyPlayInfoConstructor(PartyPlayInfo __instance, object[] __args)
        {
            PartyPlayInfo source = __args.Length == 1 ? __args[0] as PartyPlayInfo : null;
            MemberPlayInfo[] members = source != null ? source.Member : __instance.Member;
            __instance.Member = NormalizeMembers(members);
        }

        public static MemberPlayInfo[] NormalizeMembers(MemberPlayInfo[] source)
        {
            var result = new MemberPlayInfo[MachineCapacity];
            for (int i = 0; i < result.Length; i++)
                result[i] = source != null && i < source.Length && source[i] != null
                    ? new MemberPlayInfo(source[i]) : new MemberPlayInfo();
            return result;
        }

        private static bool CopyPartyPlayInfo(PartyPlayInfo __instance, PartyPlayInfo src)
        {
            if (src == null) throw new ArgumentNullException("src");
            if (ReferenceEquals(__instance, src)) return false;
            __instance.Member = NormalizeMembers(src.Member);
            for (int i = 0; i < __instance.ChainHistory.Length; i++)
            {
                __instance.ChainHistory[i].Clear();
                if (src.ChainHistory != null && i < src.ChainHistory.Length && src.ChainHistory[i] != null)
                    __instance.ChainHistory[i].CopyFrom(src.ChainHistory[i]);
            }
            __instance.Chain = src.Chain;
            __instance.ChainMiss = src.ChainMiss;
            __instance.MaxChain = src.MaxChain;
            __instance.CalcStatus = src.CalcStatus;
            __instance.IsFullChain = src.IsFullChain;
            return false;
        }

        private static void AfterRecruitConstructor(RecruitInfo __instance, object[] __args)
        {
            // Copies made while importing lobby records must retain their original protocol marker.
            if (__args.Length != 1 || !(__args[0] is RecruitInfo)) __instance.GroupID = RoomGroup;
        }

        private static void AfterRequestJoinConstructor(RequestJoin __instance)
        {
            __instance.GroupID = RoomGroup;
        }

        public static bool IsSinglePlayerMachine(MechaInfo info)
        {
            return info != null && info.IpAddress != 0 && HasTwo(info.Entrys)
                && info.Entrys[0] && !info.Entrys[1]
                && HasTwo(info.UserIDs) && HasTwo(info.UserNames) && HasTwo(info.IconIDs)
                && HasTwo(info.FumenDifs) && HasTwo(info.Rateing) && HasTwo(info.ClassValue)
                && HasTwo(info.MaxClassValue) && HasTwo(info.UserType);
        }

        private static bool HasTwo<T>(T[] array)
        {
            return array != null && array.Length == LocalPlayerCapacity;
        }

        public static bool CanJoin(RequestJoin request, IEnumerable<MechaInfo> joined, out string reason)
        {
            if (request == null || request.GroupID != RoomGroup)
            {
                reason = "The room requires the NyanLink four-machine protocol.";
                return false;
            }
            if (!IsSinglePlayerMachine(request.MechaInfo))
            {
                reason = "Four-machine rooms require exactly one player on 1P and two-element player fields.";
                return false;
            }
            MechaInfo[] members = joined.Where(item => item != null).ToArray();
            if (members.Length >= MachineCapacity)
            {
                reason = "The four-machine room is full.";
                return false;
            }
            if (members.Any(item => item.IpAddress == request.MechaInfo.IpAddress))
            {
                reason = "This machine identity has already joined.";
                return false;
            }
            reason = null;
            return true;
        }

        private static bool BeforeRequestJoin(RequestJoin info, MemberList ____memberList,
            ref string ____message, ref PartyPartyJoinResultID __result)
        {
            string reason;
            if (CanJoin(info, ____memberList.Where(member => member.IsJoin()).Select(member => member.GetMechaInfo()), out reason))
                return true;
            ____message = reason;
            __result = info != null && info.GroupID == RoomGroup
                ? PartyPartyJoinResultID.Full : PartyPartyJoinResultID.DifferentGroup;
            return false;
        }

        private static bool ReceiveStartRecruit(Packet packet, Recruit ____recruit)
        {
            StartRecruit message = packet?.getParam<StartRecruit>();
            RecruitInfo info = message == null ? null : message.RecruitInfo;
            var manager = Manager.Party.Party.Party.Get();
            if (info != null && info.GroupID == RoomGroup && IsSinglePlayerMachine(info.MechaInfo)
                && manager != null && manager.GetEventMode() == info.EventModeID
                && RecruitSongSafety.TryGetSong(info, out _, out _))
            {
                info.RecvTime = DateTime.Now;
                ____recruit.Add(info);
            }
            return false;
        }

        private static bool ReceiveFinishRecruit(Packet packet, Recruit ____recruit)
        {
            FinishRecruit message = packet?.getParam<FinishRecruit>();
            RecruitInfo info = message == null ? null : message.RecruitInfo;
            if (info != null && info.GroupID == RoomGroup) ____recruit.Remove(info);
            return false;
        }

        private static bool BeforeUpdateMechaInfo(Member __instance, Packet packet)
        {
            UpdateMechaInfo message = packet.getParam<UpdateMechaInfo>();
            MechaInfo info = message == null ? null : message.MechaInfo;
            if (!IsSinglePlayerMachine(info) || info.IpAddress != __instance.GetMechaInfo().IpAddress)
            {
                __instance.KickByCancel();
                return false;
            }
            return true;
        }

        private static void RemoveUnjoinedConnections(MemberList ____memberList)
        {
            // A rejected or half-open connection must not abort the active game.
            ____memberList.erase_if(member => !member.IsJoin());
        }

        public static void CalculateRanks(int[] scores, bool[] valid, bool[] trials, byte[] ranks)
        {
            if (scores == null || valid == null || trials == null || ranks == null
                || scores.Length != valid.Length || scores.Length != trials.Length || scores.Length != ranks.Length)
                throw new ArgumentException("Rank arrays must have the same length.");
            for (int i = 0; i < scores.Length; i++)
            {
                if (!valid[i]) { ranks[i] = 0; continue; }
                int rank = 1;
                for (int j = 0; j < scores.Length; j++)
                    if (valid[j] && !trials[j] && scores[j] > scores[i]) rank++;
                ranks[i] = (byte)rank;
            }
        }

        private static bool SendPartyPlayInfo(Host __instance, bool checkFullChain, MemberList ____memberList,
            PartyPlayInfo ____partyPlayInfo, Queue<ChainHistory> ____chainHistory)
        {
            Member[] members = ____memberList.Where(member => member.IsJoin()).ToArray();
            // The join gate enforces capacity. Repair a stale oversized list before writing any arrays.
            foreach (Member extra in members.Skip(MachineCapacity)) extra.KickByStart();
            members = members.Take(MachineCapacity).ToArray();
            ____partyPlayInfo.Member = NormalizeMembers(null);
            var scores = new int[MachineCapacity * LocalPlayerCapacity];
            var valid = new bool[scores.Length];
            var trials = new bool[scores.Length];
            var ranks = new byte[scores.Length];
            int activePlayers = 0;
            int fullComboPlayers = 0;
            bool anyGameOverOrMiss = false;
            for (int i = 0; i < members.Length; i++)
            {
                Member member = members[i];
                MechaInfo machine = member.GetMechaInfo();
                ClientPlayInfo play = member.GetLastClientPlayInfo();
                if (!IsSinglePlayerMachine(machine) || play == null)
                {
                    member.KickByCancel();
                    continue;
                }
                MemberPlayInfo snapshot = play.GetMemberPlayInfo();
                snapshot.IsActive = member.IsActive();
                snapshot.IpAddress = machine.IpAddress;
                ____partyPlayInfo.Member[i] = snapshot;
                // 2P remains an empty protocol slot, preserving the original per-machine layout.
                int slot = i * LocalPlayerCapacity;
                scores[slot] = snapshot.Achieves[0];
                valid[slot] = snapshot.IsActive && play.IsValids[0];
                trials[slot] = machine.UserType[0] == 4;
                if (valid[slot])
                {
                    activePlayers++;
                    anyGameOverOrMiss |= play.GameOvers[0] || play.MissNums[0] > 0;
                    if (!play.GameOvers[0] && play.FullCombos[0] != 0 && play.MissNums[0] == 0)
                        fullComboPlayers++;
                }
            }
            CalculateRanks(scores, valid, trials, ranks);
            for (int i = 0; i < MachineCapacity; i++)
            {
                ____partyPlayInfo.Member[i].Rankings[0] = ranks[i * LocalPlayerCapacity];
                ____partyPlayInfo.Member[i].Rankings[1] = 0;
            }
            foreach (ChainHistory history in ____partyPlayInfo.ChainHistory) history.Clear();
            int historyIndex = 0;
            foreach (ChainHistory history in ____chainHistory)
            {
                if (historyIndex >= ____partyPlayInfo.ChainHistory.Length) break;
                ____partyPlayInfo.ChainHistory[historyIndex++].CopyFrom(history);
            }
            if (checkFullChain)
            {
                ____partyPlayInfo.IsFullChain = activePlayers >= 2 && ____partyPlayInfo.ChainMiss == 0
                    && !anyGameOverOrMiss && activePlayers == fullComboPlayers;
                ____partyPlayInfo.CalcStatus = 1;
            }
            foreach (Member member in members)
                if (member.IsJoin()) member.NotifyPartyPlayInfo(new PartyPlayInfo(____partyPlayInfo));
            return false;
        }
    }
}
