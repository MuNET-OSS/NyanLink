using System.Linq;
using MelonLoader;

namespace HarmonyLib;

public static class Log
{
	private static readonly object _lock = new object();

	public const string BLACK = "\u001b[30m";

	public const string RED = "\u001b[31m";

	public const string GREEN = "\u001b[32m";

	public const string YELLOW = "\u001b[33m";

	public const string BLUE = "\u001b[34m";

	public const string MAGENTA = "\u001b[35m";

	public const string CYAN = "\u001b[36m";

	public const string WHITE = "\u001b[37m";

	public const string BRIGHT_BLACK = "\u001b[90m";

	public const string BRIGHT_RED = "\u001b[91m";

	public const string BRIGHT_GREEN = "\u001b[92m";

	public const string BRIGHT_YELLOW = "\u001b[93m";

	public const string BRIGHT_BLUE = "\u001b[94m";

	public const string BRIGHT_MAGENTA = "\u001b[95m";

	public const string BRIGHT_CYAN = "\u001b[96m";

	public const string BRIGHT_WHITE = "\u001b[97m";

	public const string RESET = "\u001b[0m";

	public const string PREFIX = "";

	private static string Norm(this string msg)
	{
		if (!string.IsNullOrEmpty(msg))
		{
			return new string(msg.Where((char ch) => !char.IsControl(ch)).ToArray());
		}
		return msg;
	}

	public static void Error(string msg)
	{
		lock (_lock)
		{
			MelonLogger.Error("\u001b[31mERROR \u001b[0m" + msg.Norm() + "\u001b[0m");
		}
	}

	public static void Warn(string msg)
	{
		lock (_lock)
		{
			MelonLogger.Warning("\u001b[33mWARN  \u001b[0m" + msg.Norm() + "\u001b[0m");
		}
	}

	public static void Debug(string msg)
	{
		if (!Futari.Debug)
		{
			return;
		}
		lock (_lock)
		{
			MelonLogger.Msg("\u001b[36mDEBUG \u001b[0m" + msg.Norm() + "\u001b[0m");
		}
	}

	public static void Info(string msg)
	{
		if (!Futari.Debug)
		{
			return;
		}
		lock (_lock)
		{
			if (msg.StartsWith("A001"))
			{
				msg = "\u001b[35m" + msg;
			}
			if (msg.StartsWith("A002"))
			{
				msg = "\u001b[36m" + msg;
			}
			MelonLogger.Msg("\u001b[32mINFO  \u001b[0m" + msg.Norm() + "\u001b[0m");
		}
	}
}
