using System.IO;
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;

namespace WorldLink;

public class Config
{
	public string LobbyUrl { get; set; }

	public string RelayUrl { get; set; }

	public bool Debug { get; set; }
}

public class Core : MelonMod
{
	public static Config Config;
	private HarmonyLib.Harmony patches;

	public override void OnInitializeMelon()
	{
		base.LoggerInstance.Msg("Loading config...");
		Config = TomletShim.To<Config>(File.ReadAllText("WorldLink.toml"));
		base.LoggerInstance.Msg("Installing four-machine single-player patches...");
		patches = new HarmonyLib.Harmony("nyanlink.fourplayer.client.v1");
		try
		{
			FourMachineProtocol.Initialize();
			GhostSafetyPatch.Apply(patches);
			FourPlayerMapping.Apply(patches);
			LiveScoreOverlay.Apply(patches);
			ReadyInfoProtocol.Apply(patches);
			ReadyInfoOverlay.Apply(patches);
			LocalTestControl.Apply(patches);
			LobbyRecruitSync.Apply(patches);
			RecruitSongSafety.Apply(patches);
			Futari.OnBeforePatch();
			patches.PatchAll(typeof(Futari));
			VerifyLegacyHooks();
			base.LoggerInstance.Msg("NyanLink 4P initialized. All machines must use this plugin version and enter on 1P.");
		}
		catch
		{
			Futari.stopping = true;
			LobbyRecruitSync.Shutdown();
			patches.UnpatchSelf();
			FourMachineProtocol.Rollback();
			throw;
		}
	}

	public override void OnDeinitializeMelon()
	{
		Futari.stopping = true;
		LobbyRecruitSync.Shutdown();
		LocalTestControl.Shutdown();
		ReadyInfoOverlay.Reset();
		LiveScoreOverlay.Reset();
		base.OnDeinitializeMelon();
	}

	public override void OnUpdate()
	{
		LocalTestControl.Update();
	}

	private void VerifyLegacyHooks()
	{
		var installed = patches.GetPatchedMethods()
			.Select(HarmonyLib.Harmony.GetPatchInfo)
			.Where(info => info != null)
			.SelectMany(info => info.Prefixes.Concat(info.Postfixes))
			.Where(patch => patch.owner == patches.Id)
			.Select(patch => patch.PatchMethod).ToArray();
		var expected = typeof(Futari).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			.Where(method => method.IsDefined(typeof(HarmonyPrefix), false) || method.IsDefined(typeof(HarmonyPostfix), false)).ToArray();
		var missing = expected.Where(method => !installed.Contains(method)).Select(method => method.Name).ToArray();
		if (missing.Length != 0)
			throw new InvalidOperationException("NyanLink hooks were not installed: " + string.Join(", ", missing));
		base.LoggerInstance.Msg("Verified " + expected.Length + " original NyanLink hooks, including status display and relay sockets.");
	}
}
