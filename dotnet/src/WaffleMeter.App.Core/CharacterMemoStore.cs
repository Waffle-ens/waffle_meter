using System.Globalization;
using System.Text.Json;

namespace WaffleMeter.App.Core;

/// <summary>다른 캐릭터에 대해 사용자가 남긴 한 줄 메모.</summary>
public sealed record CharacterMemo(int Server, string Nickname, string Text, long UpdatedAtMs);

/// <summary>
/// 파티 신청자에 대한 메모. 앱 데이터 폴더의 <c>character-memos.json</c> 하나에 둔다.
/// <para><b>이 PC 밖으로 나가지 않는다.</b> 타인에 대한 사적 기록이라 업로드·설정 코드(백업·공유)·진단 정보 어디에도
/// 싣지 않는다. 설정 키가 아니라 별도 파일인 이유의 절반이 그것이다(나머지 절반은 <see cref="MemoTextStore"/> 의
/// 문자 깨짐과 같다).</para>
/// <para>키는 서버 + 닉네임이다. 신청 패킷의 id 는 접속마다 바뀌는 엔티티 번호라 사람을 가리키지 못한다.
/// 스레드 안전하지 않다 — UI 스레드 전용.</para>
/// </summary>
public sealed class CharacterMemoStore
{
    public const string FileName = "character-memos.json";

    /// <summary>카드의 띠 한 줄에 어울리는 길이. 입력 상자도 같은 값으로 막는다.</summary>
    public const int MaxLength = 100;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 한글을 사람이 읽을 수 있게
    };

    private readonly Dictionary<(int Server, string Name), CharacterMemo> _byKey = new();
    private readonly Func<long> _now;
    private bool _readFailed;

    public CharacterMemoStore(string directory, Func<long>? now = null)
    {
        FilePath = Path.Combine(directory, FileName);
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Load();
    }

    public string FilePath { get; }

    public int Count => _byKey.Count;

    /// <summary>메모가 바뀌었다(추가·수정·삭제·되살림).</summary>
    public event Action? Changed;

    /// <summary>메모를 남길 수 있는 상대인가. 서버를 모르면 같은 닉네임의 다른 사람과 갈리지 않는다.</summary>
    public static bool CanIdentify(int server, string? nickname) => server > 0 && !string.IsNullOrWhiteSpace(nickname);

    /// <summary>그 캐릭터의 메모. 없으면 빈 문자열.</summary>
    public string Find(int server, string? nickname) =>
        CanIdentify(server, nickname) && _byKey.TryGetValue(Key(server, nickname!), out CharacterMemo? memo) ? memo.Text : string.Empty;

    /// <summary>최근에 고친 순.</summary>
    public IReadOnlyList<CharacterMemo> All() =>
        _byKey.Values.OrderByDescending(m => m.UpdatedAtMs).ThenBy(m => m.Nickname, StringComparer.Ordinal).ToArray();

    /// <summary>메모를 남긴다. 비우면 지운다. 디스크에 못 썼으면 false — 그때도 이번 실행 동안은 화면에 남는다.</summary>
    public bool Set(int server, string? nickname, string? text)
    {
        if (!CanIdentify(server, nickname))
        {
            return false;
        }

        string clean = Clean(text);
        (int, string) key = Key(server, nickname!);
        if (string.Equals(Find(server, nickname), clean, StringComparison.Ordinal))
        {
            return true; // 바뀐 게 없으면 '최근에 고친 순' 도 흔들지 않는다
        }

        if (clean.Length == 0)
        {
            _byKey.Remove(key);
        }
        else
        {
            _byKey[key] = new CharacterMemo(server, nickname!.Trim(), clean, _now());
        }

        return SaveAndNotify();
    }

    /// <summary>지운 메모를 고친 시각까지 그대로 되살린다. 그새 새로 적은 메모가 있으면 덮지 않는다.</summary>
    public bool Restore(CharacterMemo memo) =>
        !CanIdentify(memo.Server, memo.Nickname)
            ? false
            : !_byKey.TryAdd(Key(memo.Server, memo.Nickname), memo) || SaveAndNotify();

    private static (int, string) Key(int server, string nickname) => (server, nickname.Trim().ToLowerInvariant());

    /// <summary>한 줄로 만든다 — 붙여 넣은 줄바꿈이 카드의 띠를 늘리지 않게.</summary>
    private static string Clean(string? text)
    {
        string line = string.Join(' ', (text ?? string.Empty).Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (line.Length <= MaxLength)
        {
            return line;
        }

        int cut = char.IsHighSurrogate(line[MaxLength - 1]) ? MaxLength - 1 : MaxLength; // 이모지를 반으로 자르지 않는다
        return line[..cut].TrimEnd();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return;
            }

            foreach (CharacterMemo? memo in JsonSerializer.Deserialize<CharacterMemo?[]>(File.ReadAllText(FilePath)) ?? [])
            {
                if (memo is not null && CanIdentify(memo.Server, memo.Nickname) && !string.IsNullOrWhiteSpace(memo.Text))
                {
                    _byKey[Key(memo.Server, memo.Nickname)] = memo;
                }
            }
        }
        catch
        {
            _byKey.Clear();
            _readFailed = true;
        }
    }

    private bool SaveAndNotify()
    {
        bool saved = Save();
        Changed?.Invoke();
        return saved;
    }

    private bool Save()
    {
        // 기동 때 못 읽은(잠김·손상) 원본을 빈 목록으로 덮으면 메모가 통째로 사라진다 — MemoTextStore 와 같은 규칙.
        if (_readFailed)
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    File.Move(FilePath, FilePath + MemoTextStore.UnreadSuffix
                        + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                }

                _readFailed = false;
            }
            catch
            {
                return false;
            }
        }

        return MemoTextStore.Write(FilePath, JsonSerializer.Serialize(All(), Json));
    }
}
