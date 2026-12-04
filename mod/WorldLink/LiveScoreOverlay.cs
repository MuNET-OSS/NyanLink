using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Process;

namespace WorldLink
{
    public static class LiveScoreOverlay
    {
        private static readonly LiveScoreModel Model = new LiveScoreModel();
        private static readonly int[] Slots = { 0, 2, 3, 4 };
        private static readonly FieldInfo SequenceField = AccessTools.Field(typeof(GameProcess), "_sequence");
        private static GameProcess owner;
        private static LiveScoreCanvasRenderer renderer;
        private static bool visible;
        private static bool faultReported;
        private static readonly List<LiveScoreSample> Samples = new List<LiveScoreSample>(4);
        private static readonly LiveScoreSample[] SlotSamples = { new LiveScoreSample(), new LiveScoreSample(), new LiveScoreSample(), new LiveScoreSample() };

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            if (SequenceField == null) throw new MissingFieldException("GameProcess._sequence");
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnStart"), postfix: H(nameof(Begin)));
            var update = H(nameof(Update));
            update.priority = Priority.Last;
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnUpdate"), postfix: update);
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnRelease"), prefix: H(nameof(End)));
            harmony.Patch(AccessTools.Method(typeof(GameManager), "Clear"), postfix: H(nameof(Reset)));
        }

        private static HarmonyMethod H(string name) { return new HarmonyMethod(typeof(LiveScoreOverlay), name); }

        private static void Begin(GameProcess __instance)
        {
            Reset();
            owner = __instance;
            try
            {
                var party = Manager.Party.Party.Party.Get();
                Model.BeginTrack(party != null && party.IsJoinAndActive());
            }
            catch (Exception error) { ReportFault(error); }
        }

        private static void Update(GameProcess __instance)
        {
            if (!ReferenceEquals(owner, __instance) || !Model.Active) return;
            try
            {
                // Actual game sequence: Start=2, StartWait=3, Play=4, PlayEnd=5.
                int sequence = Convert.ToInt32(SequenceField.GetValue(__instance));
                visible = sequence >= 2 && sequence <= 5;
                if (!visible) { if (renderer != null) renderer.Hide(); return; }
                var manager = Singleton<GamePlayManager>.Instance;
                var users = Singleton<UserDataManager>.Instance;
                Samples.Clear();
                for (int index = 0; index < Slots.Length; index++)
                {
                    int slot = Slots[index];
                    var user = users.GetUserData(slot);
                    var score = manager.GetGameScore(slot);
                    if (user == null || !user.IsEntry || score == null || !score.IsEnable || !score.IsHuman() || score.IsTrial()) continue;
                    var sample = SlotSamples[index];
                    sample.Slot = slot; sample.Name = score.UserName;
                    sample.Achievement = score.GetAchivement(); sample.Rank = score.VsRank <= 4 ? (int)score.VsRank : 0; sample.Connected = true;
                    Samples.Add(sample);
                }
                Model.Publish(Samples);
                visible = Model.Rows.Length >= 2;
                if (visible)
                {
                    if (renderer == null) renderer = new LiveScoreCanvasRenderer(owner);
                    renderer.Show(Model.Rows);
                }
                else if (renderer != null) renderer.Hide();
            }
            catch (Exception error) { ReportFault(error); }
        }

        private static void End(GameProcess __instance)
        {
            if (ReferenceEquals(owner, __instance)) Reset();
        }

        private static void ReleaseRenderer()
        {
            var previous = renderer;
            renderer = null;
            if (previous != null)
            {
                try { previous.Release(); }
                catch (Exception error) { MelonLoader.MelonLogger.Warning("[NyanLink HUD] Cleanup: " + error.Message); }
            }
        }

        public static void Reset()
        {
            owner = null;
            visible = false;
            faultReported = false;
            Model.EndTrack();
            ReleaseRenderer();
        }

        private static void ReportFault(Exception error)
        {
            visible = false;
            Model.EndTrack();
            ReleaseRenderer();
            if (faultReported) return;
            faultReported = true;
            MelonLoader.MelonLogger.Warning("[NyanLink HUD] Display disabled for this track: " + error.GetType().Name + ": " + error.Message);
        }
    }
}
