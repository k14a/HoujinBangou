namespace HoujinBangou;

/// <summary><see cref="DiffFileComparison.Compare"/> の結果。</summary>
public sealed record DiffFileComparisonResult {
    /// <summary>差分ファイルの行数。</summary>
    public required int FileRowCount { get; init; }

    /// <summary>API（<c>/diff</c>）の行数。</summary>
    public required int ApiRowCount { get; init; }

    /// <summary>API にあって差分ファイルにない行。1 行でもあれば、差分ファイルに抜けがある。</summary>
    public required IReadOnlyList<Corporation> MissingFromFile { get; init; }

    /// <summary>
    /// 差分ファイルだけにある行。ファイルができたあとに訂正が入ると、その法人の履歴はすべて新しい更新年月日に変わり、
    /// 元の日付の <c>/diff</c> からは消える。そのため、過去の日付ではあっても問題ない。
    /// </summary>
    public required IReadOnlyList<Corporation> OnlyInFile { get; init; }

    /// <summary>API の行がすべて差分ファイルにあれば true。</summary>
    public bool IsComplete => this.MissingFromFile.Count == 0;
}

/// <summary>差分ファイルの行と、同じ日の <c>/diff</c> の行を突き合わせる。</summary>
public static class DiffFileComparison {
    /// <summary>
    /// 1 日分の差分ファイルの行と、その日を開始日・終了日に指定した <c>/diff</c> の全行を比べる。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 件数だけでは判定できない。API は現在の状態を返すので、あとから訂正が入った分だけ、ファイルより行が少なくなる
    /// （2026-12-25 に実際の API で確認。2026-12-08 の分は API 2,186 行、ファイル 2,202 行）。
    /// </para>
    /// <para>
    /// 同じ行かどうかは、法人番号・処理区分・訂正区分・更新年月日・変更年月日で見る。<c>latest</c> は新しい変更が入ると
    /// API だけ 0 に変わり、名称などは Shift_JIS 版のファイルで文字が置き換わるため、比べない。
    /// </para>
    /// </remarks>
    public static DiffFileComparisonResult Compare(IEnumerable<Corporation> fileRows, IEnumerable<Corporation> apiRows) {
        ArgumentNullException.ThrowIfNull(fileRows);
        ArgumentNullException.ThrowIfNull(apiRows);
        var file = fileRows.ToList();
        var api = apiRows.ToList();
        return new DiffFileComparisonResult {
            FileRowCount = file.Count,
            ApiRowCount = api.Count,
            MissingFromFile = Except(api, file),
            OnlyInFile = Except(file, api),
        };
    }

    /// <summary><paramref name="rows"/> から <paramref name="others"/> と同じ行を除く。同じキーの行が複数あれば、数も合わせる。</summary>
    private static List<Corporation> Except(List<Corporation> rows, List<Corporation> others) {
        var counts = others.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
        var rest = new List<Corporation>();
        foreach (var row in rows) {
            var key = Key(row);
            if (counts.TryGetValue(key, out var n) && n > 0) {
                counts[key] = n - 1;
            } else {
                rest.Add(row);
            }
        }

        return rest;
    }

    private static (string, string, bool, DateOnly?, DateOnly?) Key(Corporation c)
        => (c.CorporateNumber, c.Process, c.Correct, c.UpdateDate, c.ChangeDate);
}
