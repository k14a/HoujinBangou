namespace HoujinBangou.Cli;

/// <summary><c>houjin check</c>: 全件ファイル以降の差分ファイルがそろっているかを調べる。</summary>
internal static class BulkFileCheck
{
    private static readonly string[] Extensions = [".zip", ".csv", ".xml"];

    public static async Task<int> RunAsync(ParsedArgs parsed, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        if (parsed.Positionals.Count == 0)
            throw new UsageException("一括ファイルか、一括ファイルを置いたフォルダを指定してください。");
        var today = CliApp.ParseDate(parsed.Get("--today"), "--today") ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(9));
        var until = CliApp.ParseDate(parsed.Get("--until"), "--until");
        var allDateOption = CliApp.ParseDate(parsed.Get("--all-date"), "--all-date");
        var verify = parsed.Has("--verify");
        parsed.EnsureAllConsumed();

        var files = new List<BulkFileName>();
        foreach (var path in CollectPaths(parsed.Positionals))
        {
            if (BulkFileName.TryParse(path) is { } name)
                files.Add(name);
            else
                await stderr.WriteLineAsync($"注意: 一括ファイルの名前ではないので読み飛ばします: {path}");
        }

        var allFiles = files.Where(f => f.Kind == BulkFileKind.All).ToList();
        var diffFiles = files.Where(f => f.Kind == BulkFileKind.Diff).ToList();
        DateOnly allDate;
        if (allDateOption is { } d)
        {
            allDate = d;
            await stdout.WriteLineAsync($"全件ファイル: {Format(allDate)}（--all-date で指定）");
        }
        else if (allFiles.Count > 0)
        {
            allDate = allFiles.Max(f => f.Date);
            var names = allFiles.Where(f => f.Date == allDate).Select(f => Path.GetFileName(f.Path)).Distinct().Order(StringComparer.Ordinal);
            await stdout.WriteLineAsync($"全件ファイル: {Format(allDate)}（{string.Join(", ", names)}）");
        }
        else
        {
            throw new UsageException("全件ファイルが見つかりません。全件ファイルも指定するか、--all-date で全件の日付を指定してください。");
        }

        // 既定では、今日より前の最後の提供日まで（今日の分はまだ出ていないことがある）
        var untilDate = until ?? LastProvidedBefore(today);
        var result = DiffCoverage.Check(allDate, diffFiles.Select(f => f.Date), untilDate, today);

        if (result.ExpectedDates.Count == 0)
        {
            await stdout.WriteLineAsync($"確認した期間: {Format(allDate.AddDays(1))} 〜 {Format(untilDate)}（差分の提供日はありません）");
        }
        else
        {
            await stdout.WriteLineAsync(
                $"確認した期間: {Format(result.ExpectedDates[0])} 〜 {Format(untilDate)}（差分の提供日 {result.ExpectedDates.Count} 日）");
        }
        if (result.IsComplete)
        {
            await stdout.WriteLineAsync($"差分ファイル: そろっています（{result.ExpectedDates.Count} 日分）。");
        }
        else
        {
            await stdout.WriteLineAsync($"差分ファイル: {result.MissingDates.Count} 日分が足りません: {Join(result.MissingDates)}");
            if (result.ExpiredDates.Count > 0)
            {
                await stdout.WriteLineAsync(
                    $"  うち {Join(result.ExpiredDates)} は提供期間（{DiffFileCalendar.RetentionDays} 日）を過ぎている可能性があります。次の全件ファイルを待つか、Web-API で取り直してください。");
            }
        }
        if (result.UnneededDates.Count > 0)
            await stdout.WriteLineAsync($"不要な差分（全件ファイルに含まれる）: {Join(result.UnneededDates)}");
        if (result.UnexpectedDates.Count > 0)
            await stdout.WriteLineAsync($"注意: 提供日ではないはずの日の差分があります（祝日の計算が実際と違う可能性）: {Join(result.UnexpectedDates)}");
        var newer = diffFiles.Select(f => f.Date).Where(x => x > untilDate).Distinct().Order().ToList();
        if (newer.Count > 0)
            await stdout.WriteLineAsync($"確認した期間より後の差分: {Join(newer)}");

        var ok = result.IsComplete;
        if (verify)
        {
            await stdout.WriteLineAsync("中身の確認:");
            var options = new CorporationFileOptions();
            // 同じフォルダにある同じ一括ファイルの分割（_01, _02 …）はまとめて読む
            var groups = files
                .Where(f => f.Kind == BulkFileKind.Diff ? f.Date > allDate && f.Date <= untilDate : f.Date == allDate)
                .GroupBy(f => (Dir: Path.GetDirectoryName(Path.GetFullPath(f.Path)), f.Kind, f.Date, f.Area))
                .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Date).ThenBy(g => g.Key.Dir, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var label = string.Join(", ", group.OrderBy(f => f.Part ?? 0).Select(f => f.Path));
                BulkFileVerification v;
                try
                {
                    v = await BulkFileVerifier.VerifyAsync(group, options, verifySignature: true, ct);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or System.Xml.XmlException)
                {
                    ok = false;
                    await stdout.WriteLineAsync($"  NG  {label}（読めません: {ex.Message}）");
                    continue;
                }
                if (v.IsValid)
                {
                    await stdout.WriteLineAsync($"  OK  {label}（{Count(v.RowCount)} 行、{SignatureLabel(v.Signatures)}）");
                }
                else
                {
                    ok = false;
                    await stdout.WriteLineAsync($"  NG  {label}（{Count(v.RowCount)} 行、問題 {Count(v.ProblemCount)} 件）");
                    foreach (var p in v.Problems)
                        await stdout.WriteLineAsync($"      {p}");
                }
            }
        }

        return ok ? CliApp.ExitOk : CliApp.ExitError;
    }

    private static string SignatureLabel(IReadOnlyList<SignatureCheck> signatures)
    {
        if (signatures.Count > 0 && signatures.All(s => s.Status == SignatureStatus.Valid))
            return "署名 OK";
        if (signatures.All(s => s.Status == SignatureStatus.Missing))
            return "署名なし";
        return "署名なしのファイルあり";
    }

    private static DateOnly LastProvidedBefore(DateOnly today)
    {
        var d = today.AddDays(-1);
        while (!DiffFileCalendar.IsProvidedOn(d))
            d = d.AddDays(-1);
        return d;
    }

    private static IEnumerable<string> CollectPaths(IEnumerable<string> inputs)
    {
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                foreach (var f in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                             .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                             .Order(StringComparer.Ordinal))
                {
                    yield return f;
                }
            }
            else if (File.Exists(input))
            {
                yield return input;
            }
            else
            {
                throw new UsageException($"ファイルかフォルダが見つかりません: {input}");
            }
        }
    }

    private static string Format(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string Count(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Join(IEnumerable<DateOnly> dates) => string.Join(", ", dates.Select(Format));
}
