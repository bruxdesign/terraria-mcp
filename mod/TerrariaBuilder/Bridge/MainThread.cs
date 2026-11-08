using System;
using System.Threading;
using Terraria;
using Terraria.ModLoader;

namespace TerrariaBuilder.Bridge
{
	// Runs work on the game's main thread and waits for the result.
	// Anything that reads or changes the world, chat or players must go through here:
	// touching them from the listener's thread can crash the game or corrupt the save.
	// Main.QueueMainThreadAction runs even while single-player is paused.
	internal static class MainThread
	{
		public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

		public static bool TryRun<T>(Func<T> work, out T result, out string error)
		{
			// Not disposed on purpose: if we time out, the action may still run later and Set() it.
			var done = new ManualResetEventSlim(false);
			T value = default;
			Exception failure = null;

			Main.QueueMainThreadAction(() => {
				try {
					value = work();
				}
				catch (Exception e) {
					failure = e;
				}
				finally {
					done.Set();
				}
			});

			if (!done.Wait(Timeout)) {
				result = default;
				error = $"the game didn't respond within {Timeout.TotalSeconds:0} seconds (is it frozen or still loading?)";
				return false;
			}

			if (failure != null) {
				ModContent.GetInstance<TerrariaBuilder>().Logger.Error("Command failed on the main thread", failure);
				result = default;
				error = $"internal error: {failure.Message}";
				return false;
			}

			result = value;
			error = null;
			return true;
		}
	}
}
