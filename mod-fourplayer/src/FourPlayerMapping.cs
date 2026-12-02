using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.Party.Party;
using Process;

namespace WorldLink
{
    // Physical monitors and local save slots remain 0/1. Remote users occupy 2/3/4.
    public static class FourPlayerMapping
    {
        public const int DataSlots = 5;
        private static readonly Dictionary<uint, int> RemoteSlots = new Dictionary<uint, int>();
        [ThreadStatic] private static uint currentMachine;
        private static string lastDifficultyState;
        private static readonly Dictionary<MethodBase, int> BoundCounts = new Dictionary<MethodBase, int>();

        public static void Initialize()
        {
            ResizeStaticArray(typeof(NotesManager), "_instance");
            GameManager.SelectMusicID = Grow(GameManager.SelectMusicID);
            GameManager.SelectDifficultyID = Grow(GameManager.SelectDifficultyID);
            GameManager.RandomSeed = Grow(GameManager.RandomSeed);
        }

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            Initialize();
            PatchPostfix(harmony, AccessTools.Constructor(typeof(UserDataManager)), nameof(UserManagerCreated));
            PatchPostfix(harmony, AccessTools.Constructor(typeof(GamePlayManager)), nameof(ScoreManagerCreated));
            var logType = AccessTools.Inner(typeof(GamePlayManager), "ScoreLogClass");
            PatchPostfix(harmony, AccessTools.Constructor(logType), nameof(ScoreLogCreated));

            var singleBoundMethods = new[] { "GetPlayerNum", "GetPlayerIgnoreNpcNum", "GetPlayerIgnoreNpcNumWithoutTrial", "GetPlayerIgnoreNpcNumWithoutSpecialPlay", "GetVsAchieve", "GetGhostAchieve", "CheckSyncResult" };
            foreach (var name in singleBoundMethods)
                PatchBounds(harmony, AccessTools.Method(typeof(GamePlayManager), name), 1);
            PatchBounds(harmony, AccessTools.Method(typeof(GamePlayManager), "SetSyncResult"), 2);
            PatchBounds(harmony, AccessTools.Method(typeof(GamePlayManager), "PlayLastUpdate"), 5);
            PatchBounds(harmony, AccessTools.Method(typeof(GamePlayManager), "Initialize"), 1);
            PatchBounds(harmony, AccessTools.Method(typeof(GameProcess), "UpdateNotes"), 1);
            PatchBounds(harmony, AccessTools.Method(typeof(GameManager), "Clear"), 1);
            PatchBounds(harmony, AccessTools.Method(typeof(GameManager), "UpdateRandom"), 1);
            PatchPostfix(harmony, AccessTools.Method(typeof(GameManager), "Clear"), nameof(ClearRemotePlayers));

            harmony.Patch(AccessTools.Method(typeof(GamePlayManager), "Initialize"),
                prefix: H(nameof(BeforeInitialize)), transpiler: H(nameof(RemoteIndices)));
            harmony.Patch(AccessTools.Method(typeof(GamePlayManager), "PlayLastUpdate"), transpiler: H(nameof(RemoteIndices)));
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnUpdate"), transpiler: H(nameof(RemoteIndices)));
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "IsTrackSkip"), transpiler: H(nameof(RemoteIndices)));
            harmony.Patch(AccessTools.Method(typeof(ResultProcess), "OnStart"), transpiler: H(nameof(ResultSlots)));
            PatchPostfix(harmony, AccessTools.Method(typeof(GameScoreList), "Initialize"), nameof(ScoreInitialized));
            harmony.Patch(AccessTools.Method(typeof(MusicSelectProcess), "UpdateChangeInfo"), prefix: H(nameof(UpdateDifficulties)));
            var roomSummary = H(nameof(RoomSummary));
            roomSummary.priority = Priority.Last;
            harmony.Patch(AccessTools.Method(typeof(MusicSelectProcess), "PartyExec"), postfix: roomSummary);
        }

        private static HarmonyMethod H(string name) { return new HarmonyMethod(typeof(FourPlayerMapping), name); }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, MethodBase method, string name)
        {
            if (method == null) throw new MissingMethodException("Missing mapping patch target " + name);
            harmony.Patch(method, postfix: H(name));
        }

        private static T[] Grow<T>(T[] source)
        {
            if (source.Length >= DataSlots) return source;
            var result = new T[DataSlots];
            Array.Copy(source, result, source.Length);
            return result;
        }

        private static void ResizeStaticArray(System.Type type, string name)
        {
            var field = AccessTools.Field(type, name);
            var source = (Array)field.GetValue(null);
            if (source.Length >= DataSlots) return;
            var result = Array.CreateInstance(field.FieldType.GetElementType(), DataSlots);
            Array.Copy(source, result, source.Length);
            field.SetValue(null, result);
        }

        private static void UserManagerCreated(UserDataManager __instance)
        {
            var field = AccessTools.Field(typeof(UserDataManager), "_userData");
            var users = Grow((UserData[])field.GetValue(__instance));
            for (int i = 0; i < users.Length; i++)
                if (users[i] == null) users[i] = new UserData();
            field.SetValue(__instance, users);
        }

        private static void ScoreManagerCreated(GamePlayManager __instance)
        {
            foreach (var name in new[] { "_nowAchiveDiff", "_nowRank", "_debugGameScoreLists" })
            {
                var field = AccessTools.Field(typeof(GamePlayManager), name);
                var source = (Array)field.GetValue(__instance);
                var result = Array.CreateInstance(field.FieldType.GetElementType(), DataSlots);
                Array.Copy(source, result, source.Length);
                field.SetValue(__instance, result);
            }
        }

        private static void ScoreLogCreated(object __instance)
        {
            var field = AccessTools.Field(__instance.GetType(), "_score");
            var scores = Grow((GameScoreList[])field.GetValue(__instance));
            for (int i = 0; i < scores.Length; i++)
                if (scores[i] == null) scores[i] = new GameScoreList(i);
            field.SetValue(__instance, scores);
        }

        // Public, side-effect-free slot planner is also used by the regression harness.
        public static Dictionary<uint, int> PlanSlots(uint localMachine, IEnumerable<uint> members)
        {
            var unique = members.Distinct().OrderBy(id => id).ToArray();
            if (unique.Length > 4) throw new InvalidOperationException("The room contains more than four machines.");
            if (!unique.Contains(localMachine)) throw new InvalidOperationException("The local machine is missing from the room.");
            var result = new Dictionary<uint, int>();
            int slot = 2;
            foreach (uint id in unique)
                result.Add(id, id == localMachine ? 0 : slot++);
            return result;
        }

        private static void BeforeInitialize(bool partyPlay)
        {
            Initialize();
            UserManagerCreated(Singleton<UserDataManager>.Instance);
            ScoreManagerCreated(Singleton<GamePlayManager>.Instance);
            ClearRemotePlayers();
            if (!partyPlay) return;
            if (Singleton<UserDataManager>.Instance.GetUserData(1).IsEntry)
                throw new InvalidOperationException("Four-machine mode requires one player on side 1P per computer.");
            var members = Manager.Party.Party.Party.Get().GetPartyMemberInfo().GetJoinMembers().ToArray();
            uint local = FutariExt.MyStubIP();
            var plan = PlanSlots(local, members.Select(member => member.IpAddress));
            foreach (uint id in plan.Keys.OrderBy(id => id))
            {
                if (id != local) RemoteSlots[id] = plan[id];
            }
            foreach (var member in members)
                if (member.Entrys == null || member.Entrys.Length != 2 || !member.Entrys[0] || member.Entrys[1])
                    throw new InvalidOperationException("A four-machine room received an invalid player layout.");
            for (int side = 0; side < 2; side++)
                GameManager.SelectGhostID[side] = GhostManager.GhostTarget.End;
        }

        private static void ClearRemotePlayers()
        {
            RemoteSlots.Clear();
            lastDifficultyState = null;
            for (int slot = 2; slot < DataSlots; slot++)
            {
                var user = Singleton<UserDataManager>.Instance.GetUserData(slot);
                if (user != null) user.SetEntry(false);
            }
        }

        private static MechaInfo CaptureMecha(MechaInfo member)
        {
            currentMachine = member.IpAddress;
            return member;
        }

        private static MemberPlayInfo CapturePlay(MemberPlayInfo member)
        {
            currentMachine = member.IpAddress;
            return member;
        }

        private static int RemoteSide(int side)
        {
            // Side 2P is intentionally inactive, and remains outside all remote player slots.
            if (side == 1) return 1;
            int slot;
            if (side != 0 || !RemoteSlots.TryGetValue(currentMachine, out slot))
                throw new InvalidOperationException("Received play data from an unassigned machine.");
            return slot;
        }

        private static void ScoreInitialized(GameScoreList __instance, int monitorIndex, bool isParty)
        {
            if (!isParty || monitorIndex == 1) return;
            // PlayerIndex also selects local sound output in the game's life logic.
            // Keep the local side identity and give each displayed remote a distinct tie-break index.
            AccessTools.Property(typeof(GameScoreList), "PlayerIndex").SetValue(__instance, monitorIndex, null);
        }

        private static bool LoadsLocal(CodeInstruction instruction)
        {
            var op = instruction.opcode;
            return op == OpCodes.Ldloc || op == OpCodes.Ldloc_S || op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3;
        }

        public static IEnumerable<CodeInstruction> RemoteIndices(IEnumerable<CodeInstruction> source, MethodBase __originalMethod)
        {
            var code = source.Select(i => new CodeInstruction(i)).ToList();
            int captureCount = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var method = code[i].operand as MethodInfo;
                if (method == null || method.Name != "get_Current") continue;
                string capture = method.ReturnType == typeof(MechaInfo) ? nameof(CaptureMecha) : method.ReturnType == typeof(MemberPlayInfo) ? nameof(CapturePlay) : null;
                if (capture == null) continue;
                code.Insert(++i, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FourPlayerMapping), capture)));
                captureCount++;
            }
            int replacements = 0;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                if (code[i + 2].opcode != OpCodes.Add) continue;
                if (LoadsLocal(code[i]) && code[i + 1].opcode == OpCodes.Ldc_I4_2)
                {
                    code[i + 1].opcode = OpCodes.Nop;
                    code[i + 1].operand = null;
                }
                else if (code[i].opcode == OpCodes.Ldc_I4_2 && LoadsLocal(code[i + 1]))
                {
                    code[i].opcode = OpCodes.Nop;
                    code[i].operand = null;
                }
                else continue;
                code[i + 2].opcode = OpCodes.Call;
                code[i + 2].operand = AccessTools.Method(typeof(FourPlayerMapping), nameof(RemoteSide));
                replacements++;
            }
            int expected = __originalMethod.DeclaringType == typeof(GameProcess) && __originalMethod.Name == "OnUpdate" ? 2 : 1;
            if (replacements != expected || captureCount != expected)
                throw new InvalidOperationException("Unsupported game IL for remote mapping: " + __originalMethod + " captures=" + captureCount + " indices=" + replacements);
            return code;
        }

        private static bool IsLessBranch(OpCode opcode)
        {
            return opcode == OpCodes.Blt || opcode == OpCodes.Blt_S || opcode == OpCodes.Blt_Un || opcode == OpCodes.Blt_Un_S;
        }

        private static void PatchBounds(HarmonyLib.Harmony harmony, MethodBase method, int count)
        {
            if (method == null) throw new MissingMethodException("Missing player loop target");
            BoundCounts[method] = count;
            harmony.Patch(method, transpiler: H(nameof(PlayerBounds)));
        }

        public static IEnumerable<CodeInstruction> PlayerBounds(IEnumerable<CodeInstruction> source, MethodBase __originalMethod)
        {
            var code = source.Select(i => new CodeInstruction(i)).ToList();
            int count = 0;
            for (int i = 0; i + 1 < code.Count; i++)
                if (code[i].opcode == OpCodes.Ldc_I4_4 && IsLessBranch(code[i + 1].opcode))
                {
                    code[i].opcode = OpCodes.Ldc_I4_5;
                    count++;
                }
            if (count != BoundCounts[__originalMethod])
                throw new InvalidOperationException("Unsupported player loop IL: " + __originalMethod + " matches=" + count);
            return code;
        }

        public static IEnumerable<CodeInstruction> ResultSlots(IEnumerable<CodeInstruction> source)
        {
            var code = source.Select(i => new CodeInstruction(i)).ToList();
            int arrays = 0;
            int loops = 0;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ldc_I4_4) continue;
                if (code[i + 1].opcode == OpCodes.Newarr)
                {
                    var element = code[i + 1].operand as System.Type;
                    if (element == typeof(UserData) || element == typeof(Manager.UserDatas.UserScore) || element == typeof(GameScoreList) || element == typeof(Datas.DebugData.DebugGameScoreListData))
                    {
                        code[i].opcode = OpCodes.Ldc_I4_5;
                        arrays++;
                    }
                }
                else if (IsLessBranch(code[i + 1].opcode))
                {
                    // Audited order: course tracks, player data, rival players, course tracks, result players.
                    if (loops == 1 || loops == 2 || loops == 4) code[i].opcode = OpCodes.Ldc_I4_5;
                    loops++;
                }
            }
            if (arrays != 4 || loops != 5)
                throw new InvalidOperationException("Unsupported result IL arrays=" + arrays + " loops=" + loops);
            return code;
        }

        private static bool UpdateDifficulties(MusicSelectProcess __instance)
        {
            var members = Manager.Party.Party.Party.Get().GetPartyMemberInfo().GetJoinMembersWithoutMe().OrderBy(member => member.IpAddress).ToArray();
            string state = string.Join(";", members.Select(member => member.IpAddress + ":" + member.FumenDifs[0]).ToArray());
            if (state == lastDifficultyState) return false;
            lastDifficultyState = state;
            var sequences = (MusicSelectProcess.SubSequence[])AccessTools.Field(typeof(MusicSelectProcess), "_currentPlayerSubSequence").GetValue(__instance);
            for (int side = 0; side < __instance.MonitorArray.Length; side++)
                if (sequences[side] == MusicSelectProcess.SubSequence.Menu && !__instance.IsPreparationCompletes[side])
                    __instance.MonitorArray[side].SetMenuReset();
            return false;
        }

        private static void RoomSummary(MusicSelectProcess __instance)
        {
            var members = Manager.Party.Party.Party.Get().GetPartyMemberInfo().GetJoinMembers().OrderBy(member => member.IpAddress).ToArray();
            if (members.Length < 2) return;
            string summary = "NyanLink 4P " + members.Length + "/4  " + string.Join(" | ", members.Select(member => member.UserNames[0] + " [" + ((MusicDifficultyID)member.FumenDifs[0]) + "]").ToArray());
            for (int side = 0; side < __instance.MonitorArray.Length; side++)
                if (__instance.IsEntry(side)) __instance.MonitorArray[side].SetSideMessage(summary);
        }
    }
}
