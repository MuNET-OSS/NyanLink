using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using HarmonyLib;

public class FutariSocket
{
	private int _bindPort = -1;

	private readonly FutariClient _client;

	private readonly ProtocolType _proto;

	private int _streamId = -1;
	private static int nextStreamId = Guid.NewGuid().GetHashCode() & int.MaxValue;
	private static int nextLocalPort;
	private byte[] pendingReceive;
	private int pendingOffset;
	private bool closed;

	private static readonly MethodInfo CompletedMethod = typeof(SocketAsyncEventArgs).GetMethod("OnCompleted", BindingFlags.Instance | BindingFlags.NonPublic);

	public EndPoint LocalEndPoint => new IPEndPoint(_client.StubIP, 0);

	public EndPoint RemoteEndPoint { get; private set; }

	private FutariSocket(FutariClient client, ProtocolType proto)
	{
		_client = client;
		_proto = proto;
		RemoteEndPoint = new IPEndPoint(_client.StubIP, 0);
	}

	public FutariSocket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType, int mockID)
		: this(FutariClient.Instance, protocolType)
	{
	}

	public void Listen(int backlog)
	{
	}

	public void Bind(EndPoint localEndP)
	{
		if (localEndP is IPEndPoint iPEndPoint)
		{
			_client.Bind(_bindPort = iPEndPoint.Port, _proto);
		}
	}

	public void SetSocketOption(SocketOptionLevel l, SocketOptionName n, bool o)
	{
	}

	public static bool Poll(FutariSocket socket, SelectMode mode)
	{
		if (mode == SelectMode.SelectRead)
		{
			if (socket._proto != ProtocolType.Udp)
			{
				if (socket._streamId != -1)
				{
					long key = FutariClient.ConnectionKey(socket._streamId, socket._bindPort);
					if (socket.closed || socket.pendingReceive != null || socket._client.closedStreams.ContainsKey(key)) return true;
					ConcurrentQueue<FutariMsg>? concurrentQueue = socket._client.tcpRecvQ.Get(key);
					if (concurrentQueue == null)
					{
						return false;
					}
					return !concurrentQueue.IsEmpty;
				}
				ConcurrentQueue<FutariMsg>? concurrentQueue2 = socket._client.acceptQ.Get(socket._bindPort);
				if (concurrentQueue2 == null)
				{
					return false;
				}
				return !concurrentQueue2.IsEmpty;
			}
			ConcurrentQueue<FutariMsg>? concurrentQueue3 = socket._client.udpRecvQ.Get(socket._bindPort);
			if (concurrentQueue3 == null)
			{
				return false;
			}
			return !concurrentQueue3.IsEmpty;
		}
		return mode == SelectMode.SelectWrite;
	}

	public bool ConnectAsync(SocketAsyncEventArgs e, int mockID)
	{
		if (!(e.RemoteEndPoint is IPEndPoint iPEndPoint))
		{
			return false;
		}
		uint num = iPEndPoint.Address.ToU32();
		if ((num == 16777343 || num == 2130706433) ? true : false)
		{
			num = _client.StubIP.ToU32();
		}
		_streamId = Interlocked.Increment(ref nextStreamId) & int.MaxValue;
		_bindPort = 55535 + (Interlocked.Increment(ref nextLocalPort) & int.MaxValue) % 10000;
		long connectionKey = FutariClient.ConnectionKey(_streamId, _bindPort);
		_client.tcpRecvQ[connectionKey] = new ConcurrentQueue<FutariMsg>();
		_client.acceptCallbacks[connectionKey] = delegate
		{
			Log.Info("ConnectAsync: Accept callback, invoking Completed event");
			e.SocketError = SocketError.Success;
			CompletedMethod.Invoke(e, new object[] { e });
		};
		_client.sendQ.Enqueue(new FutariMsg
		{
			FutariCmd = FutariCmd.CTL_TCP_CONNECT,
			proto = _proto,
			sid = _streamId,
			src = _client.StubIP.ToU32(),
			sPort = _bindPort,
			dst = num,
			dPort = iPEndPoint.Port
		});
		RemoteEndPoint = new IPEndPoint(num.ToIP(), iPEndPoint.Port);
		return true;
	}

	public FutariSocket Accept()
	{
		if (!_client.acceptQ.TryGetValue(_bindPort, out var value) || !value.TryDequeue(out var result) || !result.sid.HasValue || !result.src.HasValue || !result.sPort.HasValue)
		{
			Log.Warn("Accept: No pending connections");
			return null;
		}
		_client.tcpRecvQ[FutariClient.ConnectionKey(result.sid.Value, _bindPort)] = new ConcurrentQueue<FutariMsg>();
		_client.sendQ.Enqueue(new FutariMsg
		{
			FutariCmd = FutariCmd.CTL_TCP_ACCEPT,
			proto = _proto,
			sid = result.sid,
			src = _client.StubIP.ToU32(),
			sPort = _bindPort,
			dst = result.src,
			dPort = result.sPort
		});
		return new FutariSocket(_client, _proto)
		{
			_streamId = result.sid.Value,
			_bindPort = _bindPort,
			RemoteEndPoint = new IPEndPoint(result.src.Value.ToIP(), result.sPort.Value)
		};
	}

	public int Send(byte[] buffer, int offset, int size, SocketFlags socketFlags)
	{
		if (closed) throw new SocketException((int)SocketError.NotConnected);
		if (size == 0) return 0;
		if (!(RemoteEndPoint is IPEndPoint iPEndPoint))
		{
			throw new InvalidOperationException("RemoteEndPoint is not set");
		}
		Log.Debug($"Send: {size} bytes");
		_client.sendQ.Enqueue(new FutariMsg
		{
			FutariCmd = FutariCmd.DATA_SEND,
			proto = _proto,
			data = buffer.View(offset, size).B64(),
			sid = ((_streamId == -1) ? ((int?)null) : new int?(_streamId)),
			src = _client.StubIP.ToU32(),
			sPort = _bindPort,
			dst = iPEndPoint.Address.ToU32(),
			dPort = iPEndPoint.Port
		});
		return size;
	}

	public int SendTo(byte[] buffer, int offset, int size, SocketFlags socketFlags, EndPoint remoteEP)
	{
		Log.Error("SendTo: Blocked");
		return 0;
	}

	public int Receive(byte[] buffer, int offset, int size, SocketFlags socketFlags, out SocketError errorCode)
	{
		if (buffer == null) throw new ArgumentNullException(nameof(buffer));
		if (offset < 0 || size < 0 || offset > buffer.Length - size) throw new ArgumentOutOfRangeException(nameof(size));
		errorCode = SocketError.Success;
		if (size == 0 || closed) return 0;
		long connectionKey = FutariClient.ConnectionKey(_streamId, _bindPort);
		if (pendingReceive == null)
		{
			if (!_client.tcpRecvQ.TryGetValue(connectionKey, out var queue) || !queue.TryDequeue(out var message))
			{
				if (!_client.closedStreams.ContainsKey(connectionKey)) errorCode = SocketError.WouldBlock;
				return 0;
			}
			try { pendingReceive = Convert.FromBase64String(message.data ?? ""); }
			catch (FormatException) { errorCode = SocketError.InvalidArgument; return 0; }
			pendingOffset = 0;
		}
		int copied = Math.Min(size, pendingReceive.Length - pendingOffset);
		Buffer.BlockCopy(pendingReceive, pendingOffset, buffer, offset, copied);
		if ((socketFlags & SocketFlags.Peek) == 0)
		{
			pendingOffset += copied;
			if (pendingOffset == pendingReceive.Length) pendingReceive = null;
		}
		return copied;
	}

	public int ReceiveFrom(byte[] buffer, SocketFlags socketFlags, ref EndPoint remoteEP)
	{
		Log.Error("ReceiveFrom: Blocked");
		return 0;
	}

	public void Close()
	{
		if (closed) return;
		closed = true;
		pendingReceive = null;
		if (_proto == ProtocolType.Tcp && _streamId != -1 && RemoteEndPoint is IPEndPoint remote)
		{
			_client.sendQ.Enqueue(new FutariMsg
			{
				FutariCmd = FutariCmd.CTL_TCP_CLOSE,
				proto = _proto,
				sid = _streamId,
				src = _client.StubIP.ToU32(),
				sPort = _bindPort,
				dst = remote.Address.ToU32(),
				dPort = remote.Port
			});
			long key = FutariClient.ConnectionKey(_streamId, _bindPort);
			_client.tcpRecvQ.TryRemove(key, out _);
			_client.acceptCallbacks.TryRemove(key, out _);
			_client.closedStreams.TryRemove(key, out _);
		}
	}

	public void Shutdown(SocketShutdown how)
	{
		Close();
	}
}
