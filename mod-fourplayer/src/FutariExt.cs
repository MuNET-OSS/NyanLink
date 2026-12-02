using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HarmonyLib;
using PartyLink;

public static class FutariExt
{
	private static uint HashStringToUInt(string input)
	{
		using MD5 mD = MD5.Create();
		byte[] array = mD.ComputeHash(Encoding.UTF8.GetBytes(input));
		return (uint)(((array[0] & 0xFF) << 24) | ((array[1] & 0xFF) << 16) | ((array[2] & 0xFF) << 8) | (array[3] & 0xFF));
	}

	public static uint KeychipToStubIp(string keychip)
	{
		return HashStringToUInt(keychip);
	}

	public static IPAddress ToIP(this uint val)
	{
		return new IPAddress(new IpAddress(val).GetAddressBytes());
	}

	public static uint ToU32(this IPAddress ip)
	{
		return ip.ToNetworkByteOrderU32();
	}

	public static void Do<T>(this T x, Action<T> f)
	{
		f(x);
	}

	public static R Let<T, R>(this T x, Func<T, R> f)
	{
		return f(x);
	}

	public static T Also<T>(this T x, Action<T> f)
	{
		f(x);
		return x;
	}

	public static List<T> Each<T>(this IEnumerable<T> enu, Action<T> f)
	{
		return enu.ToList().Also(delegate(List<T> x)
		{
			x.ForEach(f);
		});
	}

	public static byte[] View(this byte[] buffer, int offset, int size)
	{
		byte[] array = new byte[size];
		Array.Copy(buffer, offset, array, 0, size);
		return array;
	}

	public static string B64(this byte[] buffer)
	{
		return Convert.ToBase64String(buffer);
	}

	public static byte[] B64(this string str)
	{
		return Convert.FromBase64String(str);
	}

	public static V? Get<K, V>(this ConcurrentDictionary<K, V> dict, K key) where V : class
	{
		dict.TryGetValue(key, out V value);
		return value;
	}

	public static void Call(this object obj, string method, params object[] args)
	{
		obj.GetType().GetMethod(method)?.Invoke(obj, args);
	}

	public static uint MyStubIP()
	{
		return KeychipToStubIp(FutariClient.Instance.keychip);
	}

	public static string Post(this string url, string body)
	{
		using WebClient webClient = new WebClient();
		webClient.Encoding = Encoding.UTF8;
		webClient.Headers.Add("Content-Type", "application/json");
		return webClient.UploadString(new Uri(url), body);
	}

	public static void PostAsync(this string url, string body, UploadStringCompletedEventHandler? callback = null)
	{
		WebClient webClient = new WebClient();
		webClient.UploadStringCompleted += delegate(object sender, UploadStringCompletedEventArgs args)
		{
			try { callback?.Invoke(sender, args); }
			finally { webClient.Dispose(); }
		};
		webClient.Encoding = Encoding.UTF8;
		webClient.Headers.Add("Content-Type", "application/json");
		try { webClient.UploadStringAsync(new Uri(url), body); }
		catch { webClient.Dispose(); throw; }
	}

	public static string Get(this string url)
	{
		using WebClient webClient = new WebClient();
		webClient.Encoding = Encoding.UTF8;
		return webClient.DownloadString(new Uri(url));
	}

	public static void GetAsync(this string url, DownloadStringCompletedEventHandler? callback = null)
	{
		WebClient webClient = new WebClient();
		webClient.DownloadStringCompleted += delegate(object sender, DownloadStringCompletedEventArgs args)
		{
			try { callback?.Invoke(sender, args); }
			finally { webClient.Dispose(); }
		};
		webClient.Encoding = Encoding.UTF8;
		try { webClient.DownloadStringAsync(new Uri(url)); }
		catch { webClient.Dispose(); throw; }
	}

	public static Thread Interval(this int delay, Action action, bool stopOnError = false, Action<Exception>? error = null, Action? final = null, string? name = null)
	{
		return new Thread((ThreadStart)delegate
		{
			if (name == null)
			{
				name = $"Interval {Thread.CurrentThread.ManagedThreadId} for {action}";
			}
			try
			{
				while (!Futari.stopping)
				{
					try
					{
						Thread.Sleep(delay);
						action();
					}
					catch (ThreadInterruptedException)
					{
						break;
					}
					catch (Exception arg)
					{
						if (stopOnError)
						{
							throw;
						}
						Log.Error($"Error in {name}: {arg}");
					}
				}
			}
			catch (Exception ex2)
			{
				Log.Error($"Fatal error in {name}: {ex2}");
				error?.Invoke(ex2);
			}
			finally
			{
				Log.Warn(name + " stopped");
				final?.Invoke();
			}
		}).Also(delegate(Thread x)
		{
			x.IsBackground = true;
			x.Start();
		});
	}
}
