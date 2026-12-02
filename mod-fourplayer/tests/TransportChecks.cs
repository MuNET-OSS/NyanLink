using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class TransportChecks
{
    private static int checks;
    private static readonly MethodInfo Dispatch = typeof(FutariClient).GetMethod("HandleIncomingMessage", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly ConstructorInfo SocketConstructor = typeof(FutariSocket).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(FutariClient), typeof(ProtocolType) }, null);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        checks++;
        System.Console.WriteLine("PASS " + name);
    }

    private static FutariSocket Socket(FutariClient client)
    {
        return (FutariSocket)SocketConstructor.Invoke(new object[] { client, ProtocolType.Tcp });
    }

    private static void Route(FutariClient[] clients)
    {
        foreach (var client in clients)
        {
            FutariMsg message;
            while (client.sendQ.TryDequeue(out message))
            {
                var parsed = FutariMsg.FromString(message.ToString());
                var target = clients.Single(item => item.StubIP.ToU32() == parsed.dst);
                Dispatch.Invoke(target, new object[] { parsed });
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run()
    {
        WorldLink.Core.Config = new WorldLink.Config { Debug = false };
        Check(FutariClient.ConnectionKey(1, 10) != FutariClient.ConnectionKey(2, 9), "stream and port pairs do not collide");
        var clients = Enumerable.Range(0, 4).Select(i => new FutariClient("FourPlayerTest" + i, "localhost", 20101, 0)).ToArray();
        var listener = Socket(clients[0]);
        listener.Bind(new IPEndPoint(IPAddress.Any, 50100));
        listener.Listen(4);
        var outgoing = new FutariSocket[3];
        var accepted = new FutariSocket[3];
        int completed = 0;
        for (int i = 0; i < 3; i++)
        {
            outgoing[i] = Socket(clients[i + 1]);
            var args = new SocketAsyncEventArgs { RemoteEndPoint = new IPEndPoint(clients[0].StubIP, 50100) };
            args.Completed += delegate { completed++; };
            Check(outgoing[i].ConnectAsync(args, 0), "asynchronous connect queued " + i);
            Route(clients);
            Check(FutariSocket.Poll(listener, SelectMode.SelectRead), "host sees pending connection " + i);
            accepted[i] = listener.Accept();
            Route(clients);
        }
        Check(completed == 3, "three remote connection callbacks completed");
        Check(clients[0].tcpRecvQ.Count == 3, "host retains three distinct receive streams");
        for (int i = 0; i < 3; i++)
        {
            byte[] payload = Enumerable.Range(0, 8192).Select(n => (byte)(n + i)).ToArray();
            outgoing[i].Send(payload, 0, payload.Length, SocketFlags.None);
            Route(clients);
            var received = new List<byte>();
            var buffer = new byte[261];
            SocketError error;
            int peeked = accepted[i].Receive(buffer, 3, 257, SocketFlags.Peek, out error);
            Check(peeked == 257 && error == SocketError.Success && buffer[0] == 0, "receive respects offset and peek " + i);
            while (received.Count < payload.Length)
            {
                Check(FutariSocket.Poll(accepted[i], SelectMode.SelectRead), "buffered stream remains readable " + i + "/" + received.Count);
                int count = accepted[i].Receive(buffer, 3, 257, SocketFlags.None, out error);
                if (count <= 0 || error != SocketError.Success) throw new Exception("incomplete stream");
                received.AddRange(buffer.Skip(3).Take(count));
            }
            Check(payload.SequenceEqual(received), "8192 byte payload survives bounded partial reads " + i);
            Check(!FutariSocket.Poll(accepted[i], SelectMode.SelectRead), "drained stream not readable " + i);
            Check(accepted[i].Receive(buffer, 0, buffer.Length, SocketFlags.None, out error) == 0 && error == SocketError.WouldBlock, "empty stream reports WouldBlock " + i);
            accepted[i].Send(payload, 17, 99, SocketFlags.None);
            Route(clients);
            int returned = outgoing[i].Receive(buffer, 0, buffer.Length, SocketFlags.None, out error);
            Check(returned == 99 && buffer.Take(99).SequenceEqual(payload.Skip(17).Take(99)), "host reply routes to correct client " + i);
        }
        outgoing[1].Close();
        Route(clients);
        SocketError closeError;
        Check(FutariSocket.Poll(accepted[1], SelectMode.SelectRead) && accepted[1].Receive(new byte[10], 0, 10, SocketFlags.None, out closeError) == 0 && closeError == SocketError.Success, "peer close produces EOF");
        Check(!FutariSocket.Poll(accepted[0], SelectMode.SelectRead) && !FutariSocket.Poll(accepted[2], SelectMode.SelectRead), "closing one client preserves other streams");
        System.Console.WriteLine("TRANSPORT CHECKS PASSED " + checks);
    }
}

internal static class TransportBootstrap
{
    public static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            Assembly loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (loaded != null) return loaded;
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "testrefs", name + ".dll");
            if (!File.Exists(file)) file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "refs", name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        try { TransportChecks.Run(); return 0; }
        catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }
}
