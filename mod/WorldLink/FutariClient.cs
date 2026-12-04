using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HarmonyLib;
using WorldLink;

public class FutariClient
{
	private TcpClient _tcpClient;

	private StreamWriter _writer;

	private StreamReader _reader;

	public readonly ConcurrentQueue<FutariMsg> sendQ = new ConcurrentQueue<FutariMsg>();

	public readonly ConcurrentDictionary<long, ConcurrentQueue<FutariMsg>> tcpRecvQ = new ConcurrentDictionary<long, ConcurrentQueue<FutariMsg>>();

	public readonly ConcurrentDictionary<int, ConcurrentQueue<FutariMsg>> udpRecvQ = new ConcurrentDictionary<int, ConcurrentQueue<FutariMsg>>();

	public readonly ConcurrentDictionary<int, ConcurrentQueue<FutariMsg>> acceptQ = new ConcurrentDictionary<int, ConcurrentQueue<FutariMsg>>();

	public readonly ConcurrentDictionary<long, Action<FutariMsg>> acceptCallbacks = new ConcurrentDictionary<long, Action<FutariMsg>>();
	public readonly ConcurrentDictionary<long, byte> closedStreams = new ConcurrentDictionary<long, byte>();

	public static long ConnectionKey(int streamId, int port)
	{
		return ((long)(uint)streamId << 32) | (uint)port;
	}

	private Thread _sendThread;

	private Thread _recvThread;

	private int _reconnecting;

	private readonly Stopwatch _heartbeat = new Stopwatch().Also(delegate(Stopwatch it)
	{
		it.Start();
	});

	private readonly long[] _delayWindow = new int[20].Select((int num) => -1L).ToArray();

	public int _delayIndex;

	public long _delayAvg;

	public static string LOBBY_BASE => Core.Config.LobbyUrl;

	public static string RELAY_BASE => Core.Config.RelayUrl;

	public static FutariClient Instance { get; private set; }

	public string keychip { get; set; }

	public string host { get; set; }

	public int port { get; set; }

	public IPAddress StubIP => FutariExt.KeychipToStubIp(keychip).ToIP();

	public int StatusCode { get; private set; }

	public string ErrorMsg { get; private set; } = "";

	public FutariClient(string keychip, string host, int port, int _)
	{
		this.host = host;
		this.port = port;
		this.keychip = keychip;
	}

	public FutariClient(string keychip, string host, int port)
		: this(keychip, host, port, 0)
	{
		Instance = this;
	}

	public void ConnectAsync()
	{
		Thread thread = new Thread(Connect);
		thread.IsBackground = true;
		thread.Start();
	}

	private void Connect()
	{
		_tcpClient = new TcpClient();
		try
		{
			StatusCode = 1;
			_tcpClient.Connect(host, port);
			StatusCode = 2;
		}
		catch (Exception ex)
		{
			StatusCode = -1;
			ErrorMsg = ex.Message;
			Log.Error($"Error connecting to server:\nHost:{host}:{port}\n{ex.Message}");
			Thread.Sleep(2000);
			ConnectAsync();
			return;
		}
		NetworkStream stream = _tcpClient.GetStream();
		_writer = new StreamWriter(stream, Encoding.UTF8)
		{
			AutoFlush = true
		};
		_reader = new StreamReader(stream, Encoding.UTF8);
		Interlocked.Exchange(ref _reconnecting, 0);
		Send(new FutariMsg
		{
			FutariCmd = FutariCmd.CTL_START,
			data = keychip
		});
		Log.Info($"Connected to server at {host}:{port}");
		_sendThread = 10.Interval(delegate
		{
			if (_heartbeat.ElapsedMilliseconds > 1000)
			{
				_heartbeat.Restart();
				Send(new FutariMsg
				{
					FutariCmd = FutariCmd.CTL_HEARTBEAT
				});
			}
			FutariMsg result;
			while (sendQ.TryDequeue(out result))
			{
				Send(result);
			}
		}, stopOnError: true, null, Reconnect, "SendThread");
		_recvThread = 10.Interval(delegate
		{
			string text = _reader.ReadLine();
			if (text == null) throw new EndOfStreamException("Relay closed the connection.");
			FutariMsg futariMsg = FutariMsg.FromString(text);
			HandleIncomingMessage(futariMsg);
		}, stopOnError: true, null, Reconnect, "RecvThread");
	}

	public void Bind(int bindPort, ProtocolType proto)
	{
		switch (proto)
		{
		case ProtocolType.Tcp:
			acceptQ.TryAdd(bindPort, new ConcurrentQueue<FutariMsg>());
			break;
		case ProtocolType.Udp:
			udpRecvQ.TryAdd(bindPort, new ConcurrentQueue<FutariMsg>());
			break;
		}
	}

	private void Reconnect()
	{
		Log.Warn("Reconnect Entered");
		if (Interlocked.CompareExchange(ref _reconnecting, 1, 0) == 0)
		{
			foreach (long key in tcpRecvQ.Keys) closedStreams[key] = 1;
			while (sendQ.TryDequeue(out _)) { }
			foreach (var queue in acceptQ.Values) while (queue.TryDequeue(out _)) { }
			acceptCallbacks.Clear();
			try
			{
				_tcpClient.Close();
			}
			catch
			{
			}
			try
			{
				if (_sendThread != null && _sendThread != Thread.CurrentThread) _sendThread.Abort();
			}
			catch
			{
			}
			try
			{
				if (_recvThread != null && _recvThread != Thread.CurrentThread) _recvThread.Abort();
			}
			catch
			{
			}
			_sendThread = null;
			_recvThread = null;
			_tcpClient = null;
			Log.Warn("Reconnecting...");
			ConnectAsync();
		}
	}

	private void HandleIncomingMessage(FutariMsg message)
	{
		switch (message.FutariCmd)
		{
		case FutariCmd.CTL_START:
			Log.Info("Server registration response: " + message.data);
			break;
		case FutariCmd.CTL_HEARTBEAT:
			_delayWindow[_delayIndex] = _heartbeat.ElapsedMilliseconds;
			_delayIndex = (_delayIndex + 1) % _delayWindow.Length;
			_delayAvg = (long)_delayWindow.Where(value => value >= 0).Average();
			break;
		case FutariCmd.DATA_SEND:
		case FutariCmd.DATA_BROADCAST:
			if (!message.dPort.HasValue) break;
			if (message.proto == ProtocolType.Udp)
			{
				udpRecvQ.Get(message.dPort.Value)?.Enqueue(message);
			}
			else if (message.proto == ProtocolType.Tcp && message.sid.HasValue)
			{
				tcpRecvQ.Get(ConnectionKey(message.sid.Value, message.dPort.Value))?.Enqueue(message);
			}
			break;
		case FutariCmd.CTL_TCP_CONNECT:
			if (message.dPort.HasValue) acceptQ.Get(message.dPort.Value)?.Enqueue(message);
			break;
		case FutariCmd.CTL_TCP_ACCEPT:
			if (message.sid.HasValue && message.dPort.HasValue &&
				acceptCallbacks.TryRemove(ConnectionKey(message.sid.Value, message.dPort.Value), out var callback))
			{
				callback(message);
			}
			break;
		case FutariCmd.CTL_TCP_CLOSE:
			if (message.sid.HasValue && message.dPort.HasValue)
			{
				closedStreams[ConnectionKey(message.sid.Value, message.dPort.Value)] = 1;
			}
			break;
		}
	}

	private void Send(FutariMsg futariMsg)
	{
		if (futariMsg.dst == StubIP.ToU32())
		{
			Log.Debug("Loopback @@@ " + futariMsg.ToReadableString());
			HandleIncomingMessage(futariMsg);
			return;
		}
		_writer.WriteLine(futariMsg);
		if (futariMsg.FutariCmd != FutariCmd.CTL_HEARTBEAT)
		{
			Log.Info($"{StubIP} >>> {futariMsg.ToReadableString()}");
		}
	}
}
