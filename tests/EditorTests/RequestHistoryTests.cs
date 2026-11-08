using TerrariaBuilder.UI.Text;
using Xunit;

namespace EditorTests
{
	public class RequestHistoryTests
	{
		private static readonly DateTime T = new(2026, 11, 8, 10, 0, 0);

		private static RequestHistory With(params string[] oldestFirst)
		{
			var h = new RequestHistory();
			for (int i = 0; i < oldestFirst.Length; i++)
				h.Add(oldestFirst[i], T.AddMinutes(i));
			return h;
		}

		[Fact]
		public void Older_walks_back_from_the_newest()
		{
			var h = With("house", "tower", "castle");
			Assert.Equal("castle", h.Older("draft"));
			Assert.Equal("tower", h.Older("castle"));
			Assert.Equal("house", h.Older("tower"));
			Assert.Null(h.Older("house"));
			Assert.Equal(2, h.Index);
		}

		[Fact]
		public void Newer_past_the_newest_gives_the_draft_back()
		{
			var h = With("house", "tower");
			h.Older("my unsent draft");
			h.Older("tower");
			Assert.Equal("tower", h.Newer());
			Assert.Equal("my unsent draft", h.Newer());
			Assert.False(h.Browsing);
			Assert.Null(h.Newer());
		}

		[Fact]
		public void Newer_without_browsing_does_nothing()
		{
			var h = With("house");
			Assert.Null(h.Newer());
		}

		[Fact]
		public void Older_with_no_history_does_nothing()
		{
			var h = new RequestHistory();
			Assert.Null(h.Older("draft"));
			Assert.False(h.Browsing);
		}

		[Fact]
		public void Sending_the_same_request_twice_keeps_one_entry()
		{
			var h = With("house", "house");
			Assert.Equal(1, h.Count);
			Assert.Equal(T.AddMinutes(1), h.Entries[0].Sent);
		}

		[Fact]
		public void Blank_requests_are_not_kept()
		{
			var h = With("house", "   ");
			Assert.Equal(1, h.Count);
		}

		[Fact]
		public void Only_the_newest_entries_are_kept()
		{
			var h = new RequestHistory(capacity: 3);
			foreach (string s in new[] { "a", "b", "c", "d" })
				h.Add(s, T);
			Assert.Equal(new[] { "d", "c", "b" }, h.Entries.Select(e => e.Text));
		}

		[Fact]
		public void Adding_stops_browsing()
		{
			var h = With("house", "tower");
			h.Older("draft");
			h.Add("castle", T);
			Assert.False(h.Browsing);
			Assert.Equal("castle", h.Older("new draft"));
		}

		[Fact]
		public void StopBrowsing_forgets_the_set_aside_draft()
		{
			var h = With("house");
			h.Older("old draft");
			h.StopBrowsing();
			Assert.False(h.Browsing);
			Assert.Equal("house", h.Older("edited text"));
			Assert.Equal("edited text", h.Newer());
		}

		[Fact]
		public void Load_keeps_order_and_capacity_and_skips_blanks()
		{
			var h = new RequestHistory(capacity: 2);
			h.Load(new[] { new RequestHistory.Entry(T, "newest"), new RequestHistory.Entry(T, ""), new RequestHistory.Entry(T, "older"), new RequestHistory.Entry(T, "oldest") });
			Assert.Equal(new[] { "newest", "older" }, h.Entries.Select(e => e.Text));
		}
	}
}
