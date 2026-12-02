using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Tomlet;

namespace WorldLink;

public static class TomletShim
{
	private static MethodInfo methodOld;

	private static MethodInfo methodNew;

	static TomletShim()
	{
		IEnumerable<MethodInfo> source = from it in typeof(TomletMain).GetMethods(BindingFlags.Static | BindingFlags.Public)
			where it.Name == "To"
			select it;
		methodOld = source.FirstOrDefault((MethodInfo it) => it.GetParameters().Length == 1 && it.GetParameters()[0].ParameterType == typeof(string));
		methodNew = source.FirstOrDefault((MethodInfo it) => it.GetParameters().Length == 2 && it.GetParameters()[0].ParameterType == typeof(string));
	}

	public static T To<T>(string toml)
	{
		if (methodOld != null)
		{
			return (T)methodOld.MakeGenericMethod(typeof(T)).Invoke(null, new object[1] { toml });
		}
		if (methodNew != null)
		{
			return (T)methodNew.MakeGenericMethod(typeof(T)).Invoke(null, new object[2] { toml, null });
		}
		throw new InvalidOperationException("Tomlet methods not found. Please ensure you are using the correct version of Tomlet.");
	}
}
