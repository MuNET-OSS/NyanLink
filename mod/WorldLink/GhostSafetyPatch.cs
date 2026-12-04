using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Manager.MaiStudio;
using MelonLoader;

namespace WorldLink
{
    /// <summary>
    /// Keeps the original downloaded ghosts and skips NPC generation when the
    /// boss chart needed by RestoreGhost is absent from the loaded data packs.
    /// </summary>
    public static class GhostSafetyPatch
    {
        public static void Apply(HarmonyLib.Harmony harmony)
        {
            MethodInfo target = AccessTools.Method(typeof(Process.PlInformationProcess),
                "RestoreGhost", new[] { typeof(int) });
            if (target == null)
                throw new MissingMethodException("PlInformationProcess.RestoreGhost(int)");

            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(GhostSafetyPatch),
                nameof(GuardNpcGeneration)));
        }

        internal static IEnumerable<CodeInstruction> GuardNpcGeneration(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            MethodInfo createScore = AccessTools.Method(typeof(NotesListManager), "CreateScore");
            MethodInfo shuffleGhosts = AccessTools.Method(typeof(GhostManager), "GhostRandomSet");
            MethodInfo notesManager = AccessTools.PropertyGetter(typeof(Singleton<NotesListManager>), "Instance");

            int[] creationSites = code.Select((instruction, index) => new { instruction, index })
                .Where(item => item.instruction.Calls(createScore))
                .Select(item => item.index).ToArray();
            int[] shuffleSites = code.Select((instruction, index) => new { instruction, index })
                .Where(item => item.instruction.Calls(shuffleGhosts))
                .Select(item => item.index).ToArray();

            if (creationSites.Length != 1 || shuffleSites.Length != 1)
                throw new InvalidOperationException("Unsupported RestoreGhost body: NPC block markers changed.");

            int start = creationSites[0] - 1;
            int end = shuffleSites[0] - 1;
            if (start < 0 || end <= start || !code[start].Calls(notesManager) ||
                !IsLocalLoad(code[end]))
                throw new InvalidOperationException("Unsupported RestoreGhost body: unsafe NPC branch boundary.");

            Label skipNpc = generator.DefineLabel();
            code[end].labels.Add(skipNpc);
            var loadPlayer = new CodeInstruction(OpCodes.Ldarg_1);
            loadPlayer.labels.AddRange(code[start].labels);
            loadPlayer.blocks.AddRange(code[start].blocks);
            code[start].labels.Clear();
            code[start].blocks.Clear();
            code.InsertRange(start, new[]
            {
                loadPlayer,
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GhostSafetyPatch),
                    nameof(CanGenerateNpcGhosts))),
                new CodeInstruction(OpCodes.Brfalse, skipNpc)
            });
            return code;
        }

        private static bool IsLocalLoad(CodeInstruction instruction)
        {
            OpCode opcode = instruction.opcode;
            return opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S ||
                opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Ldloc_1 ||
                opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Ldloc_3;
        }

        internal static bool CanGenerateNpcGhosts(int playerIndex)
        {
            UserData user = Singleton<UserDataManager>.Instance.GetUserData(playerIndex);
            if (user == null || user.RatingList == null || user.RatingList.Udemae == null)
            {
                MelonLogger.Warning("[NyanLink] Skipped NPC ghost generation: player rating data is unavailable.");
                return false;
            }

            int bossId = Manager.UserDatas.UserUdemae.GetRateToUdemaeID(
                user.RatingList.Udemae.ClassValue).GetNpcParamBoss();
            DataManager data = Singleton<DataManager>.Instance;
            UdemaeBossData boss = data.GetUdemaeBoss(bossId);
            MusicData primaryMusic = boss?.music == null ? null : data.GetMusic(boss.music.id);
            UdemaeBossData fallbackBoss = null;
            MusicData fallbackMusic = null;
            if (boss != null && primaryMusic == null)
            {
                fallbackBoss = data.GetUdemaeBoss(Math.Max(bossId - 1, 0));
                if (fallbackBoss?.music != null)
                    fallbackMusic = data.GetMusic(fallbackBoss.music.id);
            }

            bool available = HasNpcSource(boss, primaryMusic, fallbackBoss, fallbackMusic);
            if (!available)
            {
                MelonLogger.Warning("[NyanLink] Skipped NPC ghost generation: boss " + bossId +
                    " has no usable primary or fallback chart. Downloaded ghosts are retained.");
            }
            return available;
        }

        internal static bool HasNpcSource(UdemaeBossData boss, MusicData primaryMusic,
            UdemaeBossData fallbackBoss, MusicData fallbackMusic)
        {
            if (boss?.music == null || boss.difficulty == null)
                return false;

            // RestoreGhost retains the original difficulty even when it falls
            // back to the preceding boss. Validate precisely that access.
            MusicData music = primaryMusic ?? fallbackMusic;
            UdemaeBossData chosenBoss = primaryMusic == null ? fallbackBoss : boss;
            int difficulty = boss.difficulty.id;
            if (chosenBoss?.music == null || chosenBoss.daniId == null || music?.notesData == null ||
                difficulty < 0 || difficulty >= music.notesData.Count)
                return false;

            Notes notes = music.notesData[difficulty];
            return notes != null && notes.isEnable;
        }
    }
}
