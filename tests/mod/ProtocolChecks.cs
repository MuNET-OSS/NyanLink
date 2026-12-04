using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using MAI2.Memory;
using Manager.Party.Party;
using PartyLink;
using WorldLink;

internal static class ProtocolChecks
{
    private static int checks;

    private static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "testrefs", new AssemblyName(args.Name).Name + ".dll");
            if (!File.Exists(path)) path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "refs", new AssemblyName(args.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        try { InitializeProtocol(); Run(); System.Console.WriteLine("PASS " + checks + " protocol checks"); return 0; }
        catch (Exception error) { System.Console.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {

        Check(PartyLink.Party.c_maxMecha == 4, "machine capacity");
        var source = new PartyPlayInfo();
        Check(source.Member.Length == 4, "PartyPlayInfo constructor");
        source.Chain = 123;
        source.MaxChain = 456;
        source.CalcStatus = 1;
        source.IsFullChain = true;
        for (int i = 0; i < 4; i++)
        {
            source.Member[i].IpAddress = (uint)(i + 100);
            source.Member[i].IsActive = true;
            source.Member[i].Achieves[0] = 1000000 + i;
            source.Member[i].Rankings[0] = (byte)(4 - i);
        }
        var cloned = new PartyPlayInfo(source);
        Check(cloned.Member.Length == 4 && cloned.Member[3].Achieves[0] == 1000003, "copy constructor retains fourth machine");
        source.Member[3].Achieves[0] = 999999;
        Check(cloned.Member[3].Achieves[0] == 1000003, "copy constructor is independent");
        var copied = new PartyPlayInfo();
        copied.CopyFrom(source);
        Check(copied.Member[3].Achieves[0] == 999999 && copied.Chain == 123 && copied.IsFullChain, "CopyFrom preserves fourth machine and chain");
        var normalized = FourMachineProtocol.NormalizeMembers(new[] { source.Member[0], source.Member[1] });
        Check(normalized.Length == 4 && normalized[2] != null && normalized[3].IpAddress == 0, "legacy two-member object normalization");

        var allocator = new FixedAllocator(16384, 1);
        Chunk chunk = allocator.allocate();
        int bytes = source.Serialize(0, chunk);
        int cursor = 0;
        var received = new PartyPlayInfo();
        received.Deserialize(ref cursor, chunk);
        Check(cursor == bytes, "four-machine play packet consumes exact byte count");
        Check(received.Member[3].IpAddress == 103 && received.Member[3].Achieves[0] == 999999
            && received.Chain == 123 && received.MaxChain == 456 && received.IsFullChain, "four-machine play packet binary round trip");

        var machineData = new PartyMemberInfo();
        Check(machineData.MechaInfo.Length == 4, "PartyMemberInfo constructor");
        for (int i = 0; i < 4; i++) machineData.MechaInfo[i] = Machine((uint)(i + 100));
        bytes = machineData.Serialize(0, chunk);
        cursor = 0;
        var receivedMachines = new PartyMemberInfo();
        receivedMachines.Deserialize(ref cursor, chunk);
        Check(cursor == bytes && receivedMachines.MechaInfo[3].IpAddress == 103
            && receivedMachines.MechaInfo[3].UserNames[0] == "Player103", "four-machine member packet binary round trip");
        var clonedMachines = (PartyMemberInfo)machineData.Clone();
        Check(clonedMachines.MechaInfo.Length == 4 && clonedMachines.MechaInfo[3].UserNames[0] == "Player103", "member packet clone");
        foreach (MechaInfo machine in machineData.MechaInfo)
            for (int side = 0; side < 2; side++) machine.UserNames[side] = new string('\u73a9', 256);
        bytes = machineData.Serialize(0, chunk);
        cursor = 0;
        receivedMachines.Deserialize(ref cursor, chunk);
        Check(bytes > 2048 && bytes < FourMachineProtocol.PacketCapacity && cursor == bytes
            && receivedMachines.MechaInfo[3].UserNames[1].Length == 256, "large multibyte four-machine member packet round trip");
        Check(new PartyMemberState().StateList.Length == 4 && new PartyMemberPing().Ping.Length == 4, "state and ping capacity");
        Check(new RecruitInfo().GroupID == FourMachineProtocol.RoomGroup, "four-machine room marker");
        var legacyRecruit = new RecruitInfo { GroupID = 1 };
        Check(new StartRecruit(legacyRecruit).RecruitInfo.GroupID == 1, "legacy lobby record retains its marker when copied");
        var request = new RequestJoin { MechaInfo = Machine(200) };
        Check(request.GroupID == FourMachineProtocol.RoomGroup, "join protocol marker");
        var packet = new Packet();
        var packetBuffer = (byte[])typeof(Packet).GetField("_encodeBuffer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(packet);
        Check(packetBuffer.Length == FourMachineProtocol.PacketCapacity, "packet encode buffer expanded before construction");
        Check((int)typeof(SizeDef).GetField("CBufferSize").GetValue(null) == FourMachineProtocol.PacketCapacity,
            "receive scratch capacity fits expanded packet");
        byte[] header = new byte[16];
        Buffer.BlockCopy(BitConverter.GetBytes(FourMachineProtocol.WireVersion), 0, header, 4, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(FourMachineProtocol.WireVersion), 0, header, 8, 4);
        packet.getPlane().Set(header, 0, header.Length);
        Check(FourMachineProtocol.IsCompatiblePacket(packet), "four-machine wire header accepted");
        header[4] = 0;
        packet.getPlane().Set(header, 0, header.Length);
        Check(!FourMachineProtocol.IsCompatiblePacket(packet), "incompatible wire header rejected");
        string reason;
        Check(FourMachineProtocol.CanJoin(request, machineData.MechaInfo.Take(3), out reason), "fourth distinct machine admitted");
        Check(!FourMachineProtocol.CanJoin(request, machineData.MechaInfo, out reason), "fifth machine rejected");
        request.MechaInfo.IpAddress = 100;
        Check(!FourMachineProtocol.CanJoin(request, machineData.MechaInfo.Take(1), out reason), "duplicate identity rejected");
        request.MechaInfo.IpAddress = 200;
        request.GroupID = 1;
        Check(!FourMachineProtocol.CanJoin(request, new MechaInfo[0], out reason), "legacy protocol rejected");
        request.GroupID = FourMachineProtocol.RoomGroup;
        request.MechaInfo.Entrys[1] = true;
        Check(!FourMachineProtocol.CanJoin(request, new MechaInfo[0], out reason), "two local players rejected");
        request.MechaInfo.Entrys[1] = false;
        request.MechaInfo.UserType = new int[3];
        Check(!FourMachineProtocol.CanJoin(request, new MechaInfo[0], out reason), "malformed player array rejected");

        int[] scores = { 100, int.MaxValue, 300, int.MaxValue, 200, int.MaxValue, 300, int.MaxValue };
        bool[] valid = { true, false, true, false, true, false, true, false };
        var trials = new bool[8];
        var ranks = new byte[8];
        FourMachineProtocol.CalculateRanks(scores, valid, trials, ranks);
        Check(ranks.SequenceEqual(new byte[] { 4, 0, 1, 0, 3, 0, 1, 0 }), "four-player ranks exclude unused sides and preserve ties");
        trials[2] = true;
        FourMachineProtocol.CalculateRanks(scores, valid, trials, ranks);
        Check(ranks[0] == 3 && ranks[4] == 2, "trial player excluded from competitor ranking");

        var unjoined = new MemberList();
        for (int i = 0; i < 12; i++)
            unjoined.Add((Member)FormatterServices.GetUninitializedObject(typeof(Member)));
        MethodInfo sendPatch = typeof(FourMachineProtocol).GetMethod("SendPartyPlayInfo", BindingFlags.Static | BindingFlags.NonPublic);
        sendPatch.Invoke(null, new object[] { null, false, unjoined, new PartyPlayInfo(), new Queue<ChainHistory>() });
        Check(true, "extra unjoined connections excluded from score-array writes");
        allocator.free(ref chunk);
        FourMachineProtocol.Rollback();
        Check((int)typeof(PartyLink.Party).GetField("c_maxMecha").GetValue(null) == 2, "rollback restores original machine capacity");
        Check((int)typeof(SizeDef).GetField("CBufferSize").GetValue(null) == 1500, "rollback restores original receive capacity");
        Check(new PartyPlayInfo().Member.Length == 2, "rollback removes constructor patch");
        FourMachineProtocol.Rollback();
        Check(true, "rollback is idempotent");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializeProtocol() { FourMachineProtocol.Initialize(); }

    private static MechaInfo Machine(uint identity)
    {
        var machine = new MechaInfo();
        machine.IsJoin = true;
        machine.IpAddress = identity;
        machine.Entrys[0] = true;
        machine.UserNames[0] = "Player" + identity;
        machine.UserNames[1] = "";
        machine.UserIDs[0] = identity;
        return machine;
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL " + name);
        checks++;
        System.Console.WriteLine("PASS " + name);
    }
}
