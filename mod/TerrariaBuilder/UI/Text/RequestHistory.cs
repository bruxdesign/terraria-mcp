using System;
using System.Collections.Generic;

namespace TerrariaBuilder.UI.Text
{
	// Requests you've sent, newest first, and browsing through them like a shell's history:
	// Older and Newer step through them; your unsent draft is set aside when you start browsing
	// and comes back when you browse past the newest. No Terraria code here (unit tested).
	public sealed class RequestHistory
	{
		public const int DefaultCapacity = 20;

		public readonly record struct Entry(DateTime Sent, string Text);

		private readonly List<Entry> _entries = new();
		private readonly int _capacity;
		private int _index = -1;   // -1: not browsing (showing the draft); 0: the newest request
		private string _draft = "";

		public RequestHistory(int capacity = DefaultCapacity) => _capacity = capacity;

		public IReadOnlyList<Entry> Entries => _entries;
		public int Count => _entries.Count;
		public bool Browsing => _index >= 0;
		public int Index => _index;   // which entry is showing while browsing (0 = newest)

		// Records a sent request (not a repeat of the newest) and stops browsing.
		public void Add(string text, DateTime sent)
		{
			_index = -1;
			_draft = "";
			if (string.IsNullOrWhiteSpace(text))
				return;
			if (_entries.Count > 0 && _entries[0].Text == text) {
				_entries[0] = new Entry(sent, text);
				return;
			}
			_entries.Insert(0, new Entry(sent, text));
			if (_entries.Count > _capacity)
				_entries.RemoveRange(_capacity, _entries.Count - _capacity);
		}

		// Loads saved entries (newest first), replacing what's here.
		public void Load(IEnumerable<Entry> entries)
		{
			_entries.Clear();
			foreach (Entry e in entries) {
				if (!string.IsNullOrWhiteSpace(e.Text) && _entries.Count < _capacity)
					_entries.Add(e);
			}
			_index = -1;
		}

		// The next older request, or null if there's none. `current` is what's in the editor now;
		// it's kept as the draft when browsing starts.
		public string Older(string current)
		{
			if (_index + 1 >= _entries.Count)
				return null;
			if (_index < 0)
				_draft = current ?? "";
			_index++;
			return _entries[_index].Text;
		}

		// The next newer request, the set-aside draft after the newest, or null if not browsing.
		public string Newer()
		{
			if (_index < 0)
				return null;
			_index--;
			return _index < 0 ? _draft : _entries[_index].Text;
		}

		// Stop browsing without restoring anything (e.g. the recalled text was edited, so it's
		// now the draft).
		public void StopBrowsing()
		{
			_index = -1;
			_draft = "";
		}
	}
}
