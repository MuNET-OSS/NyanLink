using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using AMDaemon;
using DB;
using HarmonyLib;
using MAI2.Util;
using Mai2.Mai2Cue;
using Manager;
using Manager.MaiStudio;
using Manager.Party.Party;
using Monitor;
using PartyLink;
using Process;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WorldLink;

public static class Futari
{
#if UNITY_2018_1_OR_NEWER
    public static bool Enabled => AquaMai.Enabled("Mods.WorldLink");
#endif
	private static readonly Dictionary<NFSocket, FutariSocket> redirect = new Dictionary<NFSocket, FutariSocket>();

	private static FutariClient client;

	private static bool checkAuthCalled = false;

	private static bool isInit = false;

	public static volatile bool stopping = false;

	private static int onlineUserCount = 0;

	private static MethodBase packetWriteUInt;

	private static System.Type StartUpStateType;

	private static Thread onlineUserCountThread;

	private static readonly MethodInfo SetRecruitData = typeof(MusicSelectProcess).GetProperty("RecruitData").SetMethod;

	private static int musicIdSum;

	private static bool sideMessageFlag;
	private static RecruitList displayedRecruits = new RecruitList();

	public static readonly MethodInfo SetConnectCategoryEnable = typeof(MusicSelectProcess).GetProperty("IsConnectCategoryEnable").SetMethod;

	public static bool Debug => WorldLink.Core.Config.Debug;

	private static IManager PartyMan => Manager.Party.Party.Party.Get();

	public static void OnBeforePatch()
	{
		Log.Info("Starting NyanLink patch...");
		packetWriteUInt = typeof(Packet).GetMethod("write_uint", BindingFlags.Static | BindingFlags.NonPublic, null, new System.Type[3]
		{
			typeof(PacketType),
			typeof(int),
			typeof(uint)
		}, null);
		if (packetWriteUInt == null)
		{
			Log.Error("write_uint not found");
		}
		StartUpStateType = typeof(StartupProcess).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic).FieldType;
		if (StartUpStateType == null)
		{
			Log.Error("StartUpStateType not found");
		}
		client = new FutariClient("A1234567890", "", 20101);
		if (!string.IsNullOrEmpty(FutariClient.RELAY_BASE))
		{
			try
			{
				Uri uri = new Uri(FutariClient.RELAY_BASE);
				client.host = uri.Host;
				client.port = ((uri.Port != -1) ? uri.Port : 20101);
				Log.Info($"Using configured relay server: {client.host}:{client.port}");
				return;
			}
			catch (Exception ex)
			{
				Log.Error("Invalid RelayUrl format: " + FutariClient.RELAY_BASE + ". Error: " + ex.Message);
				Log.Info("Falling back to lobby server relay info");
				GetRelayInfoFromLobby();
				return;
			}
		}
		GetRelayInfoFromLobby();
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(OperationManager), "CheckAuth_Proc")]
	public static bool CheckAuth_Proc()
	{
		if (checkAuthCalled)
		{
			return true;
		}
		checkAuthCalled = true;
		if (isInit)
		{
			return true;
		}
		Log.Info("CheckAuth_Proc");
		string keychip = "W9" + new System.Random().Next(100000000, 999999999);
		new Thread((ThreadStart)delegate
		{
			while (client.host == "" && !stopping)
			{
				Thread.Sleep(100);
			}
			if (!(client.host == ""))
			{
				client.keychip = keychip;
				client.ConnectAsync();
				isInit = true;
				Thread.Sleep(2000);
				FetchOnlineUserCount();
				onlineUserCountThread = 30000.Interval(delegate
				{
					FetchOnlineUserCount();
				}, stopOnError: false, null, null, "OnlineUserCountThread");
			}
		}).Start();
		return true;
	}

#if !UNITY_2018_1_OR_NEWER
	[HarmonyPrefix]
	[HarmonyPatch(typeof(AMDaemon.Network), "IsLanAvailable", MethodType.Getter)]
	private static bool PreIsLanAvailable(ref bool __result)
	{
		__result = true;
		return false;
	}
#endif

	private static void FetchOnlineUserCount()
	{
		if (stopping)
		{
			return;
		}
		try
		{
			if (string.IsNullOrEmpty(FutariClient.LOBBY_BASE))
			{
				Log.Debug("Lobby URL not available yet, skipping online user count fetch");
				return;
			}
			string text = (FutariClient.LOBBY_BASE + "/online").Get();
			if (string.IsNullOrEmpty(text))
			{
				Log.Debug("Empty response from online endpoint");
				return;
			}
			OnlineUserInfo onlineUserInfo = JsonUtility.FromJson<OnlineUserInfo>(text);
			if (onlineUserInfo != null)
			{
				onlineUserCount = onlineUserInfo.totalUsers;
			}
		}
		catch (Exception ex)
		{
			Log.Error("Failed to fetch online user count: " + ex.Message);
			onlineUserCount = 0;
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(CommonMonitor), "ViewUpdate")]
	public static void CommonMonitorViewUpdate(CommonMonitor __instance, TextMeshProUGUI ____buildVersionText, GameObject ____developmentBuildText)
	{
		((TMP_Text)____buildVersionText).transform.position = ____developmentBuildText.transform.position;
		((Component)(object)____buildVersionText).gameObject.SetActive(value: true);
		switch (client.StatusCode)
		{
		case -1:
			((TMP_Text)____buildVersionText).text = "NyanLink Offline";
			((Graphic)(object)____buildVersionText).color = Color.red;
			break;
		case 0:
			((TMP_Text)____buildVersionText).text = "NyanLink Disconnect";
			((Graphic)(object)____buildVersionText).color = Color.gray;
			break;
		case 1:
			((TMP_Text)____buildVersionText).text = "NyanLink Connecting";
			((Graphic)(object)____buildVersionText).color = Color.yellow;
			break;
		case 2:
		{
			int num = ((PartyMan != null) ? PartyMan.GetRecruitList().Count : 0);
			if (onlineUserCount > 0)
			{
				((TMP_Text)____buildVersionText).text = $"NyanLink Room: {num} Online: {onlineUserCount}";
				((Graphic)(object)____buildVersionText).color = new Color(43f / 64f, 0.70703125f, 125f / 128f);
			}
			else if (onlineUserCount == 0)
			{
				((TMP_Text)____buildVersionText).text = "NyanLink Online: 0";
				((Graphic)(object)____buildVersionText).color = Color.gray;
			}
			break;
		}
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(SocketBase), "sendClass", new System.Type[] { typeof(ICommandParam) })]
	public static bool sendClass(SocketBase __instance, ICommandParam info)
	{
		if (!(info is AdvocateDelivery) && !(info is Setting.SettingHostAddress))
		{
			if (info is StartRecruit || info is FinishRecruit)
			{
				RecruitInfo recruitInfo = ((info is StartRecruit startRecruit) ? startRecruit.RecruitInfo : ((FinishRecruit)info).RecruitInfo);
				string text = ((info is StartRecruit) ? "start" : "finish");
				string text2 = JsonUtility.ToJson((object)new RecruitRecord
				{
					Keychip = client.keychip,
					RecruitInfo = recruitInfo
				}, false);
				(FutariClient.LOBBY_BASE + "/recruit/" + text).PostAsync(text2);
				Log.Info("Sent " + text + " recruit message: " + text2);
				return false;
			}
			Log.Debug("SendClass: \u001b[91m" + info.GetType().Name + "\u001b[0m from " + __instance.GetType().Name);
			return true;
		}
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(SocketBase), "error", new System.Type[]
	{
		typeof(string),
		typeof(int)
	})]
	public static bool preError(string message, int no)
	{
		Log.Error($"Error: {message} ({no})");
		return true;
	}

#if !UNITY_2018_1_OR_NEWER
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Packet), "isSameVersion")]
	public static void postIsSameVersion(Packet __instance, ref bool __result)
	{
		__result = WorldLink.FourMachineProtocol.IsCompatiblePacket(__instance);
	}
#endif

	[HarmonyPrefix]
	[HarmonyPatch(typeof(PartyLink.Util), "MyIpAddress", new System.Type[] { typeof(int) })]
	public static bool preMyIpAddress(int mockID, ref IPAddress __result)
	{
		__result = FutariExt.MyStubIP().ToIP();
		return false;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Client), MethodType.Constructor, new System.Type[]
	{
		typeof(string),
		typeof(PartyLink.Party.InitParam)
	})]
	public static void postClientConstruct(Client __instance, string name, PartyLink.Party.InitParam initParam)
	{
		Log.Debug($"new Client({name}, {initParam})");
		WorldLink.LobbyRecruitSync.Start(__instance);
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Client), "RecvStartRecruit", new System.Type[] { typeof(Packet) })]
	public static bool preRecvStartRecruit(Packet packet)
	{
		RecruitInfo recruitInfo = packet?.getParam<StartRecruit>()?.RecruitInfo;
		if (recruitInfo == null || recruitInfo.GroupID != WorldLink.FourMachineProtocol.RoomGroup
			|| !WorldLink.FourMachineProtocol.IsSinglePlayerMachine(recruitInfo.MechaInfo)) return false;
		Log.Info("RecvStartRecruit: " + JsonUtility.ToJson((object)recruitInfo));
		return RecruitSongSafety.TryGetSong(recruitInfo, out _, out _);
	}

	[HarmonyPostfix]
	[HarmonyPatch("StartupProcess", "OnUpdate")]
	public static void postStartupOnUpdate(ref byte ____state, string[] ____statusMsg, string[] ____statusSubMsg)
	{
		int num = ____statusMsg.Length;
		____statusMsg[num - 3] = "NyanLink";
		int num2 = num - 3;
		____statusSubMsg[num2] = client.StatusCode switch
		{
			-1 => "BAD",
			0 => "Not Connect",
			1 => "Connecting",
			2 => "GOOD",
			_ => "Waiting...",
		};
		____statusMsg[num - 2] = "PING";
		____statusSubMsg[num - 2] = ((client._delayAvg == 0L) ? "N/A" : $"{client._delayAvg} ms");
		bool flag = DateTime.Now.DayOfWeek == DayOfWeek.Thursday;
		____statusMsg[num - 1] = (flag ? "CRAZY THURSDAY" : "CAT :3");
		____statusSubMsg[num - 1] = ((client._delayIndex % 2 == 0) ? "" : (flag ? "V50" : "MEOW"));
		if (____state == 4)
		{
			____state = 8;
			DeliveryChecker.get().start(isServer: true);
			Setting.get().setData(new Setting.Data().Also(delegate(Setting.Data x)
			{
				x.set(isEventMode: false, 4);
			}));
			Setting.get().setRetryEnable(isRetry: true);
			Advertise.get().initialize(MachineGroupID.ON);
			PartyMan.Start(MachineGroupID.ON);
			Log.Info("Skip Startup Network Check");
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(NFSocket), MethodType.Constructor, new System.Type[]
	{
		typeof(AddressFamily),
		typeof(SocketType),
		typeof(ProtocolType),
		typeof(int)
	})]
	public static void postNFCreate(NFSocket __instance, AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType, int mockID)
	{
		Log.Debug($"new NFSocket({addressFamily}, {socketType}, {protocolType}, {mockID})");
		if (mockID != 3939)
		{
			FutariSocket value = new FutariSocket(addressFamily, socketType, protocolType, mockID);
			redirect.Add(__instance, value);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(NFSocket), MethodType.Constructor, new System.Type[] { typeof(Socket) })]
	public static void postNFCreate2(NFSocket __instance, Socket nfSocket)
	{
		Log.Error("new NFSocket(Socket) -- We shouldn't get here.");
		throw new NotImplementedException();
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Poll")]
	public static bool preNFPoll(NFSocket socket, SelectMode mode, ref bool __result)
	{
		__result = FutariSocket.Poll(redirect[socket], mode);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Send")]
	public static bool preNFSend(NFSocket __instance, byte[] buffer, int offset, int size, SocketFlags socketFlags, ref int __result)
	{
		__result = redirect[__instance].Send(buffer, offset, size, socketFlags);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "SendTo")]
	public static bool preNFSendTo(NFSocket __instance, byte[] buffer, int offset, int size, SocketFlags socketFlags, EndPoint remoteEP, ref int __result)
	{
		__result = redirect[__instance].SendTo(buffer, offset, size, socketFlags, remoteEP);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Receive")]
	public static bool preNFReceive(NFSocket __instance, byte[] buffer, int offset, int size, SocketFlags socketFlags, out SocketError errorCode, ref int __result)
	{
		__result = redirect[__instance].Receive(buffer, offset, size, socketFlags, out errorCode);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "ReceiveFrom")]
	public static bool preNFReceiveFrom(NFSocket __instance, byte[] buffer, SocketFlags socketFlags, ref EndPoint remoteEP, ref int __result)
	{
		__result = redirect[__instance].ReceiveFrom(buffer, socketFlags, ref remoteEP);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Bind")]
	public static bool preNFBind(NFSocket __instance, EndPoint localEndP)
	{
		Log.Debug("NFBind");
		redirect[__instance].Bind(localEndP);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Listen")]
	public static bool preNFListen(NFSocket __instance, int backlog)
	{
		Log.Debug("NFListen");
		redirect[__instance].Listen(backlog);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Accept")]
	public static bool preNFAccept(NFSocket __instance, ref NFSocket __result)
	{
		Log.Debug("NFAccept");
		FutariSocket value = redirect[__instance].Accept();
		NFSocket nFSocket = new NFSocket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp, 3939);
		redirect[nFSocket] = value;
		__result = nFSocket;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "ConnectAsync")]
	public static bool preNFConnectAsync(NFSocket __instance, SocketAsyncEventArgs e, int mockID, ref bool __result)
	{
		Log.Debug("NFConnectAsync");
		__result = redirect[__instance].ConnectAsync(e, mockID);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "SetSocketOption")]
	public static bool preNFSetSocketOption(NFSocket __instance, SocketOptionLevel optionLevel, SocketOptionName optionName, bool optionValue)
	{
		redirect[__instance].SetSocketOption(optionLevel, optionName, optionValue);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Close")]
	public static bool preNFClose(NFSocket __instance)
	{
		Log.Debug("NFClose");
		redirect[__instance].Close();
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "Shutdown")]
	public static bool preNFShutdown(NFSocket __instance, SocketShutdown how)
	{
		Log.Debug("NFShutdown");
		redirect[__instance].Shutdown(how);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "RemoteEndPoint", MethodType.Getter)]
	public static bool preNFGetRemoteEndPoint(NFSocket __instance, ref EndPoint __result)
	{
		Log.Debug("NFGetRemoteEndPoint");
		__result = redirect[__instance].RemoteEndPoint;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NFSocket), "LocalEndPoint", MethodType.Getter)]
	public static bool preNFGetLocalEndPoint(NFSocket __instance, ref EndPoint __result)
	{
		Log.Debug("NFGetLocalEndPoint");
		__result = redirect[__instance].LocalEndPoint;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Packet), "encrypt")]
	public static bool prePacketEncrypt(Packet __instance, PacketType ____encrypt, PacketType ____plane)
	{
		____encrypt.ClearAndResize(____plane.Count);
		Array.Copy(____plane.GetBuffer(), 0, ____encrypt.GetBuffer(), 0, ____plane.Count);
		____encrypt.ChangeCount(____plane.Count);
		packetWriteUInt.Invoke(null, new object[3]
		{
			____plane,
			0,
			(uint)____plane.Count
		});
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Packet), "decrypt")]
	public static bool prePacketDecrypt(Packet __instance, PacketType ____encrypt, PacketType ____plane)
	{
		____plane.ClearAndResize(____encrypt.Count);
		Array.Copy(____encrypt.GetBuffer(), 0, ____plane.GetBuffer(), 0, ____encrypt.Count);
		____plane.ChangeCount(____encrypt.Count);
		packetWriteUInt.Invoke(null, new object[3]
		{
			____plane,
			0,
			(uint)____plane.Count
		});
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(MusicSelectProcess), "OnStart")]
	public static bool preMusicSelectProcessOnStart(MusicSelectProcess __instance)
	{
		musicIdSum = 0;
		sideMessageFlag = false;
		displayedRecruits = new RecruitList();
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(MusicSelectProcess), "PartyExec")]
	public static void postPartyExec(MusicSelectProcess __instance)
	{
		if (!RecruitSongSafety.AllowsRecruitment()) return;
		// Include machine identity and order: different rooms can have equal song sums.
		int num = 17;
		foreach (var room in PartyMan.GetRecruitListWithoutMe())
			unchecked { num = (num * 31 + room.MusicID) * 31 + (int)room.IpU32; }
		if (musicIdSum != num)
		{
			musicIdSum = num;
			__instance.IsConnectingMusic = false;
		}
		if (__instance.IsConnectingMusic && __instance.RecruitData != null && __instance.IsConnectionFolder())
		{
			MechaInfo info = __instance.RecruitData.MechaInfo;
			string players = "NyanLink Room! Players: " + string.Join(" and ", info.UserNames.Where((string _, int i) => info.FumenDifs[i] != -1));
			__instance.MonitorArray.Where((MusicSelectMonitor _, int i) => __instance.IsEntry(i)).Each(delegate(MusicSelectMonitor x)
			{
				x.SetSideMessage(players);
			});
			sideMessageFlag = true;
		}
		else if (!__instance.IsConnectionFolder() && sideMessageFlag)
		{
			__instance.MonitorArray.Where((MusicSelectMonitor _, int i) => __instance.IsEntry(i)).Each(delegate(MusicSelectMonitor x)
			{
				x.SetSideMessage(CommonMessageID.Scroll_Music_Select.GetName());
			});
			sideMessageFlag = false;
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(MusicSelectProcess), "RecruitData", MethodType.Getter)]
	public static void postRecruitData(MusicSelectProcess __instance, ref RecruitInfo __result)
	{
		if (__result != null && RecruitSongSafety.AllowsRecruitment() && __instance.IsConnectionFolder())
		{
			RecruitList recruitListWithoutMe = displayedRecruits;
			if (recruitListWithoutMe != null && __instance.CurrentMusicSelect >= 0 && __instance.CurrentMusicSelect < recruitListWithoutMe.Count)
			{
				__result = recruitListWithoutMe[__instance.CurrentMusicSelect];
			}
			else __result = null;
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(MusicSelectProcess), "IsConnectStart")]
	public static bool preIsConnectStart(MusicSelectProcess __instance, List<MusicSelectProcess.CombineMusicSelectData> ____connectCombineMusicDataList, MusicSelectProcess.SubSequence[] ____currentPlayerSubSequence, ref bool __result)
	{
		__result = false;
		if (!RecruitSongSafety.AllowsRecruitment()) return false;
		RecruitList recruitListWithoutMe = PartyMan.GetRecruitListWithoutMe();
		if (!__instance.IsConnectingMusic && recruitListWithoutMe.Count > 0)
		{
			RecruitInfo recruitInfo = recruitListWithoutMe[0];
			Log.Debug($"MusicSelectProcess::IsConnectStart recruit data has been set to {recruitInfo}");
			preSetConnectData(__instance, ____connectCombineMusicDataList, ____currentPlayerSubSequence);
			__result = __instance.IsConnectingMusic;
		}
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(MusicSelectProcess), "SetConnectData")]
	public static bool preSetConnectData(MusicSelectProcess __instance, List<MusicSelectProcess.CombineMusicSelectData> ____connectCombineMusicDataList, MusicSelectProcess.SubSequence[] ____currentPlayerSubSequence)
	{
		if (!RecruitSongSafety.AllowsRecruitment()) return false;
		// Build and validate off to the side. No partial clear of the visible list.
		var next = new List<MusicSelectProcess.CombineMusicSelectData>();
		var accepted = new RecruitList();
		foreach (RecruitInfo item in PartyMan.GetRecruitListWithoutMe())
		{
			if (!RecruitSongSafety.TryGetSong(item, out MusicData music, out List<Notes> notesList)) continue;
			try
			{
			int musicID = item.MusicID;
			MusicSelectProcess.CombineMusicSelectData combineMusicSelectData = new MusicSelectProcess.CombineMusicSelectData();
			if (musicID > 10000)
			{
				if (musicID < 20000)
				{
					combineMusicSelectData.existDeluxeScore = true;
				}
			}
			else if (musicID < 10000)
			{
				combineMusicSelectData.existStandardScore = true;
			}
			for (int i = 0; i < 2; i++)
			{
				combineMusicSelectData.musicSelectData.Add(new MusicSelectProcess.MusicSelectData(music, notesList, 0));
			}
			accepted.Add(new RecruitInfo(item));
			next.Add(combineMusicSelectData);
			}
			catch (Exception ex)
			{
				MelonLoader.MelonLogger.Warning("[NyanLink Recruit] Selection entry rejected for music=" + item.MusicID + ": " + ex);
			}
		}
		if (next.Count == 0)
			next.Add(new MusicSelectProcess.CombineMusicSelectData
			{
				musicSelectData = new List<MusicSelectProcess.MusicSelectData> { null, null },
				isWaitConnectScore = true
			});
		____connectCombineMusicDataList.Clear();
		____connectCombineMusicDataList.AddRange(next);
		displayedRecruits = accepted;
		SetRecruitData.Invoke(__instance, new object[] { accepted.FirstOrDefault() });
		SetConnectCategoryEnable.Invoke(__instance, new object[1] { false });
		__instance.IsConnectingMusic = accepted.Count > 0;
		if (accepted.Count > 0)
		{
			try
			{
				string thumbnailName = next[0].musicSelectData[0].MusicData.thumbnailName;
				for (int j = 0; j < __instance.MonitorArray.Length; j++)
				{
					if (__instance.IsEntry(j))
					{
						__instance.MonitorArray[j].SetRecruitInfo(thumbnailName);
						SoundManager.PlaySE(Cue.SE_INFO_NORMAL, j);
					}
				}
			}
			catch
			{
			}
		}
		if (__instance.MonitorArray == null)
		{
			return false;
		}
		for (int k = 0; k < __instance.MonitorArray.Length; k++)
		{
			if (____currentPlayerSubSequence[k] != MusicSelectProcess.SubSequence.Music)
			{
				continue;
			}
			__instance.MonitorArray[k].SetDeployList(isAnimation: false);
			if (__instance.IsConnectionFolder())
			{
				__instance.ChangeBGM();
				if (__instance.IsEntry(k))
				{
					__instance.MonitorArray[k].SetVisibleButton(__instance.IsConnectingMusic, InputManager.ButtonSetting.Button04);
				}
			}
		}
		return false;
	}

	private static void GetRelayInfoFromLobby()
	{
		(FutariClient.LOBBY_BASE + "/info").GetAsync(delegate(object sender, DownloadStringCompletedEventArgs e)
		{
			if (e.Error != null)
			{
				Log.Error($"Failed to get NyanLink server address: {e.Error}");
			}
			else
			{
				ServerInfo serverInfo = JsonUtility.FromJson<ServerInfo>(e.Result);
				client.host = serverInfo.relayHost;
				client.port = serverInfo.relayPort;
				Log.Info($"NyanLink server address: {serverInfo.relayHost}:{serverInfo.relayPort}");
			}
		});
	}
}
