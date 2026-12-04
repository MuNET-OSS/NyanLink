using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using WorldLink;

internal static class LiveScoreChecks
{
    private static int checks;
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
        System.Console.WriteLine("PASS " + message);
    }

    private static LiveScoreSample Row(int slot, decimal value = 60.1234m, int rank = 2)
    {
        return new LiveScoreSample { Slot = slot, Name = "Player" + slot, Achievement = value, Rank = rank, Connected = true };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        System.Console.WriteLine("Assembly: " + typeof(LiveScoreModel).Assembly.Location);
        var model = new LiveScoreModel();
        Check(!model.Active && model.Rows.Length == 0, "HUD model starts inactive without prior scores");
        model.Publish(new[] { Row(0) });
        Check(model.Rows.Length == 0, "inactive model ignores a late score publish");
        model.BeginTrack(false);
        model.Publish(new[] { Row(0) });
        Check(!model.Active && model.Rows.Length == 0, "solo track never enables the party model");
        model.BeginTrack(true);
        Check(model.Active && model.Rows.Length == 0, "party track begins with an empty current-track snapshot");

        var supplied = new[] { Row(4, 90.9876m, 1), Row(1, 100m, 1), null, Row(0, 45.1234m, 3),
            Row(-1), Row(3, 0m, 4), Row(5), Row(2, 60m, 2) };
        model.Publish(supplied);
        var stableSnapshot = model.Rows;
        for (int i = 0; i < 10000; i++) model.Publish(supplied);
        Check(ReferenceEquals(stableSnapshot, model.Rows), "10000 unchanged updates reuse the published snapshot");
        Check(model.Rows.Select(row => row.Slot).SequenceEqual(new[] { 0, 2, 3, 4 }),
            "unordered inputs retain four stable gameplay slots and discard 2P and invalid slots");
        Check(model.Rows.Select(row => row.Achievement).SequenceEqual(new[] { 45.1234m, 60m, 0m, 90.9876m }),
            "all four achievements preserve exact decimal game values");
        Check(model.Rows.Select(row => row.Rank).SequenceEqual(new[] { 3, 2, 4, 1 }),
            "ranks remain attached to player slots rather than sorting players by rank");
        supplied[0].Name = "Mutated";
        supplied[0].Achievement = 0m;
        supplied[0].Rank = 4;
        supplied[0].Connected = false;
        supplied[0].Slot = 0;
        supplied[3] = Row(0, 999m);
        Check(model.Rows[3].Slot == 4 && model.Rows[3].Name == "Player4" && model.Rows[3].Achievement == 90.9876m &&
            model.Rows[3].Rank == 1 && model.Rows[3].Connected && model.Rows[0].Achievement == 45.1234m,
            "mutating source rows and array after Publish cannot alter the displayed snapshot");

        model.Publish(new[] { Row(4, 20m, 4), Row(3, 100m, 1), Row(2, 60m, 2), Row(0, 59m, 3) });
        Check(model.Rows.Select(row => row.Slot).SequenceEqual(new[] { 0, 2, 3, 4 }) && model.Rows[3].Achievement == 20m &&
            model.Rows[3].Rank == 4 && model.Rows[2].Achievement == 100m && model.Rows[2].Rank == 1,
            "rank changes and real score decreases update immediately without reordering identities");
        model.Publish(new[] { Row(0, -1.2345m), Row(2, 101.4321m), Row(3, 0m), Row(4, 999.9999m) });
        Check(model.Rows.Select(row => row.Achievement).SequenceEqual(new[] { -1.2345m, 101.4321m, 0m, 999.9999m }),
            "model does not clamp, smooth, or invent achievement progression");
        var lastGood = model.Rows;
        bool duplicateRejected = false;
        try { model.Publish(new[] { Row(0), Row(2), Row(2, 90m) }); }
        catch (ArgumentException) { duplicateRejected = true; }
        Check(duplicateRejected && ReferenceEquals(lastGood, model.Rows),
            "duplicate player slots are rejected atomically before replacing the last valid snapshot");
        model.Publish(new[] { Row(4), Row(0) });
        Check(model.Rows.Select(row => row.Slot).SequenceEqual(new[] { 0, 4 }),
            "a missing remote does not renumber the surviving player's stable slot");
        var disconnected = Row(4); disconnected.Connected = false;
        model.Publish(new[] { disconnected });
        Check(!model.Rows[0].Connected, "connection status is copied from the source instead of fabricated");
        model.Publish(null);
        Check(model.Active && model.Rows.Length == 0, "missing current data removes rows instead of retaining stale scores");

        model.Publish(new[] { new LiveScoreSample { Slot = 0, Name = null },
            new LiveScoreSample { Slot = 2, Name = "\r\n\t" },
            new LiveScoreSample { Slot = 3, Name = "测试\n玩家" },
            new LiveScoreSample { Slot = 4, Name = new string('X', 40) } });
        Check(model.Rows[0].Name == "PLAYER" && model.Rows[1].Name == "PLAYER" &&
            model.Rows[2].Name == "测试玩家" && model.Rows[3].Name.Length == 32,
            "names retain Unicode, remove control characters, and obey their display limit");
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Check(LiveScoreModel.FormatAchievement(0m) == "0.0000%" &&
                LiveScoreModel.FormatAchievement(60.1234m) == "60.1234%" &&
                LiveScoreModel.FormatAchievement(101m) == "101.0000%" &&
                LiveScoreModel.FormatAchievement(-1.2345m) == "-1.2345%",
                "achievement text uses exact four-decimal invariant formatting including zero and declines");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
        Check(Enumerable.Range(1, 4).Select(LiveScoreModel.FormatRank).SequenceEqual(new[] { "1st", "2nd", "3rd", "4th" }) &&
            LiveScoreModel.FormatRank(0) == "--" && LiveScoreModel.FormatRank(-1) == "--" && LiveScoreModel.FormatRank(5) == "--",
            "rank labels represent only valid received positions and leave unknown ranks unset");
        model.EndTrack();
        Check(!model.Active && model.Rows.Length == 0, "track end hides and clears all score rows");
        model.Publish(new[] { Row(0, 88m) });
        Check(model.Rows.Length == 0, "late publication after track end cannot restore old scores");
        model.BeginTrack(true);
        model.Publish(new[] { Row(0, 99m), Row(2, 50m) });
        model.BeginTrack(true);
        Check(model.Active && model.Rows.Length == 0, "replaying the same track starts empty even without a song ID change");
        model.Publish(new[] { Row(0, 1m), Row(4, 2m) });
        Check(model.Rows[0].Achievement == 1m && model.Rows[1].Achievement == 2m,
            "new track accepts low initial scores instead of preserving previous highs");
        model.BeginTrack(false);
        Check(!model.Active && model.Rows.Length == 0, "switching from party to solo clears every previous party score");
        model.EndTrack(); model.EndTrack();
        Check(!model.Active && model.Rows.Length == 0, "repeated reset is safe and stays hidden");

        CheckAdapterLifecycle();
        CheckViewportClipping();
        System.Console.WriteLine("LIVE SCORE CHECKS PASSED " + checks);
        System.Console.WriteLine("Scope: actual managed model and hidden lifecycle adapter; no Unity-native drawing execution.");
    }

    private static void CheckAdapterLifecycle()
    {
        Type overlay = typeof(LiveScoreOverlay);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var displayModel = (LiveScoreModel)overlay.GetField("Model", flags).GetValue(null);
        FieldInfo owner = overlay.GetField("owner", flags);
        FieldInfo visible = overlay.GetField("visible", flags);
        object current = FormatterServices.GetUninitializedObject(owner.FieldType);
        object stale = FormatterServices.GetUninitializedObject(owner.FieldType);
        LiveScoreOverlay.Reset();
        Check(!displayModel.Active && displayModel.Rows.Length == 0 && !(bool)visible.GetValue(null),
            "reset adapter is hidden with no current track data");
        owner.SetValue(null, current);
        visible.SetValue(null, true);
        displayModel.BeginTrack(true);
        displayModel.Publish(new[] { Row(0), Row(2) });
        overlay.GetMethod("End", flags).Invoke(null, new[] { stale });
        Check(displayModel.Active && displayModel.Rows.Length == 2 && (bool)visible.GetValue(null),
            "release from an old game-process instance cannot hide the current track");
        overlay.GetMethod("Update", flags).Invoke(null, new[] { stale });
        Check(displayModel.Active && displayModel.Rows.Length == 2,
            "updates from an old game-process instance cannot publish into the current HUD");
        overlay.GetMethod("End", flags).Invoke(null, new[] { current });
        Check(!displayModel.Active && displayModel.Rows.Length == 0 && owner.GetValue(null) == null && !(bool)visible.GetValue(null),
            "current game-process release clears owner, visibility, and all score data");
        LiveScoreOverlay.Reset();
        Check(!displayModel.Active && displayModel.Rows.Length == 0, "game reset remains safe after normal process release");
    }

    private static bool Clip(UnityEngine.Rect input, out UnityEngine.Rect output)
    {
        Type viewport = typeof(LiveScoreModel).Assembly.GetType("WorldLink.LiveScoreViewport", true);
        object[] args = { input, 1920, 1080, default(UnityEngine.Rect) };
        bool result = (bool)viewport.GetMethod("TryClip", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
        output = (UnityEngine.Rect)args[3];
        return result;
    }

    private static void CheckViewportClipping()
    {
        UnityEngine.Rect output;
        Check(Clip(new UnityEngine.Rect(100, 200, 500, 600), out output) && output.x == 100 && output.y == 200 &&
            output.width == 500 && output.height == 600, "viewport clipping preserves an intact visible play area");
        Check(Clip(new UnityEngine.Rect(-100, -200, 500, 600), out output) && output.x == 0 && output.y == 0 &&
            output.width == 400 && output.height == 400, "viewport clips negative monitor coordinates to screen origin");
        Check(Clip(new UnityEngine.Rect(1800, 1000, 500, 600), out output) && output.x == 1800 && output.y == 1000 &&
            output.width == 120 && output.height == 80, "viewport clips monitor overflow at right and bottom edges");
        Check(!Clip(new UnityEngine.Rect(2000, 0, 20, 20), out output) &&
            !Clip(new UnityEngine.Rect(0, -100, 20, 20), out output), "fully off-screen monitor rectangles are rejected");
        Check(!Clip(new UnityEngine.Rect(0, 0, 0, 20), out output) &&
            !Clip(new UnityEngine.Rect(0, 0, -10, 20), out output) &&
            !Clip(new UnityEngine.Rect(0, 0, 10, 0), out output), "zero and reversed monitor dimensions are rejected");
        Check(!Clip(new UnityEngine.Rect(float.NaN, 0, 20, 20), out output) &&
            !Clip(new UnityEngine.Rect(0, float.PositiveInfinity, 20, 20), out output) &&
            !Clip(new UnityEngine.Rect(0, 0, float.NegativeInfinity, 20), out output),
            "nonfinite monitor coordinates never reach HUD layout");
        Check(!Clip(new UnityEngine.Rect(0, 0, 0.5f, 20), out output) &&
            Clip(new UnityEngine.Rect(0, 0, 1, 1), out output), "viewport requires at least a one-pixel visible area");
    }

    public static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            Assembly existing = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == name);
            if (existing != null) return existing;
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            foreach (string directory in new[] { "bin", "testrefs", "refs" })
            {
                string file = Path.Combine(root, directory, name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        try { Run(); return 0; }
        catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }
}
