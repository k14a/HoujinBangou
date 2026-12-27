using JaEntityName;

namespace HoujinBangou.Cli;

/// <summary>1 社分の照合の結果。</summary>
/// <param name="Entry">一覧の行。</param>
/// <param name="Result">決定・要確認・該当なし。</param>
/// <param name="Reason">決定できなかった理由。決定なら空文字。</param>
/// <param name="Candidates">候補の法人（営業中のもの、番地が合うものから順）。決定なら 1 件。</param>
internal sealed record NameMatchResult(NameEntry Entry, string Result, string Reason, IReadOnlyList<Corporation> Candidates);

/// <summary>
/// 会社名の一覧にある会社を、一括ファイルの法人から探す。会社名の表記は JaEntityName でそろえる。
/// 一括ファイルを 1 行ずつ <see cref="Add"/> に渡し、読み終えてから <see cref="GetResults"/> を呼ぶ。
/// </summary>
internal sealed class NameMatcher {
    public const string Matched = "決定";
    public const string NeedsReview = "要確認";
    public const string NotFound = "該当なし";

    public const string NoAddress = "住所がない";
    public const string UnknownCity = "住所の市区町村が分からない";
    public const string DifferentAddress = "住所が違う";
    public const string DifferentName = "表記か法人格が違う";
    public const string Closed = "閉鎖した法人";
    public const string Multiple = "候補が複数";

    /// <summary>候補を広く拾うための設定。ここで拾ったものを、既定の設定の Key と法人格で「同じ名前」と「似た名前」に分ける。</summary>
    private static readonly EntityNameOptions LooseOptions = new() { UnifyNameVariants = true, HiraganaToKatakana = true };

    private readonly IReadOnlyList<NameEntry> _entries;
    private readonly Dictionary<string, Dictionary<string, Candidate>> _candidates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _keyByNumber = new(StringComparer.Ordinal);
    private readonly AddressIndex _addresses = new();

    public NameMatcher(IReadOnlyList<NameEntry> entries) {
        this._entries = entries;
        foreach (var key in entries.Select(e => LooseKey(e.Name)).Where(k => k.Length > 0)) {
            this._candidates.TryAdd(key, new(StringComparer.Ordinal));
        }
    }

    /// <summary>一括ファイルの 1 行を渡す。同じ法人の行が続けば、あとの行で置き換える（全件のあとに差分を渡せば最新になる）。</summary>
    public void Add(Corporation c) {
        if (!c.Latest) {
            return;
        }

        this._addresses.Add(c);
        if (this._keyByNumber.Remove(c.CorporateNumber, out var oldKey)) {
            this._candidates[oldKey].Remove(c.CorporateNumber);
        }

        const string deleted = "99";
        if (string.IsNullOrEmpty(c.Name) || c.Process == deleted) {
            return;
        }

        var key = LooseKey(c.Name);
        if (this._candidates.TryGetValue(key, out var found)) {
            found[c.CorporateNumber] = new Candidate(c, EntityNameNormalizer.Normalize(c.Name));
            this._keyByNumber[c.CorporateNumber] = key;
        }
    }

    public IEnumerable<NameMatchResult> GetResults() => this._entries.Select(this.Match);

    private NameMatchResult Match(NameEntry entry) {
        var all = this._candidates.TryGetValue(LooseKey(entry.Name), out var found) ? found.Values.ToList() : [];
        if (all.Count == 0) {
            return new NameMatchResult(entry, NotFound, "", []);
        }

        var name = EntityNameNormalizer.Normalize(entry.Name);
        var same = all.Where(c => c.Name.Key == name.Key && (name.CorporateType is null || c.Name.CorporateType == name.CorporateType)).ToList();
        var byName = same.Count > 0 ? same : all;

        NameMatchResult Review(string reason, List<Candidate> candidates, string street = "") => new(entry, NeedsReview, reason, Sort(candidates, street));

        if (entry.Address.Length == 0) {
            return Review(NoAddress, byName);
        }

        var address = this._addresses.Find(entry.Address);
        if (address.Cities.Count == 0) {
            var inPrefecture = byName.Where(c => address.Prefecture is null || c.Corporation.PrefectureName == address.Prefecture).ToList();
            return inPrefecture.Count > 0 ? Review(UnknownCity, inPrefecture) : Review(DifferentAddress, byName);
        }

        bool InCity(Candidate c) => address.Cities.Contains(AddressIndex.CityKey(c.Corporation));
        var inCity = same.Where(InCity).ToList();
        if (inCity.Count == 0) {
            var similar = all.Where(InCity).ToList();
            return similar.Count > 0 ? Review(DifferentName, similar, address.Street) : Review(DifferentAddress, byName);
        }

        // 同じ市区町村に同じ名前の法人が複数あれば、町名・番地で絞る
        var narrowed = inCity.Count == 1 || address.Street.Length == 0
            ? inCity
            : inCity.Where(c => AddressIndex.Street(c.Corporation.StreetNumber) == address.Street).ToList();
        return narrowed.Count != 1 ? Review(Multiple, inCity, address.Street)
            : narrowed[0].Corporation.CloseDate is not null ? Review(Closed, inCity, address.Street)
            : new NameMatchResult(entry, Matched, "", [narrowed[0].Corporation]);
    }

    private static List<Corporation> Sort(List<Candidate> candidates, string street)
        => [.. candidates.Select(c => c.Corporation)
            .OrderBy(c => street.Length > 0 && AddressIndex.Street(c.StreetNumber) == street ? 0 : 1)
            .ThenBy(c => c.CloseDate is null ? 0 : 1)
            .ThenBy(c => c.CorporateNumber, StringComparer.Ordinal)];

    /// <summary>英字の大文字・小文字、ひらがなとカタカナ、「嶋」と「島」なども同じとみなすキー。</summary>
    private static string LooseKey(string name)
        => string.Concat(EntityNameNormalizer.Normalize(name, LooseOptions).Key.Select(c => char.IsAsciiLetterLower(c) ? (char)(c - 0x20) : c));

    private sealed record Candidate(Corporation Corporation, EntityName Name);
}
