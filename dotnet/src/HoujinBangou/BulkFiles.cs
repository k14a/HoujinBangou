using System.Globalization;
using System.Text.RegularExpressions;

namespace HoujinBangou;

/// <summary>一括ファイルの種類。</summary>
public enum BulkFileKind {
    /// <summary>全件データ（毎月末日時点。例: 00_zenkoku_all_20261130.zip）。</summary>
    All,
    /// <summary>差分データ（例: diff_20261208.zip）。</summary>
    Diff,
}

/// <summary>一括ファイルの名前から読み取った情報。</summary>
/// <param name="Path">ファイルのパス。</param>
/// <param name="Kind">全件か差分か。</param>
/// <param name="Date">ファイル名の日付（全件はその日時点、差分はその日の更新分）。</param>
/// <param name="Area">全件ファイルの地域（例: 00_zenkoku, 11_saitama）。差分は null。</param>
/// <param name="Part">分割番号（_01 など）。分割されていなければ null。</param>
public sealed record BulkFileName(string Path, BulkFileKind Kind, DateOnly Date, string? Area, int? Part) {
    private static readonly Regex AllPattern = new(
        @"^(?<area>\d{2}_[a-z]+)_all_(?<date>\d{8})(?:_(?<part>\d{2}))?\.(?:zip|csv|xml)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex DiffPattern = new(
        @"^diff_(?<date>\d{8})(?:_(?<part>\d{2}))?\.(?:zip|csv|xml)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>ファイル名を読む。一括ファイルの名前でなければ null（署名ファイル .asc なども null）。</summary>
    public static BulkFileName? TryParse(string path) {
        var name = System.IO.Path.GetFileName(path);
        var m = AllPattern.Match(name);
        var kind = BulkFileKind.All;
        if (!m.Success) {
            m = DiffPattern.Match(name);
            kind = BulkFileKind.Diff;
        }
        if (!m.Success
            || !DateOnly.TryParseExact(m.Groups["date"].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) {
            return null;
        }
        return new BulkFileName(
            path, kind, date,
            kind == BulkFileKind.All ? m.Groups["area"].Value.ToLowerInvariant() : null,
            m.Groups["part"].Success ? int.Parse(m.Groups["part"].Value, CultureInfo.InvariantCulture) : null);
    }
}

/// <summary>
/// 差分ファイルの提供日。法人番号公表サイトの説明に従い、土日・祝日・12 月 29 日〜1 月 3 日を除いた日に提供される。
/// </summary>
public static class DiffFileCalendar {
    /// <summary>
    /// 差分ファイルが提供される数（提供日で数えて 40 日分）。これより古い差分はダウンロードできない。
    /// 暦の 40 日ではない（2026-12-26 のサイトには、58 日前の 2026-10-29 までの 40 個があった）。
    /// </summary>
    public const int RetentionDays = 40;

    /// <summary>その日の差分ファイルが提供される日なら true。</summary>
    public static bool IsProvidedOn(DateOnly date) {
        if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) {
            return false;
        }

        if ((date.Month == 12 && date.Day >= 29) || (date.Month == 1 && date.Day <= 3)) {
            return false;
        }

        return !JapaneseHolidays.IsHoliday(date);
    }

    /// <summary><paramref name="today"/> の分まで提供されているとき、まだダウンロードできる最も古い差分の日付。</summary>
    public static DateOnly GetOldestAvailable(DateOnly today) {
        var d = today;
        for (var count = IsProvidedOn(d) ? 1 : 0; count < RetentionDays;) {
            d = d.AddDays(-1);
            if (IsProvidedOn(d)) {
                count++;
            }
        }

        return d;
    }

    /// <summary><paramref name="after"/> の翌日から <paramref name="until"/> までの提供日。</summary>
    public static IEnumerable<DateOnly> GetProvidedDates(DateOnly after, DateOnly until) {
        for (var d = after.AddDays(1); d <= until; d = d.AddDays(1)) {
            if (IsProvidedOn(d)) {
                yield return d;
            }
        }
    }
}

/// <summary><see cref="DiffCoverage.Check"/> の結果。</summary>
public sealed record DiffCoverageResult {
    /// <summary>基準にした全件ファイルの日付。</summary>
    public required DateOnly AllDate { get; init; }

    /// <summary>確認した最後の日（この日までの差分がそろっているかを見た）。</summary>
    public required DateOnly Until { get; init; }

    /// <summary>全件ファイルの翌日から <see cref="Until"/> までに提供されるはずの差分の日付。</summary>
    public required IReadOnlyList<DateOnly> ExpectedDates { get; init; }

    /// <summary>足りない差分の日付。</summary>
    public required IReadOnlyList<DateOnly> MissingDates { get; init; }

    /// <summary>足りない差分のうち、提供期間（40 日分）を過ぎてもうダウンロードできないと思われる日付。</summary>
    public required IReadOnlyList<DateOnly> ExpiredDates { get; init; }

    /// <summary>全件ファイルの日付以前の差分（全件に含まれているので不要）。</summary>
    public required IReadOnlyList<DateOnly> UnneededDates { get; init; }

    /// <summary>提供日ではないはずの日の差分（カレンダーの計算が実際と違う可能性がある）。</summary>
    public required IReadOnlyList<DateOnly> UnexpectedDates { get; init; }

    /// <summary>全件ファイルと差分で、<see cref="Until"/> 時点の最新までそろっていれば true。</summary>
    public bool IsComplete => this.MissingDates.Count == 0;
}

/// <summary>全件ファイル以降の差分ファイルがそろっているかを調べる。データベースには依存しない。</summary>
public static class DiffCoverage {
    /// <summary>
    /// 全件ファイルの日付と、持っている（または DB に反映した）差分の日付から、抜けている差分を調べる。
    /// </summary>
    /// <param name="allDate">全件ファイルの日付（その日の更新分まで含む。2026-11-30 の全件ファイルで確認）。</param>
    /// <param name="diffDates">持っている差分ファイルの日付。</param>
    /// <param name="until">どの日までの差分を求めるか。通常は「最新の差分が提供済みの日」（今日の分がまだ出ていなければ前の提供日）。</param>
    /// <param name="today">提供期間（40 日分）の判定に使う今日の日付。省略すると <paramref name="until"/>。</param>
    public static DiffCoverageResult Check(DateOnly allDate, IEnumerable<DateOnly> diffDates, DateOnly until, DateOnly? today = null) {
        var have = diffDates.ToHashSet();
        var expected = DiffFileCalendar.GetProvidedDates(allDate, until).ToList();
        var missing = expected.Where(d => !have.Contains(d)).ToList();
        var oldest = DiffFileCalendar.GetOldestAvailable(today ?? until);
        return new DiffCoverageResult {
            AllDate = allDate,
            Until = until,
            ExpectedDates = expected,
            MissingDates = missing,
            ExpiredDates = missing.Where(d => d < oldest).ToList(),
            UnneededDates = have.Where(d => d <= allDate).Order().ToList(),
            UnexpectedDates = have.Where(d => d > allDate && !DiffFileCalendar.IsProvidedOn(d)).Order().ToList(),
        };
    }
}

/// <summary><see cref="BulkFileVerifier.VerifyAsync"/> の結果。</summary>
public sealed record BulkFileVerification {
    /// <summary>調べたファイル（分割されている場合は分割番号の順）。</summary>
    public required IReadOnlyList<BulkFileName> Files { get; init; }

    /// <summary>読んだ行数。</summary>
    public required long RowCount { get; init; }

    /// <summary>見つかった問題（多い場合は先頭の数件だけ）。空なら問題なし。</summary>
    public required IReadOnlyList<string> Problems { get; init; }

    /// <summary>問題の総数。</summary>
    public required long ProblemCount { get; init; }

    /// <summary>署名の確認結果（中の CSV・XML ごと）。署名を確かめなかった場合は空。</summary>
    public IReadOnlyList<SignatureCheck> Signatures { get; init; } = [];

    /// <summary>問題がなければ true。署名がないだけ（<see cref="SignatureStatus.Missing"/>）は問題にしない。</summary>
    public bool IsValid => this.ProblemCount == 0;
}

/// <summary>一括ファイルの中身がファイル名と合っているかを調べる。</summary>
public static class BulkFileVerifier {
    private const int MaxProblems = 5;

    /// <summary>
    /// 1 つの一括ファイル（分割されている場合は _01, _02 … のすべて）を読み、次を調べる。
    /// <list type="bullet">
    /// <item>一連番号が 1 から抜けなく続いているか（分割をまたいで通し番号）</item>
    /// <item>差分ファイル: 全行の更新年月日がファイル名の日付と同じか</item>
    /// <item>全件ファイル: 更新年月日がファイル名の日付より後の行がないか</item>
    /// <item><paramref name="verifySignature"/> が true なら、署名（.asc）が国税庁の鍵による正しい署名か（<see cref="BulkFileSignature"/>）</item>
    /// </list>
    /// </summary>
    public static async Task<BulkFileVerification> VerifyAsync(
        IEnumerable<BulkFileName> parts, CorporationFileOptions? options = null, bool verifySignature = true,
        CancellationToken cancellationToken = default) {
        var files = parts.OrderBy(p => p.Part ?? 0).ToList();
        if (files.Count == 0) {
            throw new ArgumentException("ファイルを 1 つ以上指定してください。", nameof(parts));
        }

        if (files.Select(f => (f.Kind, f.Date, f.Area)).Distinct().Count() != 1) {
            throw new ArgumentException("同じ一括ファイル（種類・日付・地域が同じ）の分割だけを指定してください。", nameof(parts));
        }

        var first = files[0];
        var problems = new List<string>();
        long problemCount = 0;
        void Report(string message) {
            problemCount++;
            if (problems.Count < MaxProblems) {
                problems.Add(message);
            }
        }

        long count = 0;
        foreach (var file in files) {
            await foreach (var c in CorporationFile.ReadAsync(file.Path, options, cancellationToken).ConfigureAwait(false)) {
                count++;
                if (c.SequenceNumber != count) {
                    Report($"{Path.GetFileName(file.Path)}: 一連番号が {count} のはずの行が {c.SequenceNumber} です（法人番号 {c.CorporateNumber}）。");
                    count = c.SequenceNumber; // 以降は続きから数える
                }
                if (first.Kind == BulkFileKind.Diff && c.UpdateDate != first.Date) {
                    Report($"{Path.GetFileName(file.Path)}: 一連番号 {c.SequenceNumber} の更新年月日 {c.UpdateDate:yyyy-MM-dd} がファイル名の日付と違います。");
                }

                if (first.Kind == BulkFileKind.All && c.UpdateDate > first.Date) {
                    Report($"{Path.GetFileName(file.Path)}: 一連番号 {c.SequenceNumber} の更新年月日 {c.UpdateDate:yyyy-MM-dd} がファイル名の日付より後です。");
                }
            }
        }
        if (count == 0 && first.Kind == BulkFileKind.All) {
            Report($"{Path.GetFileName(first.Path)}: 行がありません。");
        }

        var signatures = new List<SignatureCheck>();
        if (verifySignature) {
            foreach (var file in files) {
                foreach (var check in await BulkFileSignature.VerifyFileAsync(file.Path, cancellationToken).ConfigureAwait(false)) {
                    signatures.Add(check);
                    if (check.Status == SignatureStatus.Invalid) {
                        Report($"{check.Name}: 署名が正しくありません（{check.Reason}）。");
                    }
                }
            }
        }

        return new BulkFileVerification {
            Files = files, RowCount = count, Problems = problems, ProblemCount = problemCount, Signatures = signatures,
        };
    }
}
