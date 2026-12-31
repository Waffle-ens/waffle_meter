using WaffleMeter.App.Core;
using Xunit;

namespace WaffleMeter.App.Core.Tests;

public sealed class CharacterMemoStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wm_charmemo_" + Guid.NewGuid().ToString("N"));
    private long _now = 1_000;

    public CharacterMemoStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private CharacterMemoStore Open() => new(_dir, () => _now);

    [Fact]
    public void A_memo_survives_a_restart_and_is_found_by_server_and_nickname()
    {
        Assert.True(Open().Set(1001, "콘팡", "딜 좋음 · 5×3 🔥"));

        CharacterMemoStore next = Open();
        Assert.Equal("딜 좋음 · 5×3 🔥", next.Find(1001, "콘팡"));
        Assert.Equal("딜 좋음 · 5×3 🔥", next.Find(1001, " 콘팡 "));
        Assert.Equal(string.Empty, next.Find(1002, "콘팡")); // 다른 서버의 같은 닉네임은 다른 사람
    }

    [Fact]
    public void Latin_nicknames_ignore_case_like_the_stats_identity()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "Waffle", "메모");
        store.Set(1001, "waffle", "고침");

        Assert.Equal(1, store.Count);
        Assert.Equal("고침", store.Find(1001, "WAFFLE"));
    }

    [Theory]
    [InlineData(0, "콘팡")]
    [InlineData(1001, "")]
    [InlineData(1001, null)]
    public void An_unidentified_character_cannot_hold_a_memo(int server, string? nickname)
    {
        CharacterMemoStore store = Open();
        Assert.False(store.Set(server, nickname, "메모"));
        Assert.Equal(0, store.Count);
        Assert.Equal(string.Empty, store.Find(server, nickname));
    }

    [Fact]
    public void Clearing_the_text_removes_the_memo_from_disk_too()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "콘팡", "메모");
        store.Set(1001, "콘팡", "  \r\n ");

        Assert.Equal(0, store.Count);
        Assert.Equal(0, Open().Count);
    }

    [Fact]
    public void Pasted_lines_become_one_and_long_text_is_cut_without_splitting_an_emoji()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "가", "첫 줄\r\n둘째 줄");
        Assert.Equal("첫 줄 둘째 줄", store.Find(1001, "가"));

        store.Set(1001, "나", new string('a', CharacterMemoStore.MaxLength - 1) + "🔥🔥");
        Assert.Equal(new string('a', CharacterMemoStore.MaxLength - 1), store.Find(1001, "나"));
    }

    [Fact]
    public void Newest_first_and_an_unchanged_save_does_not_reorder()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "가", "1");
        _now = 2_000;
        store.Set(1001, "나", "2");
        _now = 3_000;
        int changes = 0;
        store.Changed += () => changes++;
        store.Set(1001, "가", "1");

        Assert.Equal(["나", "가"], store.All().Select(m => m.Nickname));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void A_deleted_memo_can_be_restored_but_never_over_a_newer_one()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "콘팡", "옛 메모");
        CharacterMemo deleted = store.All()[0];
        store.Set(1001, "콘팡", null);
        _now = 9_000;
        Assert.True(store.Restore(deleted));
        Assert.Equal(1_000, Open().All()[0].UpdatedAtMs);

        store.Set(1001, "콘팡", "새 메모");
        store.Restore(deleted);
        Assert.Equal("새 메모", store.Find(1001, "콘팡"));
    }

    [Fact]
    public void An_unreadable_file_is_set_aside_instead_of_being_overwritten()
    {
        string path = Path.Combine(_dir, CharacterMemoStore.FileName);
        File.WriteAllText(path, "{ 깨진 파일");

        CharacterMemoStore store = Open();
        Assert.Equal(0, store.Count);
        Assert.True(File.Exists(path)); // 읽기만으로는 건드리지 않는다
        Assert.True(store.Set(1001, "콘팡", "메모"));

        string kept = Assert.Single(Directory.GetFiles(_dir, CharacterMemoStore.FileName + MemoTextStore.UnreadSuffix + "*"));
        Assert.Equal("{ 깨진 파일", File.ReadAllText(kept));
        Assert.Equal("메모", Open().Find(1001, "콘팡"));
    }

    [Fact]
    public void A_refused_write_reports_failure_and_keeps_the_memo_for_this_run()
    {
        CharacterMemoStore store = Open();
        store.Set(1001, "콘팡", "메모");
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(store.Set(1001, "콘팡", "고침"));
        }

        Assert.Equal("고침", store.Find(1001, "콘팡"));
        Assert.Equal("메모", Open().Find(1001, "콘팡"));
    }
}
