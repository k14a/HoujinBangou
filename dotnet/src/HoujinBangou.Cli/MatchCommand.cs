using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HoujinBangou.Cli;

/// <summary>会社名の一覧から法人番号を探す（houjin match）。</summary>
internal static class MatchCommand {
    private const int DefaultMaxCandidates = 10;

    /// <summary>候補の法人について出力する項目（名前は file などの出力と同じ）。</summary>
    private static readonly (string Header, Func<Corporation, string?> Get)[] CandidateColumns = [
        ("corporateNumber", c => c.CorporateNumber),
        ("name", c => c.Name),
        ("kind", c => c.Kind),
        ("prefectureName", c => c.PrefectureName),
        ("cityName", c => c.CityName),
        ("streetNumber", c => c.StreetNumber),
        ("postCode", c => c.PostCode),
        ("closeDate", c => OutputWriters.Date(c.CloseDate)),
        ("closeCause", c => c.CloseCause),
        ("successorCorporateNumber", c => c.SuccessorCorporateNumber),
    ];

    public static async Task<int> RunAsync(ParsedArgs parsed, TextWriter stdout, TextWriter stderr, CancellationToken ct) {
        var format = CliApp.ParseFormat(parsed.Get("-f", "--format"));
        var outputPath = parsed.Get("-o", "--output");
        var bom = parsed.Has("--bom");
        var listPath = parsed.Get("--list") ?? throw new UsageException("会社名の一覧ファイルを --list で指定してください。");
        var nameColumn = parsed.Get("--name-column");
        var addressColumn = parsed.Get("--address-column");
        var maxCandidates = CliApp.ParseInt(parsed.Get("--max-candidates"), "--max-candidates", DefaultMaxCandidates, min: 1);
        var paths = SortByDate(CliApp.BulkFilePaths(parsed));
        var options = CliApp.BulkFileOptions(parsed, stderr);
        parsed.EnsureAllConsumed();
        CliApp.EnsureOutputIsNotList(outputPath, listPath);

        var list = await NameList.ReadAsync(listPath, nameColumn, addressColumn, ct);
        if (list.Blanks > 0) {
            await stderr.WriteLineAsync($"注意: 会社名が空欄の行が {list.Blanks} 件ありました（探しません）。");
        }

        if (list.Entries.Count == 0) {
            throw new UsageException($"探す会社名がありません: {listPath}");
        }

        var matcher = new NameMatcher(list.Entries);
        await foreach (var c in CliApp.ReadFiles(paths, options, _ => true, ct)) {
            matcher.Add(c);
        }

        var results = matcher.GetResults().ToList();
        await using (var writer = CliApp.OpenWriter(outputPath, stdout, bom)) {
            if (format == OutputFormat.Json) {
                await WriteJsonAsync(results, maxCandidates, writer);
            } else {
                await WriteDelimitedAsync(results, maxCandidates, format == OutputFormat.Tsv ? '\t' : ',', writer);
            }

            await writer.FlushAsync(ct);
        }

        int Count(string result) => results.Count(r => r.Result == result);
        await stderr.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"{results.Count} 件のうち、{NameMatcher.Matched} {Count(NameMatcher.Matched)} 件、{NameMatcher.NeedsReview} {Count(NameMatcher.NeedsReview)} 件、{NameMatcher.NotFound} {Count(NameMatcher.NotFound)} 件"));
        return CliApp.ExitOk;
    }

    /// <summary>すべてのファイル名から日付が分かれば、古い順に並べる（全件のあとに差分を反映するため）。</summary>
    private static List<string> SortByDate(List<string> paths) {
        var names = paths.Select(BulkFileName.TryParse).ToList();
        return names.Contains(null) ? paths : [.. names.OrderBy(n => n!.Date).Select(n => n!.Path)];
    }

    private static async Task WriteDelimitedAsync(List<NameMatchResult> results, int maxCandidates, char delimiter, TextWriter writer) {
        string[] header = ["row", "inputName", "inputAddress", "result", "reason", "candidateCount", .. CandidateColumns.Select(c => c.Header)];
        await writer.WriteAsync(string.Join(delimiter, header) + "\r\n");
        var sb = new StringBuilder();
        foreach (var r in results) {
            string?[] input = [Number(r.Entry.Row), r.Entry.Name, r.Entry.Address, r.Result, r.Reason, Number(r.Candidates.Count)];
            foreach (var c in r.Candidates.Take(maxCandidates).DefaultIfEmpty()) {
                sb.Clear();
                foreach (var value in input.Concat(CandidateColumns.Select(col => c is null ? null : col.Get(c)))) {
                    OutputWriters.AppendField(sb, value, delimiter);
                    sb.Append(delimiter);
                }

                sb.Length--;
                await writer.WriteAsync(sb.Append("\r\n").ToString());
            }
        }
    }

    private static async Task WriteJsonAsync(List<NameMatchResult> results, int maxCandidates, TextWriter writer) {
        var first = true;
        await writer.WriteAsync("[");
        foreach (var r in results) {
            var item = new {
                r.Entry.Row,
                InputName = r.Entry.Name,
                InputAddress = r.Entry.Address,
                r.Result,
                r.Reason,
                CandidateCount = r.Candidates.Count,
                Candidates = r.Candidates.Take(maxCandidates).Select(c => CandidateColumns.ToDictionary(col => col.Header, col => col.Get(c))),
            };
            await writer.WriteAsync(first ? "\n" : ",\n");
            await writer.WriteAsync(OutputWriters.Indent(JsonSerializer.Serialize(item, OutputWriters.JsonOptions)));
            first = false;
        }

        await writer.WriteAsync("\n]\n");
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
