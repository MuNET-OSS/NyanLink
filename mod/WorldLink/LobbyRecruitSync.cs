using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Manager.Party.Party;
using PartyLink;
using UnityEngine;

namespace WorldLink
{
    // The HTTP worker owns only text. Game objects, JSON decoding and Packet's shared
    // serialization buffers are accessed exclusively by the Client.Update thread.
    internal sealed class LobbySnapshotMailbox
    {
        private readonly object gate = new object();
        private readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;
        private string pending;
        private bool closed;

        public bool Publish(string text)
        {
            if (text == null) return false; // Failure is not an empty, successful snapshot.
            lock (gate)
            {
                if (closed) return false;
                pending = text; // Bounded: replace an unconsumed snapshot with the newest one.
                return true;
            }
        }

        public bool TryTake(out string text)
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThread)
                throw new InvalidOperationException("Lobby snapshots must be consumed on the game thread.");
            lock (gate)
            {
                text = pending;
                pending = null;
                return !closed && text != null;
            }
        }

        public bool WaitForPoll(int milliseconds)
        {
            lock (gate)
            {
                if (!closed) System.Threading.Monitor.Wait(gate, milliseconds);
                return !closed;
            }
        }

        public void Close()
        {
            lock (gate)
            {
                closed = true;
                pending = null;
                System.Threading.Monitor.PulseAll(gate);
            }
        }
    }

    public static class LobbyRecruitSync
    {
        private static readonly object clientsGate = new object();
        private static readonly Dictionary<Client, PollState> clients = new Dictionary<Client, PollState>();
        private static readonly MethodInfo startRecruit = AccessTools.Method(typeof(Client), "RecvStartRecruit");
        private static readonly MethodInfo finishRecruit = AccessTools.Method(typeof(Client), "RecvFinishRecruit");

        private sealed class PollState
        {
            public readonly LobbySnapshotMailbox Mailbox = new LobbySnapshotMailbox();
            // Only the owner thread reads or writes Applied.
            public Dictionary<uint, RecruitInfo> Applied = new Dictionary<uint, RecruitInfo>();
            public int AppliedCount;
            private readonly object requestGate = new object();
            private HttpWebRequest request;
            private bool stopped;

            public bool SetRequest(HttpWebRequest value)
            {
                lock (requestGate)
                {
                    if (stopped) return false;
                    request = value;
                    return true;
                }
            }

            public void Stop()
            {
                Mailbox.Close();
                HttpWebRequest active;
                lock (requestGate) { stopped = true; active = request; request = null; }
                if (active != null) active.Abort();
            }
        }

        public static void Apply(HarmonyLib.Harmony harmony)
        {
            Patch(harmony, typeof(Client), "Update", "BeforeClientUpdate");
            Patch(harmony, typeof(Client), "DisposeImpl", "BeforeClientDispose");
            Patch(harmony, typeof(Recruit), "Update", "BeforeRecruitUpdate");
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string target, string prefix)
        {
            var method = AccessTools.Method(type, target);
            if (method == null) throw new MissingMethodException(type.FullName, target);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(LobbyRecruitSync), prefix));
        }

        public static void Start(Client client)
        {
            if (client == null || Futari.stopping) return;
            var state = new PollState();
            lock (clientsGate)
            {
                PollState previous;
                if (clients.TryGetValue(client, out previous)) previous.Stop();
                clients[client] = state;
            }
            new Thread(() => Poll(state)) { IsBackground = true, Name = "WorldLinkLobbyFetch" }.Start();
        }

        private static void Poll(PollState state)
        {
            while (!Futari.stopping && state.Mailbox.WaitForPoll(10000))
            {
                if (Futari.stopping) break;
                try
                {
                    string endpoint = FutariClient.LOBBY_BASE;
                    if (string.IsNullOrEmpty(endpoint)) continue;
                    var request = (HttpWebRequest)WebRequest.Create(endpoint.TrimEnd('/') + "/recruit/list");
                    request.Timeout = 5000;
                    request.ReadWriteTimeout = 5000;
                    if (!state.SetRequest(request)) break;
                    string text;
                    using (var response = request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        var body = new StringBuilder();
                        var buffer = new char[4096];
                        int count;
                        while ((count = reader.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (body.Length + count > 2 * 1024 * 1024)
                                throw new InvalidDataException("Lobby response exceeds the supported size.");
                            body.Append(buffer, 0, count);
                        }
                        text = body.ToString();
                    }
                    state.Mailbox.Publish(text);
                }
                catch (WebException ex)
                {
                    if (!Futari.stopping && ex.Status != WebExceptionStatus.RequestCanceled)
                        Log.Warn("Lobby fetch failed; retaining rooms until expiry: " + ex.Status);
                }
                catch (Exception ex)
                {
                    if (!Futari.stopping) Log.Warn("Lobby fetch failed: " + ex.Message);
                }
                finally { state.SetRequest(null); }
            }
        }

        private static bool BeforeClientUpdate(Client __instance, Recruit ____recruit, bool ____alreadyDisposed)
        {
            if (____alreadyDisposed || Futari.stopping) return false;
            PollState state;
            lock (clientsGate) { if (!clients.TryGetValue(__instance, out state)) return true; }
            // Do not consume the newest pending snapshot or query song tables during loading.
            if (!RecruitSongSafety.CatalogLoaded()) return true;
            string text;
            if (!state.Mailbox.TryTake(out text)) return true;
            try
            {
                // Parse the whole response before mutating anything. A malformed HTTP body
                // must not be mistaken for a successful empty list of rooms.
                var records = new List<RecruitInfo>();
                foreach (string line in text.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var record = JsonUtility.FromJson<RecruitRecord>(line);
                    if (record == null || record.RecruitInfo == null)
                        throw new InvalidDataException("Invalid lobby recruit record.");
                    records.Add(record.RecruitInfo);
                }
                var next = Normalize(records);
                PruneExpired(____recruit.GetList(), DateTime.Now);
                foreach (var pair in state.Applied)
                {
                    RecruitInfo replacement;
                    if (!next.TryGetValue(pair.Key, out replacement)
                        || replacement.StartTime != pair.Value.StartTime || replacement.MusicID != pair.Value.MusicID)
                    {
                        var packet = new Packet(pair.Value.IpAddress);
                        packet.encode(new FinishRecruit(pair.Value));
                        finishRecruit.Invoke(__instance, new object[] { packet });
                    }
                }
                foreach (var info in next.Values)
                {
                    var packet = new Packet(info.IpAddress);
                    packet.encode(new StartRecruit(info));
                    startRecruit.Invoke(__instance, new object[] { packet });
                }
                state.Applied = next;
                state.AppliedCount++;
                if (state.AppliedCount == 1 || state.AppliedCount % 6 == 0)
                    Log.Info("Lobby snapshot " + state.AppliedCount + " applied on game thread "
                        + Thread.CurrentThread.ManagedThreadId + "; rooms=" + next.Count + ".");
            }
            catch (Exception ex)
            {
                Log.Warn("Lobby snapshot rejected; retaining previous rooms until expiry: " + ex.Message);
            }
            return true;
        }

        // The game stores one recruit per machine. Prefer the newest start when the
        // lobby briefly contains duplicate records for that same machine.
        public static Dictionary<uint, RecruitInfo> Normalize(IEnumerable<RecruitInfo> source)
        {
            var result = new Dictionary<uint, RecruitInfo>();
            if (source == null) return result;
            foreach (var info in source)
            {
                if (info == null || info.GroupID != FourMachineProtocol.RoomGroup
                    || !FourMachineProtocol.IsSinglePlayerMachine(info.MechaInfo)
                    || info.MusicID <= 0 || info.MusicID != info.MechaInfo.MusicID) continue;
                DateTime start;
                try { start = info.StartTime; }
                catch (ArgumentOutOfRangeException) { continue; }
                RecruitInfo previous;
                if (!result.TryGetValue(info.IpU32, out previous) || start >= previous.StartTime)
                    result[info.IpU32] = info;
            }
            return result;
        }

        public static void PruneExpired(RecruitList list, DateTime now)
        {
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; --i)
            {
                bool expired = list[i] == null;
                if (!expired)
                {
                    try { expired = now.Ticks - list[i].RecvTime.Ticks >= TimeSpan.TicksPerMinute; }
                    catch (ArgumentOutOfRangeException) { expired = true; }
                }
                if (expired) list.RemoveAt(i);
            }
        }

        private static bool BeforeRecruitUpdate(RecruitList ____list, DateTime now)
        {
            PruneExpired(____list, now);
            return false;
        }

        private static void BeforeClientDispose(Client __instance)
        {
            PollState state;
            lock (clientsGate)
            {
                if (!clients.TryGetValue(__instance, out state)) return;
                clients.Remove(__instance);
            }
            state.Stop();
        }

        public static void Shutdown()
        {
            PollState[] active;
            lock (clientsGate) { active = clients.Values.ToArray(); clients.Clear(); }
            foreach (var state in active) state.Stop();
        }
    }
}
