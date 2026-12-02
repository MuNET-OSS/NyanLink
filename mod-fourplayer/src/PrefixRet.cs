using System;

public static class PrefixRet
{
	public const bool BLOCK_ORIGINAL = false;

	public const bool RUN_ORIGINAL = true;

	public static bool Run(Action action)
	{
		return FutariExt.Also(x: true, delegate
		{
			action();
		});
	}

	public static bool Block(Action action)
	{
		return FutariExt.Also(x: false, delegate
		{
			action();
		});
	}
}
