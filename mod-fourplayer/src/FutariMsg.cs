using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;

public struct FutariMsg
{
	public FutariCmd FutariCmd;

	public ProtocolType? proto;

	public int? sid;

	public uint? src;

	public int? sPort;

	public uint? dst;

	public int? dPort;

	public string? data;

	public override string ToString()
	{
		int? num = ((!proto.HasValue) ? ((int?)null) : new int?((int)proto.Value));
		object[] source = new object[17]
		{
			1,
			(int)FutariCmd,
			num,
			sid,
			src,
			sPort,
			dst,
			dPort,
			null,
			null,
			null,
			null,
			null,
			null,
			null,
			null,
			data
		};
		return string.Join(",", source.Select((object x) => x ?? "")).TrimEnd(',');
	}

	private static T? Parse<T>(string[] fields, int i) where T : struct
	{
		if (fields.Length > i && !(fields[i] == ""))
		{
			return (T)Convert.ChangeType(fields[i], typeof(T));
		}
		return null;
	}

	public static FutariMsg FromString(string str)
	{
		string[] array = str.Split(',');
		return new FutariMsg
		{
			FutariCmd = (FutariCmd)(Parse<int>(array, 1) ?? throw new InvalidOperationException("cmd is required")),
			proto = Parse<int>(array, 2)?.Let((int it) => (ProtocolType)it),
			sid = Parse<int>(array, 3),
			src = Parse<uint>(array, 4),
			sPort = Parse<int>(array, 5),
			dst = Parse<uint>(array, 6),
			dPort = Parse<int>(array, 7),
			data = string.Join(",", array.Skip(16))
		};
	}

	public string ToReadableString()
	{
		List<string> list = new List<string> { FutariCmd.ToString() };
		if (proto.HasValue)
		{
			list.Add(proto.ToString());
		}
		if (sid.HasValue)
		{
			list.Add($"Stream: {sid}");
		}
		if (src.HasValue)
		{
			list.Add($"Src: {src?.ToIP()}:{sPort}");
		}
		if (dst.HasValue)
		{
			list.Add($"Dst: {dst?.ToIP()}:{dPort}");
		}
		if (!string.IsNullOrEmpty(data))
		{
			try
			{
				list.Add(Encoding.UTF8.GetString(data.B64()));
			}
			catch
			{
				list.Add(data);
			}
		}
		return string.Join(" | ", list);
	}
}
