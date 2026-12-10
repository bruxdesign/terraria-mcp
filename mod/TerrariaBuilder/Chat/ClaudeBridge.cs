using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Microsoft.Xna.Framework;
using Terraria;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Chat
{
	// Runs Claude Code headless for a /mcp request and posts its answer to chat.
	//
	// Anything typed into chat becomes a prompt to a program on this PC, so every run is locked down:
	//   --tools ""                         no built-in tools at all (shell, files, web, agents)
	//   --restricted                       a second layer: no code-running tools, user/project settings ignored
	//   --mcp-config ... --strict-mcp-config   the Terraria MCP server and nothing else
	//   --allowedTools mcp__terraria__*    the Terraria tools run without asking
	//   --permission-mode dontAsk, --permission-prompts none   anything else is denied, never asked
	//   --disable-slash-commands           no skills
	//   an empty working folder            no project files or instructions
	// And when the run starts, the tool list Claude Code reports is checked: anything that isn't a
	// Terraria tool stops the run.
	internal static class ClaudeBridge
	{
		private const string ToolPrefix = "mcp__terraria__";

		private static string SystemPrompt(string style) =>
			"You are Claude, building in the player's Terraria world. The player talks to you through " +
			"in-game chat with /mcp, and your final reply is shown in that chat.\n\n" +
			"You only have the terraria tools. You cannot read or change files, run commands, browse the " +
			"web or use anything outside this Terraria world. If asked to, say briefly that you can't, " +
			"because you only have tools for building in Terraria.\n\n" +
			"How to work: each request ends with the game context (the same as get_context) taken when " +
			"it was sent, so you don't need get_context first. If there's no game context (nobody is in the world, e.g. a request typed into a server's console), build where the request says. Look at the site before you build " +
			"(read_area summary, or render_area), build near the player unless they say where, and never " +
			"over chests, signs or other protected objects. Work in few, large steps: plan the whole " +
			"structure, then place it with one or a few place_blueprint calls rather than many small edits, " +
			"and skip reads you don't need. After building, check it once with render_area (and " +
			"check_housing for houses); fix real problems, don't polish forever. If a call is refused, read " +
			"the reason and adjust. One request may change at most 60,000 tiles.\n\n" +
			"Make it look good, not just correct: a foundation sitting on the ground, a frame or trim in a " +
			"contrasting material, sloped roofs, windows (glass walls), background walls inside, platforms " +
			"between floors, light inside, and symmetry where it suits. " +
			(string.IsNullOrWhiteSpace(style) ? "" : $"Unless the player asks for something else, build in this style: {style.Trim()}") +
			"\n\n" +
			"If the player asks for items (coins, weapons, materials...), give_items can hand them over if they've switched " +
			"it on; if it's off, tell them where to switch it on. Don't give items nobody asked for.\n\n" +
			"Your reply: 1 to 3 short sentences of plain text. No markdown, no lists, no headings. Say what " +
			"you built and where (e.g. \"just to your right\"), and mention anything that didn't work. " +
			"The player can type /mcp undo to take back everything from this request.";

		private static readonly object Gate = new();
		private static Run _current;
		private static string _sessionId;
		private static volatile bool _unloading;
		private static long _lastPostTicks;

		public static bool IsRunning { get { lock (Gate) return _current != null; } }
		public static bool HasConversation { get { lock (Gate) return _sessionId != null; } }

		public static double RunningSeconds {
			get { lock (Gate) return _current == null ? 0 : (DateTime.UtcNow - _current.Started).TotalSeconds; }
		}

		private sealed class Run
		{
			public Process Process;
			public DateTime Started;
			public bool Resumed;
			public bool ShowSteps;
			public Timer Timeout;
			public Timer Heartbeat;
			public Thread Reader;
			public int Group;
			public readonly Dictionary<string, string> ToolNames = new();
			public string StopReason;
			public string PendingText;
			public string ResultText;
			public bool ResultIsError;
			public string ResultSubtype;
			public string SessionId;
			public int Steps;
			public readonly StringBuilder Stderr = new();
		}

		// Starts a run. Returns null if it started, or a reason it couldn't. Call on the main thread.
		public static string Start(string request)
		{
			if (_unloading)
				return "the mod is unloading";
			lock (Gate) {
				if (_current != null)
					return $"Claude is still working on the last request ({RunningSecondsLocked():0} s so far). Wait for it, or type /mcp stop.";
			}

			BridgeSettings config = Host.BridgeSettings;
			string claude = FindClaude(config.ClaudePath, out string claudeError);
			if (claude == null)
				return claudeError;
			string python = (config.McpServerPython ?? "").Trim().Trim('"');
			if (python.Length == 0 || !File.Exists(python))
				return $"the MCP server's Python wasn't found at \"{python}\". Set it in {Host.SettingsWhere}.";

			string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TerrariaBuilder");
			string workDir = Path.Combine(home, "workdir");
			string mcpConfig = Path.Combine(home, "terraria.json");
			try {
				Directory.CreateDirectory(workDir);
				var servers = new JsonObject {
					["mcpServers"] = new JsonObject {
						["terraria"] = new JsonObject {
							["command"] = python,
							["args"] = new JsonArray("-m", "terraria_builder_mcp.server"),
							// Reach the listener this bridge belongs to, whatever port it uses.
							["env"] = new JsonObject { ["TERRARIA_BUILDER_PORT"] = CommandListener.Port.ToString() },
						},
					},
				};
				File.WriteAllText(mcpConfig, servers.ToJsonString(), new UTF8Encoding(false));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				return $"couldn't set up the bridge folder {home}: {e.Message}";
			}

			string session;
			lock (Gate)
				session = _sessionId;

			var psi = new ProcessStartInfo(claude) {
				WorkingDirectory = workDir,
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				StandardInputEncoding = new UTF8Encoding(false),
				StandardOutputEncoding = Encoding.UTF8,
				StandardErrorEncoding = Encoding.UTF8,
			};
			foreach (string a in new[] {
				"-p", "--output-format", "stream-json", "--verbose",
				"--tools", "",
				"--restricted",
				"--mcp-config", mcpConfig, "--strict-mcp-config",
				"--allowedTools", ToolPrefix + "*",
				"--permission-mode", "dontAsk", "--permission-prompts", "none",
				"--disable-slash-commands",
				"--setting-sources", "",
				"--system-prompt", SystemPrompt(config.BuildStyle),
			})
				psi.ArgumentList.Add(a);
			string model = (config.Model ?? "").Trim();
			if (model.Length > 0) {
				psi.ArgumentList.Add("--model");
				psi.ArgumentList.Add(model);
			}
			string effort = (config.Effort ?? "").Trim().ToLowerInvariant();
			if (effort is "low" or "medium" or "high" or "xhigh" or "max") {
				psi.ArgumentList.Add("--effort");
				psi.ArgumentList.Add(effort);
			}
			if (session != null) {
				psi.ArgumentList.Add("--resume");
				psi.ArgumentList.Add(session);
			}
			// Don't let the game's environment change how Claude Code signs in or behaves
			// (an API key here would bill the API instead of using the Claude sign-in).
			foreach (string key in psi.Environment.Keys.ToList()) {
				if (key.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) ||
					key.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase) ||
					key.Equals("AI_AGENT", StringComparison.OrdinalIgnoreCase))
					psi.Environment.Remove(key);
			}

			var run = new Run {
				Started = DateTime.UtcNow,
				Resumed = session != null,
				ShowSteps = config.ShowSteps,
			};
			try {
				run.Process = Process.Start(psi);
			}
			catch (Exception e) when (e is Win32Exception or InvalidOperationException) {
				return $"couldn't start Claude Code ({claude}): {e.Message}";
			}
			if (run.Process == null)
				return $"couldn't start Claude Code ({claude})";

			// Everything this request builds is one group, so /mcp undo can take it all back.
			run.Group = UndoStack.BeginGroup();
			lock (Gate)
				_current = run;
			Host.LogInfo($"Claude bridge: started {(run.Resumed ? "a follow-up" : "a new conversation")} (pid {run.Process.Id}, undo group {run.Group})");

			run.Process.ErrorDataReceived += (_, e) => {
				if (e.Data == null)
					return;
				lock (run.Stderr) {
					if (run.Stderr.Length < 8000)
						run.Stderr.AppendLine(e.Data);
				}
			};
			run.Process.BeginErrorReadLine();

			try {
				run.Process.StandardInput.Write(request + ContextNote());
				run.Process.StandardInput.Close();
			}
			catch (IOException e) {
				Host.LogWarn($"Claude bridge: couldn't send the request: {e.Message}");
			}

			int minutes = Math.Clamp(config.TimeoutMinutes, 1, 30);
			run.Timeout = new Timer(_ => Kill(run, $"it ran past the {minutes}-minute time limit"), null,
				TimeSpan.FromMinutes(minutes), System.Threading.Timeout.InfiniteTimeSpan);
			_lastPostTicks = DateTime.UtcNow.Ticks;
			if (run.ShowSteps) {
				run.Heartbeat = new Timer(_ => {
					if (new TimeSpan(DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastPostTicks)).TotalSeconds >= 25)
						Post($"  ... still thinking ({(DateTime.UtcNow - run.Started).TotalSeconds:0} s)", ChatColors.Dim);
				}, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
			}
			run.Reader = new Thread(() => ReadOutput(run)) { IsBackground = true, Name = "Claude bridge" };
			run.Reader.Start();
			return null;
		}

		// The game context as it is now, so Claude doesn't need a get_context call to start.
		private static string ContextNote()
		{
			CommandResult ctx = ContextCommand.Run();
			if (!ctx.Ok || ctx.Value is not JsonObject obj)
				return "";
			obj.Remove("coordinates");
			return $"\n\n(Game context when this was sent, same as get_context: {obj.ToJsonString()})";
		}

		// /mcp stop. Returns false if nothing was running.
		public static bool Stop(string reason = "you stopped it")
		{
			Run run;
			lock (Gate)
				run = _current;
			if (run == null)
				return false;
			Kill(run, reason);
			return true;
		}

		// /mcp new. Returns a reason if it can't right now.
		public static string NewConversation()
		{
			lock (Gate) {
				if (_current != null)
					return "Claude is still working. Type /mcp stop first.";
				_sessionId = null;
			}
			return null;
		}

		// Leaving the world: stop any run and forget the conversation (it was about this world).
		public static void OnWorldUnload()
		{
			Stop("you left the world");
			lock (Gate)
				_sessionId = null;
		}

		// Build + Reload or quitting: nothing from this run may outlive the mod.
		public static void Unload()
		{
			_unloading = true;
			Run run;
			lock (Gate)
				run = _current;
			if (run != null) {
				Kill(run, "the mod is unloading");
				run.Reader?.Join(3000);
			}
			lock (Gate) {
				_current = null;
				_sessionId = null;
			}
		}

		private static void Kill(Run run, string reason)
		{
			lock (Gate) {
				if (_current != run)
					return;
				run.StopReason ??= reason;
			}
			try {
				if (!run.Process.HasExited)
					run.Process.Kill(entireProcessTree: true);
			}
			catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) {
				Host.LogWarn($"Claude bridge: couldn't stop Claude Code: {e.Message}");
			}
		}

		private static void ReadOutput(Run run)
		{
			try {
				string line;
				while ((line = run.Process.StandardOutput.ReadLine()) != null) {
					JsonNode msg;
					try {
						msg = JsonNode.Parse(line);
					}
					catch (JsonException) {
						continue;
					}
					if (msg is JsonObject obj)
						Handle(run, obj);
				}
				run.Process.WaitForExit();
			}
			catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) {
				Host.LogWarn($"Claude bridge: lost Claude Code's output: {e.Message}");
			}
			Finish(run);
		}

		private static void Handle(Run run, JsonObject msg)
		{
			string type = Str(msg["type"]);
			switch (type) {
				case "system" when Str(msg["subtype"]) == "init": {
					run.SessionId = Str(msg["session_id"]) ?? run.SessionId;
					// Belt and braces: the flags should leave only Terraria tools. If anything else
					// shows up (a Claude Code update changed a flag, say), stop before Claude acts.
					var extra = (msg["tools"] as JsonArray ?? new JsonArray())
						.Select(t => Str(t) ?? "")
						.Where(t => !t.StartsWith(ToolPrefix, StringComparison.Ordinal))
						.ToList();
					var servers = (msg["mcp_servers"] as JsonArray ?? new JsonArray())
						.Select(s => Str(s?["name"]) ?? "")
						.Where(n => n != "terraria")
						.ToList();
					if (extra.Count > 0 || servers.Count > 0) {
						string what = string.Join(", ", extra.Concat(servers).Take(6));
						Host.LogError($"Claude bridge: Claude Code started with more than the Terraria tools: {what}", null);
						Kill(run, $"Claude Code started with tools beyond the Terraria ones ({what}), so it was stopped for safety");
					}
					break;
				}

				case "assistant":
					if (msg["message"]?["content"] is not JsonArray content)
						break;
					foreach (JsonNode block in content) {
						switch (Str(block?["type"])) {
							case "text":
								FlushPending(run);
								run.PendingText = Str(block["text"]);
								break;
							case "tool_use":
								FlushPending(run);
								run.Steps++;
								string id = Str(block["id"]);
								if (id != null)
									run.ToolNames[id] = Str(block["name"]);
								break;
						}
					}
					break;

				// Tool results come back in "user" messages: report what each step did.
				case "user":
					if (!run.ShowSteps || msg["message"]?["content"] is not JsonArray results)
						break;
					foreach (JsonNode block in results) {
						if (Str(block?["type"]) != "tool_result")
							continue;
						run.ToolNames.TryGetValue(Str(block["tool_use_id"]) ?? "", out string tool);
						bool isError = block["is_error"] is JsonValue ev && ev.TryGetValue(out bool eb) && eb;
						string line = Summarize(tool, isError, ResultText(block["content"]));
						if (line != null)
							Post($"  ... {line}", ChatColors.Dim);
					}
					break;

				case "result":
					run.ResultText = Str(msg["result"]);
					run.ResultIsError = msg["is_error"] is JsonValue v && v.TryGetValue(out bool b) && b;
					run.ResultSubtype = Str(msg["subtype"]);
					run.SessionId = Str(msg["session_id"]) ?? run.SessionId;
					run.PendingText = null; // the result repeats the last text
					break;
			}
		}

		// Text Claude wrote before another step: show it as progress.
		private static void FlushPending(Run run)
		{
			if (run.ShowSteps && !string.IsNullOrWhiteSpace(run.PendingText))
				PostLines(run.PendingText, ChatColors.Dim, prefix: "  ", maxLines: 3);
			run.PendingText = null;
		}

		private static void Finish(Run run)
		{
			run.Timeout?.Dispose();
			run.Heartbeat?.Dispose();
			if (!_unloading) {
				Host.RunOnMainThread(() => {
					if (UndoStack.CurrentGroup == run.Group)
						UndoStack.EndGroup();
				});
			}
			string stderr;
			lock (run.Stderr)
				stderr = run.Stderr.ToString().Trim();
			int exit = -1;
			try {
				exit = run.Process.ExitCode;
			}
			catch (InvalidOperationException) { }
			double seconds = (DateTime.UtcNow - run.Started).TotalSeconds;

			bool lostConversation = run.Resumed && stderr.Contains("No conversation found", StringComparison.OrdinalIgnoreCase);
			lock (Gate) {
				if (_current == run)
					_current = null;
				if (lostConversation)
					_sessionId = null;
				else if (run.SessionId != null && !_unloading)
					_sessionId = run.SessionId;
			}
			run.Process.Dispose(); // after clearing _current, so Kill can't reach a disposed process

			Host.LogInfo($"Claude bridge: finished in {seconds:0.0} s, {run.Steps} steps, exit {exit}, " +
				$"result {run.ResultSubtype ?? "none"}{(run.StopReason != null ? ", stopped: " + run.StopReason : "")}");
			if (_unloading)
				return;

			if (run.StopReason != null) {
				Post($"Stopped: {run.StopReason}. Anything already built stays; /mcp undo takes back the last build.", ChatColors.Warn);
			}
			else if (run.ResultText != null && !run.ResultIsError) {
				PostLines(run.ResultText, ChatColors.Claude, prefix: "[Claude] ", maxLines: 8);
				Post($"  ({seconds:0} s, {run.Steps} steps)", ChatColors.Dim);
			}
			else if (run.ResultText != null) {
				PostLines($"Claude couldn't finish: {run.ResultText}", ChatColors.Error, prefix: "", maxLines: 4);
			}
			else if (lostConversation) {
				Post("The previous conversation couldn't be found, so the next /mcp starts a fresh one. Please send that again.", ChatColors.Warn);
			}
			else {
				string why = LastLine(stderr) ?? $"exit code {exit}";
				Post($"Claude Code stopped without an answer: {why}", ChatColors.Error);
				Host.LogWarn($"Claude bridge stderr:\n{stderr}");
			}
		}

		// One short progress line for a finished tool call, e.g. "building: 312 tiles changed".
		private static string Summarize(string tool, bool isError, string text)
		{
			if (tool == null || !tool.StartsWith(ToolPrefix, StringComparison.Ordinal))
				return null;
			string name = tool[ToolPrefix.Length..];
			string step = name switch {
				"get_context" => "looked around",
				"read_area" => "read the area",
				"render_area" => "took a look",
				"lookup_items" => "looked up items",
				"place_blueprint" => "building",
				"set_tiles" => "placing blocks",
				"clear_area" => "clearing space",
				"place_walls" => "placing walls",
				"paint_area" => "painting",
				"place_furniture" => "furniture",
				"place_liquid" => "liquid",
				"check_housing" => "housing check",
				"undo_last" => "undo",
				"say" => null, // say posts its own message
				_ => name.Replace('_', ' '),
			};
			if (step == null)
				return null;
			if (isError)
				return name is "place_blueprint" or "set_tiles" or "clear_area" or "place_walls" or "paint_area" or "place_furniture" or "place_liquid"
					? $"{step}: refused, adjusting"
					: $"{step}: didn't work, adjusting";

			// Only parse what looks like a JSON object: tModLoader logs every caught exception,
			// and results can be plain text (e.g. "[Image: ...]" for render_area).
			JsonObject r = null;
			if (text != null && text.TrimStart().StartsWith('{')) {
				try {
					r = JsonNode.Parse(text) as JsonObject;
				}
				catch (JsonException) { }
			}
			if (r == null)
				return step;

			int Num(string key) => r[key] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
			switch (name) {
				case "check_housing":
					return r["valid"] is JsonValue hv && hv.TryGetValue(out bool valid) && valid ? "housing check: valid" : "housing check: not valid yet";
				case "undo_last":
					return "undid a step";
				default:
					if (r["changed"] == null)
						return step;
					string unit = name == "place_furniture" ? "pieces placed" : "tiles changed";
					int failed = Num("failed");
					return $"{step}: {Num("changed"):N0} {unit}{(failed > 0 ? $", {failed} failed" : "")}";
			}
		}

		// A tool_result's content: a string, or a list of {type: text, text} blocks.
		private static string ResultText(JsonNode content)
		{
			if (Str(content) is { } s)
				return s;
			if (content is not JsonArray parts)
				return null;
			return string.Concat(parts.Select(p => Str(p?["type"]) == "text" ? Str(p["text"]) : ""));
		}

		// Posts text to chat from any thread, without markdown, a few lines at most.
		private static void PostLines(string text, Color color, string prefix, int maxLines)
		{
			var lines = Plain(text)
				.Split('\n')
				.Select(l => l.Trim())
				.Where(l => l.Length > 0)
				.ToList();
			if (lines.Count > maxLines) {
				lines = lines.Take(maxLines).ToList();
				lines[^1] += " ...";
			}
			for (int i = 0; i < lines.Count; i++)
				Post((i == 0 ? prefix : new string(' ', prefix.Length)) + Clip(lines[i], 400), color);
		}

		private static void Post(string text, Color color)
		{
			if (_unloading)
				return;
			Interlocked.Exchange(ref _lastPostTicks, DateTime.UtcNow.Ticks);
			Host.RunOnMainThread(() => {
				if (!_unloading && Host.InWorld)
					Host.Post(text, color);
			});
		}

		private static string Plain(string text) =>
			(text ?? "")
				.Replace("\r", "")
				.Replace("**", "")
				.Replace("__", "")
				.Replace("`", "")
				.Replace("### ", "")
				.Replace("## ", "")
				.Replace("# ", "");

		private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 3)] + "...";

		private static string LastLine(string s) =>
			string.IsNullOrWhiteSpace(s) ? null : s.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);

		private static string Str(JsonNode node) =>
			node is JsonValue v && v.TryGetValue(out string s) ? s : null;

		private static double RunningSecondsLocked() =>
			_current == null ? 0 : (DateTime.UtcNow - _current.Started).TotalSeconds;

		private static string FindClaude(string configured, out string error)
		{
			error = null;
			configured = (configured ?? "").Trim().Trim('"');
			if (configured.Length > 0) {
				if (File.Exists(configured))
					return configured;
				error = $"Claude Code wasn't found at \"{configured}\". Fix the path in {Host.SettingsWhere}.";
				return null;
			}
			string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
			if (File.Exists(local))
				return local;
			foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) {
				try {
					string candidate = Path.Combine(dir.Trim().Trim('"'), "claude.exe");
					if (File.Exists(candidate))
						return candidate;
				}
				catch (ArgumentException) { }
			}
			error = $"Claude Code (claude.exe) wasn't found. Install it, or set its path in {Host.SettingsWhere}.";
			return null;
		}
	}
}
