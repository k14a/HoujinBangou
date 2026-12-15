using System.Runtime.CompilerServices;

namespace HoujinBangou;

/// <summary>
/// 差分ファイルに含まれる 1 法人分の行をまとめたもの。
/// 差分ファイルでは、訂正があった法人の過去情報（<see cref="Corporation.Latest"/> が false の行）もまとめて入るため、
/// 同じ法人番号が複数行出る。それを「最新の 1 行」と「過去の行」に分けて持つ。
/// </summary>
public sealed record CorporationChange {
    /// <summary>法人番号（13 桁）。</summary>
    public required string CorporateNumber { get; init; }

    /// <summary>最新情報の行（<see cref="Corporation.Latest"/> が true の行）。データベースの「現在の状態」はこの行で上書きする。</summary>
    public required Corporation Latest { get; init; }

    /// <summary>過去情報の行（<see cref="Corporation.Latest"/> が false の行）。ファイルの順（変更年月日の古い順）。ない場合は空。</summary>
    public required IReadOnlyList<Corporation> History { get; init; }

    /// <summary>この法人の全行（ファイルの順）。履歴テーブルに入れる場合に使う。</summary>
    public required IReadOnlyList<Corporation> Rows { get; init; }
}

/// <summary>差分ファイルの行を法人ごとにまとめる。</summary>
public static class CorporationChanges {
    /// <summary>
    /// 行を法人ごとにまとめ、1 法人につき 1 つの <see cref="CorporationChange"/> を返す。データベースには依存しない。
    /// </summary>
    /// <remarks>
    /// 差分ファイル向け。国税庁の差分ファイルでは、同じ法人の行は続けて並び、変更年月日の古い順で最後が最新情報になっている
    /// （2026-12-08 の差分ファイルで確認）。この並びを前提に、前から順に読みながらまとめる。
    /// 同じ法人の行が離れて出てきた場合や、最新情報の行がちょうど 1 行でない場合は <see cref="FormatException"/> を投げる。
    /// 離れて出てきたことを見つけるため、読んだ法人番号を覚えておく（差分ファイルは 1 日数千行なので問題ない）。
    /// 全件ファイルは 1 法人 1 行なので、まとめる必要はない。
    /// </remarks>
    public static async IAsyncEnumerable<CorporationChange> GroupAsync(
        IAsyncEnumerable<Corporation> rows,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        var grouper = new Grouper();
        await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false)) {
            if (grouper.Add(row) is { } change) {
                yield return change;
            }
        }
        if (grouper.Finish() is { } last) {
            yield return last;
        }
    }

    /// <inheritdoc cref="GroupAsync"/>
    public static IEnumerable<CorporationChange> Group(IEnumerable<Corporation> rows) {
        var grouper = new Grouper();
        foreach (var row in rows) {
            if (grouper.Add(row) is { } change) {
                yield return change;
            }
        }
        if (grouper.Finish() is { } last) {
            yield return last;
        }
    }

    private sealed class Grouper {
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly List<Corporation> _current = [];

        /// <summary>行を加える。法人が変わったら、それまでの法人をまとめて返す。</summary>
        public CorporationChange? Add(Corporation row) {
            CorporationChange? done = null;
            if (this._current.Count > 0 && this._current[0].CorporateNumber != row.CorporateNumber) {
                done = this.Finish();
            }

            if (this._current.Count == 0 && !this._seen.Add(row.CorporateNumber)) {
                throw new FormatException(
                    $"法人番号 {row.CorporateNumber} の行が離れた位置に出てきました（一連番号 {row.SequenceNumber}）。同じ法人の行は続けて並んでいる必要があります。");
            }
            this._current.Add(row);
            return done;
        }

        public CorporationChange? Finish() {
            if (this._current.Count == 0) {
                return null;
            }

            var latest = this._current.Where(c => c.Latest).ToList();
            if (latest.Count != 1) {
                throw new FormatException(
                    $"法人番号 {this._current[0].CorporateNumber} の最新情報（latest=1）の行が {latest.Count} 行あります。1 行である必要があります。");
            }
            var change = new CorporationChange {
                CorporateNumber = this._current[0].CorporateNumber,
                Latest = latest[0],
                History = this._current.Where(c => !c.Latest).ToArray(),
                Rows = this._current.ToArray(),
            };
            this._current.Clear();
            return change;
        }
    }
}
