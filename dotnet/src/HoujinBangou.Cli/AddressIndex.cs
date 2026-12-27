using System.Text;
using System.Text.RegularExpressions;

namespace HoujinBangou.Cli;

/// <summary>住所から読み取った範囲。</summary>
/// <param name="Prefecture">都道府県。住所に書かれていなければ null。</param>
/// <param name="Cities">当てはまる市区町村（<see cref="AddressIndex.CityKey"/> の値）。分からなければ空。同名の市区町村があると複数。</param>
/// <param name="Street">市区町村より後ろを比較用にそろえたもの。なければ空文字。</param>
internal sealed record AddressMatch(string? Prefecture, IReadOnlySet<string> Cities, string Street);

/// <summary>
/// 一括ファイルに出てくる市区町村名の一覧を使って、住所がどの市区町村かを調べる。
/// 都道府県名・郡名の省略と、政令指定都市の区名だけ・市名だけの書き方にも対応する。
/// </summary>
internal sealed partial class AddressIndex {
    private static readonly string[] Prefectures = [
        "北海道", "青森県", "岩手県", "宮城県", "秋田県", "山形県", "福島県", "茨城県", "栃木県", "群馬県", "埼玉県", "千葉県",
        "東京都", "神奈川県", "新潟県", "富山県", "石川県", "福井県", "山梨県", "長野県", "岐阜県", "静岡県", "愛知県", "三重県",
        "滋賀県", "京都府", "大阪府", "兵庫県", "奈良県", "和歌山県", "鳥取県", "島根県", "岡山県", "広島県", "山口県", "徳島県",
        "香川県", "愛媛県", "高知県", "福岡県", "佐賀県", "長崎県", "熊本県", "大分県", "宮崎県", "鹿児島県", "沖縄県",
    ];

    private static readonly IReadOnlySet<string> NoCities = new HashSet<string>();

    // 都道府県（書かれていない住所のために空文字も）→ 市区町村の書き方 → 当てはまる市区町村
    private readonly Dictionary<string, Dictionary<string, HashSet<string>>> _names = new(StringComparer.Ordinal);
    private readonly HashSet<(string?, string?)> _added = [];
    private int _maxLength;

    /// <summary>法人の所在地の市区町村を、比べられる形にしたもの。</summary>
    public static string CityKey(Corporation c) => Fold(c.PrefectureName ?? "") + Fold(c.CityName ?? "");

    public void Add(Corporation c) {
        if (string.IsNullOrEmpty(c.PrefectureName) || string.IsNullOrEmpty(c.CityName) || !this._added.Add((c.PrefectureName, c.CityName))) {
            return;
        }

        var prefecture = Fold(c.PrefectureName);
        var city = Fold(c.CityName);
        var key = prefecture + city;
        this.Add(prefecture, city, key);
        if (CountyRegex().Match(city) is { Success: true } county) {
            this.Add(prefecture, county.Groups[2].Value, key);
        } else if (WardRegex().Match(city) is { Success: true } ward) {
            this.Add(prefecture, ward.Groups[1].Value, key);
            this.Add(prefecture, ward.Groups[2].Value, key);
        }
    }

    private void Add(string prefecture, string name, string key) {
        this._maxLength = Math.Max(this._maxLength, name.Length);
        foreach (var p in new[] { prefecture, "" }) {
            if (!this._names.TryGetValue(p, out var names)) {
                this._names[p] = names = new(StringComparer.Ordinal);
            }

            if (!names.TryGetValue(name, out var keys)) {
                names[name] = keys = new(StringComparer.Ordinal);
            }

            keys.Add(key);
        }
    }

    public AddressMatch Find(string address) {
        var text = PostCodeRegex().Replace(Fold(address), "", 1);
        var prefecture = Prefectures.FirstOrDefault(p => text.StartsWith(p, StringComparison.Ordinal));
        if (prefecture is not null) {
            text = text[prefecture.Length..];
        }

        if (this._names.TryGetValue(prefecture ?? "", out var names)) {
            for (var length = Math.Min(text.Length, this._maxLength); length > 0; length--) {
                if (names.TryGetValue(text[..length], out var cities)) {
                    return new AddressMatch(prefecture, cities, Street(text[length..]));
                }
            }
        }

        return new AddressMatch(prefecture, NoCities, "");
    }

    /// <summary>
    /// 町名・番地を比べられる形にする。「大字」「字」を外し、丁目・番地・号の書き方を「1-2-3」にそろえ、番地より後ろ（建物名など）を捨てる。
    /// 番地がなければ全体を返す。
    /// </summary>
    public static string Street(string? value) {
        var s = Fold(value ?? "");
        s = OazaRegex().Replace(s, "");
        s = KanjiChomeRegex().Replace(s, m => KanjiNumber(m.Groups[1].Value) + "丁目");
        s = NumberSeparatorRegex().Replace(s, "-");
        var m = StreetRegex().Match(s);
        return m.Success ? m.Value : s;
    }

    /// <summary>NFKC にし、空白を除き、「ヶ」「ヵ」とハイフンの種類をそろえる。</summary>
    internal static string Fold(string s) {
        s = s.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) {
            switch (c) {
                case ' ' or '\t' or '\r' or '\n':
                    break;
                case 'ヶ':
                    sb.Append('ケ');
                    break;
                case 'ヵ':
                    sb.Append('カ');
                    break;
                case '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2015' or '\u2212':
                    sb.Append('-');
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return LongVowelHyphenRegex().Replace(sb.ToString(), "-");
    }

    private static string KanjiNumber(string s) {
        const string digits = "〇一二三四五六七八九";
        var ten = s.IndexOf('十');
        if (ten < 0) {
            return string.Concat(s.Select(c => (char)('0' + digits.IndexOf(c))));
        }

        var tens = ten == 0 ? "1" : KanjiNumber(s[..ten]);
        return tens + (ten == s.Length - 1 ? "0" : KanjiNumber(s[(ten + 1)..]));
    }

    [GeneratedRegex("^〒?[0-9]{3}-?[0-9]{4}(?![0-9])")]
    private static partial Regex PostCodeRegex();

    [GeneratedRegex("^(.+?郡)(.+[町村])$")]
    private static partial Regex CountyRegex();

    [GeneratedRegex("^(.+?市)(.+区)$")]
    private static partial Regex WardRegex();

    [GeneratedRegex("^(?:大字|字)")]
    private static partial Regex OazaRegex();

    [GeneratedRegex("([一二三四五六七八九]?十[一二三四五六七八九]?|[一二三四五六七八九])丁目")]
    private static partial Regex KanjiChomeRegex();

    // 号の後ろの数字は階や部屋番号なので、つながない
    [GeneratedRegex("(?<=[0-9])(?:丁目|丁|番地の|番地|番|の)(?=[0-9])")]
    private static partial Regex NumberSeparatorRegex();

    [GeneratedRegex("^[^0-9]*[0-9]+(?:-[0-9]+)*")]
    private static partial Regex StreetRegex();

    [GeneratedRegex("(?<=[0-9])ー(?=[0-9])")]
    private static partial Regex LongVowelHyphenRegex();
}
