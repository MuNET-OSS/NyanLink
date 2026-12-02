using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor.Entry;
using Process;
using Process.Entry.State;
using UnityEngine;

namespace WorldLink
{
    // Explicitly enabled per machine by a local marker. No socket, HTTP server,
    // arbitrary code/path command, or card credential is exposed by this bridge.
    public static class LocalTestControl
    {
        #pragma warning disable 0649 // Populated by Unity JsonUtility, not C# field assignments.
        [Serializable] private sealed class Command
        {
            public string id;
            public string action;
            public string state;
            public int mode;
            public int button;
        }
        #pragma warning restore 0649
        [Serializable] private sealed class Status
        {
            public string utc;
            public string lastId;
            public string result;
            public string entryState;
            public int entryMode;
            public bool readerPolling;
            public string readerResult;
            public bool foreground;
            public bool playerEntered;
            public string playerName;
            public bool musicSelect;
            public bool gameplay;
        }
        private static readonly FieldInfo EntryMonitors = AccessTools.Field(typeof(EntryProcess), "_monitors");
        private static readonly FieldInfo EntryContext = AccessTools.Field(typeof(EntryProcess), "_context");
        private static readonly string DirectoryPath = Path.GetFullPath(Path.Combine("UserData", "WorldLinkControl"));
        private static EntryProcess entry;
        private static bool gameplay;
        private static float nextPoll;
        private static int buttonFrame = -1;
        private static int buttonIndex = -1;
        private static string lastId = "";
        private static string result = "ready";
        private static volatile bool scanning;
        private static volatile bool stopping;
        private static bool reportedError;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(EntryProcess), "OnStart"), postfix: H(nameof(EntryBegin)));
            harmony.Patch(AccessTools.Method(typeof(EntryProcess), "OnRelease"), prefix: H(nameof(EntryEnd)));
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnStart"), prefix: H(nameof(GameBegin)));
            harmony.Patch(AccessTools.Method(typeof(GameProcess), "OnRelease"), postfix: H(nameof(GameEnd)));
            foreach (var method in new[] { "GetButtonDown", "GetButtonPush" })
                harmony.Patch(AccessTools.Method(typeof(InputManager), method, new[] { typeof(int), typeof(InputManager.ButtonSetting) }), postfix: H(nameof(Button)));
            // Commands left by a previous run are never replayed after restart.
            string commandPath = Path.Combine(DirectoryPath, "command.json");
            try { if (File.Exists(commandPath)) File.Delete(commandPath); }
            catch (IOException) { result = "stale command could not be cleared"; stopping = true; }
            catch (UnauthorizedAccessException) { result = "local control directory is not writable"; stopping = true; }
        }
        private static HarmonyMethod H(string name) { return new HarmonyMethod(typeof(LocalTestControl), name); }
        private static void EntryBegin(EntryProcess __instance) { entry = __instance; }
        private static void EntryEnd(EntryProcess __instance) { if (ReferenceEquals(entry, __instance)) entry = null; }
        private static void GameBegin() { gameplay = true; buttonFrame = -1; }
        private static void GameEnd() { gameplay = false; }
        private static void Button(int monitorId, InputManager.ButtonSetting button, ref bool __result)
        {
            if (!gameplay && monitorId == 0 && Time.frameCount == buttonFrame && (int)button == buttonIndex) __result = true;
        }
        private static bool Foreground()
        {
            uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        public static void Update()
        {
            if (Time.unscaledTime < nextPoll || stopping) return;
            nextPoll = Time.unscaledTime + .25f;
            if (!File.Exists(Path.Combine(DirectoryPath, "enabled.flag"))) return;
            try
            {
                string commandPath = Path.Combine(DirectoryPath, "command.json");
                if (File.Exists(commandPath))
                {
                    Command command;
                    using (var stream = new FileStream(commandPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (stream.Length > 2048) throw new InvalidDataException("Command is too large.");
                        using (var reader = new StreamReader(stream)) command = JsonUtility.FromJson<Command>(reader.ReadToEnd());
                    }
                    File.Delete(commandPath);
                    if (command == null || string.IsNullOrEmpty(command.id) || command.id.Length > 80 || command.id == lastId)
                        throw new InvalidDataException("Invalid or duplicate command.");
                    lastId = command.id;
                    Execute(command);
                }
                SaveStatus();
            }
            catch (Exception error)
            {
                result = "error: " + error.GetType().Name + ": " + error.Message;
                if (!reportedError) MelonLoader.MelonLogger.Warning("[NyanLink LocalControl] " + result);
                reportedError = true;
                try { SaveStatus(); } catch { }
            }
        }

        private static void Execute(Command command)
        {
            reportedError = false;
            if (command.action == "status") { result = "status updated"; return; }
            if (command.action == "screenshot")
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(DirectoryPath, "view.png"));
                result = "screenshot requested"; return;
            }
            if (command.action == "scan")
            {
                var reader = SingletonStateMachine<AmManager, AmManager.EState>.Instance.AimeReader;
                if (gameplay || scanning || !Foreground() || reader == null || !reader.EnableFlag || !reader.IsPollingState())
                    throw new InvalidOperationException("Card scan requires the foreground game to be waiting for a card.");
                scanning = true;
                new Thread(delegate()
                {
                    try
                    {
                        keybd_event(0x0D, 0, 0, UIntPtr.Zero);
                        for (int i = 0; i < 15 && !stopping && Foreground(); i++) Thread.Sleep(100);
                    }
                    finally { keybd_event(0x0D, 0, 2, UIntPtr.Zero); scanning = false; }
                }) { IsBackground = true, Name = "WorldLinkCardKey" }.Start();
                result = "one card scan requested"; return;
            }
            if (command.action == "button")
            {
                if (gameplay || command.button < 1 || command.button > 8) throw new InvalidOperationException("Only menu buttons 1-8 are supported.");
                buttonIndex = command.button - 1; buttonFrame = Time.frameCount + 1;
                result = "one 1P menu button requested"; return;
            }
            if (command.action == "entry-yes")
            {
                if (entry == null) throw new InvalidOperationException("Entry screen is not active.");
                StateType state; int mode; ReadEntryPhase(out state, out mode);
                if (command.state != state.ToString() || command.mode != mode)
                    throw new InvalidOperationException("Entry screen changed; inspect it before confirming.");
                var monitors = EntryMonitors.GetValue(entry) as List<EntryMonitor>;
                if (monitors == null || monitors.Count < 1) throw new InvalidOperationException("1P entry monitor unavailable.");
                monitors[0].ResponseYes();
                result = command.action + " requested for 1P"; return;
            }
            throw new InvalidDataException("Unknown local control action.");
        }

        private static void ReadEntryPhase(out StateType state, out int mode)
        {
            var context = EntryContext.GetValue(entry) as ContextEntry;
            if (context == null) throw new InvalidOperationException("Entry context unavailable.");
            StateEntry current;
            context.GetCurrentStateObj(out state, out current);
            mode = ReadEntryMode(current);
        }

        // Some native states leave GetProcMode() at -1 even while switching
        // confirmation dialogs. Read their actual ProcEnum to reject stale replies.
        internal static int ReadEntryMode(StateEntry current)
        {
            if (current == null) return -1;
            var field = AccessTools.Field(current.GetType(), "_mode");
            var value = field == null ? null : field.GetValue(current);
            var property = value == null ? null : AccessTools.Property(value.GetType(), "Mode");
            return property == null ? current.GetProcMode() : Convert.ToInt32(property.GetValue(value, null));
        }

        private static void SaveStatus()
        {
            var status = new Status { utc = DateTime.UtcNow.ToString("o"), lastId = lastId, result = result, entryState = "none",
                entryMode = -1, foreground = Foreground(), gameplay = gameplay, musicSelect = ReadyInfoOverlay.Current != null };
            if (entry != null)
            {
                StateType state; int mode; ReadEntryPhase(out state, out mode);
                status.entryState = state.ToString(); status.entryMode = mode;
            }
            var user = Singleton<UserDataManager>.Instance.GetUserData(0);
            if (user != null) { status.playerEntered = user.IsEntry; status.playerName = user.Detail.UserName; }
            var reader = SingletonStateMachine<AmManager, AmManager.EState>.Instance.AimeReader;
            if (reader != null) { status.readerPolling = reader.IsPollingState(); status.readerResult = reader.GetResult().ToString(); }
            string path = Path.Combine(DirectoryPath, "status.json");
            File.WriteAllText(path + ".tmp", JsonUtility.ToJson(status, true));
            if (File.Exists(path)) File.Delete(path);
            File.Move(path + ".tmp", path);
        }
        public static void Shutdown() { stopping = true; buttonFrame = -1; entry = null; }
    }
}
