namespace HoujinBangou.Cli;

/// <summary><c>houjin download</c>: 手元のフォルダを最新にするのに足りない一括ファイルをダウンロードする。</summary>
internal static class BulkFileDownloadCommand {
    private static readonly string[] Extensions = [".zip", ".csv", ".xml"];

    public static async Task<int> RunAsync(
        ParsedArgs parsed, TextWriter stdout, TextWriter stderr, Func<BulkFileDownloader> createDownloader, CancellationToken ct) {
        if (parsed.Positionals.Count != 1) {
            throw new UsageException("ダウンロードしたファイルを置くフォルダを 1 つ指定してください。");
        }

        var folder = parsed.Positionals[0];
        var area = parsed.Get("--area") ?? "00";
        var format = ParseType(parsed.Get("--type"));
        var allDateOption = CliApp.ParseDate(parsed.Get("--all-date"), "--all-date");
        var noDiff = parsed.Has("--no-diff");
        var force = parsed.Has("--force");
        var dryRun = parsed.Has("--dry-run");
        var intervalMs = CliApp.ParseInt(parsed.Get("--interval"), "--interval", CliApp.DefaultIntervalMs, min: 0);
        parsed.EnsureAllConsumed();
        if (!IsAreaCode(area)) {
            throw new UsageException($"--area は 00（全国）、01〜47（都道府県コード）、99（国外）のいずれかを指定してください: {area}");
        }

        if (allDateOption is not null && noDiff) {
            throw new UsageException("--all-date と --no-diff は同時に指定できません。");
        }

        if (File.Exists(folder)) {
            throw new UsageException($"フォルダではなくファイルです: {folder}");
        }

        var files = ReadFolder(folder, format, skipBroken: force);
        // --force では手元のファイルをないものとして選び直す（もう提供されていない差分の判定にだけは使う）
        var allFiles = files.Where(f => !force && f.Kind == BulkFileKind.All && f.Area![..2] == area).ToList();
        var diffDates = files.Where(f => f.Kind == BulkFileKind.Diff).Select(f => f.Date).ToHashSet();

        using var downloader = createDownloader();
        var requested = false;
        // サイトへのアクセスは、必ず間隔を空けて 1 つずつ行う
        async Task<T> RequestAsync<T>(Func<Task<T>> request) {
            if (requested && intervalMs > 0) {
                await Task.Delay(intervalMs, ct);
            }

            requested = true;
            return await request();
        }

        IReadOnlyList<BulkFileLink> diffLinks = noDiff ? [] : await RequestAsync(() => downloader.GetLinksAsync(BulkFileKind.Diff, format, ct));
        List<DateOnly> LostDates(DateOnly allDate) {
            var oldest = diffLinks.Min(l => l.Date);
            return DiffFileCalendar.GetProvidedDates(allDate, oldest.AddDays(-1)).Where(d => !diffDates.Contains(d)).ToList();
        }

        // 基準にする全件ファイルを決める。手元の全件に差分を足していけるなら、大きな全件はダウンロードし直さない
        var downloads = new List<BulkFileLink>();
        DateOnly baseDate;
        if (allDateOption is { } specified) {
            baseDate = specified;
            await stdout.WriteLineAsync($"全件ファイル: {BulkFileCheck.Format(baseDate)}（--all-date で指定）");
        } else {
            DateOnly? local = allFiles.Count > 0 ? allFiles.Max(f => f.Date) : null;
            var lost = local is { } l && !noDiff ? LostDates(l) : [];
            if (lost.Count > 0) {
                await stdout.WriteLineAsync(
                    $"手元の全件ファイル（{BulkFileCheck.Format(local!.Value)}）に続く差分のうち、{BulkFileCheck.Join(lost)} はもう提供されていません。最新の全件ファイルを使います。");
            }

            // 分割されたファイルは、前回の途中で止まって一部だけのことがあるので、サイトの一覧と比べる
            var split = allFiles.Any(f => f.Date == local && f.Part is not null);
            if (local is null || noDiff || lost.Count > 0 || split) {
                var links = (await RequestAsync(() => downloader.GetLinksAsync(BulkFileKind.All, format, ct)))
                    .Where(x => x.AreaCode == area).ToList();
                if (links.Count == 0) {
                    throw new BulkFileDownloadException($"地域 {area} の全件ファイルが、ダウンロードページにありません。");
                }

                var latest = links[0].Date;
                if (local is null || noDiff || lost.Count > 0 || latest == local) {
                    downloads.AddRange(links.Where(x => !allFiles.Any(f => f.Date == x.Date && f.Part == x.Part)));
                    local = latest;
                }
            }

            baseDate = local.Value;
            var state = downloads.Count == 0 ? "手元にあります" : $"{string.Join("、", downloads.Select(x => x.Size))} をダウンロードします";
            await stdout.WriteLineAsync($"全件ファイル: {BulkFileCheck.Format(baseDate)}（{state}）");
        }

        var complete = true;
        if (!noDiff) {
            var newer = diffLinks.Where(x => x.Date > baseDate).OrderBy(x => x.Date).ToList();
            var missing = newer.Where(x => force || !diffDates.Contains(x.Date)).ToList();
            downloads.AddRange(missing);
            await stdout.WriteLineAsync(
                newer.Count == 0 ? "差分ファイル: 全件ファイルより新しい差分はまだありません。"
                : missing.Count == 0 ? $"差分ファイル: {BulkFileCheck.Format(newer[^1].Date)} の分まで手元にあります。"
                : $"差分ファイル: {missing.Count} 日分をダウンロードします: {BulkFileCheck.Join(missing.Select(x => x.Date))}");
            var lost = LostDates(baseDate);
            if (lost.Count > 0) {
                complete = false;
                await stdout.WriteLineAsync(
                    $"注意: {BulkFileCheck.Join(lost)} の差分はもう提供されていないので、最新の状態にはできません。最新の全件ファイルからやり直すか、Web-API で取り直してください。");
            }
        }

        if (dryRun) {
            await stdout.WriteLineAsync($"--dry-run なのでダウンロードしていません（対象は {downloads.Count} 個）。");
            return complete ? CliApp.ExitOk : CliApp.ExitError;
        }

        Directory.CreateDirectory(folder);
        var done = 0;
        foreach (var link in downloads) {
            await stderr.WriteLineAsync($"ダウンロード中 ({done + 1}/{downloads.Count}): {Describe(link)}");
            string path;
            try {
                path = await RequestAsync(() => downloader.DownloadAsync(link, folder, overwrite: force, ct));
            } catch (Exception ex) when (ex is BulkFileDownloadException or OperationCanceledException) {
                await stderr.WriteLineAsync($"注意: {downloads.Count} 個のうち {done} 個を保存しました。もう一度実行すると、{(force ? "最初からダウンロードし直します" : "残りをダウンロードします")}。");
                throw;
            }

            done++;
            await stdout.WriteLineAsync($"  OK  {path}（{BulkFileCheck.Count((new FileInfo(path).Length + 1023) / 1024)} KB、署名 OK）");
        }

        await stdout.WriteLineAsync(done == 0 ? "ダウンロードするファイルはありません。" : $"{done} 個のファイルをダウンロードしました。");
        return complete ? CliApp.ExitOk : CliApp.ExitError;
    }

    /// <summary>フォルダの直下にある一括ファイル。別の形式が混ざっていればエラーにする（名前が同じで見分けられないため）。</summary>
    private static List<BulkFileName> ReadFolder(string folder, BulkFileFormat format, bool skipBroken) {
        var files = new List<BulkFileName>();
        if (!Directory.Exists(folder)) {
            return files;
        }

        foreach (var path in Directory.EnumerateFiles(folder)
                     .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                     .Order(StringComparer.Ordinal)) {
            if (BulkFileName.TryParse(path) is not { } file) {
                continue;
            }

            BulkFileFormat actual;
            try {
                actual = CorporationFile.DetectFormat(path);
            } catch (CorporationFileFormatException) when (skipBroken) {
                continue; // 壊れたファイルを取り直せるようにする
            }

            if (actual != format) {
                throw new UsageException(
                    $"{path} は {FormatName(actual)} です。形式が違っても名前が同じなので、{FormatName(format)} は別のフォルダに置いてください。");
            }

            files.Add(file);
        }

        return files;
    }

    private static string Describe(BulkFileLink link) {
        var part = link.Part is { } p ? $" 分割{p}" : "";
        return link.Kind == BulkFileKind.All
            ? $"全件 {BulkFileCheck.Format(link.Date)} 地域 {link.AreaCode}{part}（{link.Size}）"
            : $"差分 {BulkFileCheck.Format(link.Date)}{part}（{link.Size}）";
    }

    private static bool IsAreaCode(string s)
        => s.Length == 2 && s.All(char.IsAsciiDigit) && (string.CompareOrdinal(s, "47") <= 0 || s == "99");

    private static BulkFileFormat ParseType(string? s) => s switch {
        null or "csv" => BulkFileFormat.CsvUnicode,
        "csv-sjis" => BulkFileFormat.CsvShiftJis,
        "xml" => BulkFileFormat.XmlUnicode,
        _ => throw new UsageException($"--type は csv, csv-sjis, xml のいずれかを指定してください: {s}"),
    };

    private static string FormatName(BulkFileFormat format) => format switch {
        BulkFileFormat.CsvUnicode => "CSV の Unicode 版",
        BulkFileFormat.CsvShiftJis => "CSV の Shift_JIS 版",
        _ => "XML 版",
    };
}
