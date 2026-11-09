using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace TerrariaBuilder.Bridge
{
	// The outcome of one command. Expected problems (bad argument, not in a world) are
	// returned as a failed result instead of thrown: tModLoader logs every exception it sees,
	// so throwing for ordinary mistakes would bury real problems in the log.
	internal readonly struct CommandResult
	{
		public readonly bool Ok;
		public readonly JsonNode Value;
		public readonly string Error;

		private CommandResult(bool ok, JsonNode value, string error)
		{
			Ok = ok;
			Value = value;
			Error = error;
		}

		public static CommandResult Success(JsonNode value) => new(true, value, null);
		public static CommandResult Fail(string error) => new(false, null, error);
	}

	// Reads a command's arguments without throwing. The first problem is kept in Error.
	internal sealed class Args
	{
		private readonly JsonObject _o;

		public Args(JsonObject o) => _o = o ?? new JsonObject();

		public string Error { get; private set; }
		public bool Failed => Error != null;

		private void Fail(string message) => Error ??= message;

		public int Int(string name, int min = int.MinValue, int max = int.MaxValue, int? fallback = null)
		{
			JsonNode n = _o[name];
			if (n is null) {
				if (fallback.HasValue)
					return fallback.Value;
				Fail($"missing \"{name}\"");
				return 0;
			}
			if (n is JsonValue v && v.TryGetValue(out int i)) {
				if (i < min || i > max) {
					Fail($"\"{name}\" must be between {min} and {max} (got {i})");
					return 0;
				}
				return i;
			}
			Fail($"\"{name}\" must be a whole number");
			return 0;
		}

		public string Str(string name, string fallback = null)
		{
			JsonNode n = _o[name];
			if (n is null) {
				if (fallback != null)
					return fallback;
				Fail($"missing \"{name}\"");
				return null;
			}
			if (n is JsonValue v && v.TryGetValue(out string s))
				return s;
			Fail($"\"{name}\" must be text");
			return null;
		}

		public bool Bool(string name, bool fallback)
		{
			JsonNode n = _o[name];
			if (n is null)
				return fallback;
			if (n is JsonValue v && v.TryGetValue(out bool b))
				return b;
			Fail($"\"{name}\" must be true or false");
			return fallback;
		}

		// The raw value, for arguments that may be text or a number (like a block name or ID).
		public JsonNode Raw(string name) => _o[name];

		public JsonArray List(string name) => List(name, required: true);

		// With required: false, a missing list is fine (null comes back, no error).
		public JsonArray List(string name, bool required)
		{
			JsonNode n = _o[name];
			if (n is JsonArray a)
				return a;
			if (n is null && !required)
				return null;
			Fail(n is null ? $"missing \"{name}\"" : $"\"{name}\" must be a list");
			return null;
		}

		public List<string> StrList(string name, params string[] fallback)
		{
			JsonNode n = _o[name];
			if (n is null)
				return new List<string>(fallback);

			var list = new List<string>();
			if (n is JsonArray arr) {
				foreach (JsonNode item in arr) {
					if (item is JsonValue v && v.TryGetValue(out string s)) {
						list.Add(s);
						continue;
					}
					Fail($"\"{name}\" must be a list of text");
					break;
				}
				return list;
			}
			Fail($"\"{name}\" must be a list of text");
			return list;
		}
	}
}
