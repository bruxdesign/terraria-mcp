using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Chat;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Commands
{
	// give_items: hands the player items, coins included. A cheat, so it's off until the player
	// switches it on (Mod Configuration: "Let Claude give items"), and it can't be undone: once
	// an item is in the inventory it can be used, sold or stored.
	//
	// {"items": [{"item": "Platinum Coin", "amount": 5}, {"item": 4956, "amount": 1}]}
	internal static class GiveItems
	{
		public const int MaxKinds = 10;
		public const int MaxAmount = 9999;
		public const int MaxStacks = 50;   // the player's inventory size

		public static CommandResult Run(Args args)
		{
			JsonArray list = args.List("items");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (list.Count == 0)
				return CommandResult.Fail("\"items\" is empty");
			if (list.Count > MaxKinds)
				return CommandResult.Fail($"at most {MaxKinds} kinds of item per call (got {list.Count})");

			return CommandRouter.OnMain(() => {
				if (Main.gameMenu)
					return CommandResult.Fail(WorldQuery.NotInWorld);
				if (!ModContent.GetInstance<BridgeConfig>().AllowGiveItems)
					return CommandResult.Fail("giving items is switched off. The player can switch it on in Settings > Mod Configuration > " +
						"Terraria Builder (\"Let Claude give items\"); it's off by default because it's a cheat and can't be undone.");

				// Check everything first, so a bad entry gives nothing at all.
				var gifts = new List<(ItemInfo Item, int Amount, int MaxStack)>();
				int stacks = 0;
				foreach (JsonNode entry in list) {
					if (entry is not JsonObject o)
						return CommandResult.Fail("each entry of \"items\" must be an object like {\"item\": \"Platinum Coin\", \"amount\": 5}");
					var e = new Args(o);
					int amount = e.Int("amount", 1, MaxAmount, fallback: 1);
					if (e.Failed)
						return CommandResult.Fail(e.Error);
					if (!Names.TryResolveItem(o["item"], out ItemInfo item, out string error))
						return CommandResult.Fail(error);
					int maxStack = ContentSamples.ItemsByType.TryGetValue(item.Id, out Item sample) ? Math.Max(1, sample.maxStack) : 1;
					stacks += (amount + maxStack - 1) / maxStack;
					gifts.Add((item, amount, maxStack));
				}
				if (stacks > MaxStacks)
					return CommandResult.Fail($"that's {stacks} inventory slots' worth; at most {MaxStacks} per call (items that don't stack " +
						"take a slot each). Ask for fewer, or give them over several calls.");

				Player player = Main.LocalPlayer;
				var given = new JsonArray();
				foreach (var (item, amount, maxStack) in gifts) {
					for (int left = amount; left > 0; left -= maxStack)
						player.QuickSpawnItem(player.GetSource_GiftOrReward(), item.Id, Math.Min(left, maxStack));
					given.Add(new JsonObject { ["item"] = item.Name, ["item_id"] = item.Id, ["amount"] = amount });
					ModContent.GetInstance<TerrariaBuilder>().Logger.Info($"give_items: {amount} x {item.Name} ({item.Id})");
				}

				return CommandResult.Success(new JsonObject {
					["given"] = given,
					["note"] = "The items appear at the player and are picked up; if the inventory is full, they stay on the " +
						"ground at the player's feet. Gifts can't be undone (undo only covers builds).",
				});
			});
		}
	}
}
