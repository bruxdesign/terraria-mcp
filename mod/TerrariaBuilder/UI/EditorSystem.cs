using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;

namespace TerrariaBuilder.UI
{
	// Shows the request editor. Client only; everything is released on unload so a Build + Reload
	// doesn't keep the old mod in memory.
	public class EditorSystem : ModSystem
	{
		internal static UserInterface Interface;
		internal static RequestEditorState State;

		public static bool IsOpen => Interface?.CurrentState != null;

		public override void Load()
		{
			if (Main.dedServ)
				return;
			Interface = new UserInterface();
			State = new RequestEditorState();
			State.Activate();
		}

		public override void Unload()
		{
			Close();
			Interface = null;
			State = null;
		}

		public override void OnWorldUnload() => Close();

		public static void Open(string text = null)
		{
			if (Interface == null)
				return;
			if (text != null)
				State.SetText(text);
			State.WaitForRelease = true;
			Main.clrInput();
			Interface.SetState(State);
		}

		public static void Close()
		{
			if (Interface?.CurrentState != null)
				Interface.SetState(null);
			if (State != null && Main.CurrentInputTextTakerOverride == State)
				Main.CurrentInputTextTakerOverride = null;
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (IsOpen)
				Interface.Update(gameTime);
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			int at = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			if (at < 0)
				return;
			layers.Insert(at, new LegacyGameInterfaceLayer("TerrariaBuilder: Request Editor", () => {
				if (IsOpen)
					Interface.Draw(Main.spriteBatch, new GameTime());
				return true;
			}, InterfaceScaleType.UI));
		}
	}
}
