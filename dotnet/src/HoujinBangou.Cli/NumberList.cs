using System.Text;
using System.Text.Json;

namespace HoujinBangou.Cli;

/// <summary>法人番号の一覧ファイル（CSV / TSV / JSON）を読んだ結果。</summary>
internal sealed class NumberList {
    /// <summary>--column を省略したときに法人番号の列とみなす列名（先に書いたものを優先）。</summary>
    private static readonly string[] DefaultColumns = ["corporateNumber", "法人番号"];

    private readonly Dictionary<string, string> _locations = new(StringComparer.Ordinal);
    private readonly List<string> _numbers = [];
    private readonly List<string> _invalid = [];
    private int _duplicates;
    private int _blanks;

    /// <summary>重複を除いた法人番号（ファイルに出てきた順）。</summary>
    public IReadOnlyList<string> Numbers => this._numbers;

    private const string BulkFileHint =
        "国税庁の一括ファイルから取り出すときは、houjin file <一括ファイル> --list <一覧ファイル> の形で指定してください。";

    /// <summary>ファイルを読む。形式は拡張子（.csv / .tsv / .json）で決める。</summary>
    public static async Task<NumberList> ReadAsync(string path, string? column, CancellationToken ct) {
        if (!File.Exists(path)) {
            throw new UsageException($"ファイルが見つかりません: {path}");
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".csv" or ".tsv" or ".json")) {
            var message = $"--list には .csv / .tsv / .json のファイルを指定してください: {path}";
            throw new UsageException(ext is ".zip" or ".xml" ? $"{message}\n{BulkFileHint}" : message);
        }

        await CheckContentAsync(CorporationFile.ReadHead(path), ext, path);

        var text = Decode(await File.ReadAllBytesAsync(path, ct));
        var list = new NumberList();
        if (ext == ".json") {
            list.ReadJson(text, path, column);
        } else {
            await list.ReadDelimitedAsync(text, ext == ".tsv" ? '\t' : ',', path, column);
        }

        return list;
    }

    /// <summary>先頭だけを見て、一覧ファイルではないものを止める（一括ファイルは 1 GB を超えるので、全体を読む前に調べる）。</summary>
    private static async Task CheckContentAsync(byte[] head, string ext, string path) {
        var content = FileContent.Describe(head);
        if (content == FileContent.Empty) {
            throw new UsageException($"一覧ファイルが空です: {path}");
        }

        if (content is null && await IsBulkCsvAsync(head)) {
            throw new UsageException($"--list に指定したのは国税庁の一括ファイルです: {path}\n{BulkFileHint}");
        }

        if (content is null or FileContent.Utf16 || (content == FileContent.Json && ext == ".json")) {
            return;
        }

        var kind = ext[1..].ToUpperInvariant();
        throw new UsageException($"一覧ファイルが {kind} ではありません。中身は「{content}」のようです: {path}");
    }

    private static async Task<bool> IsBulkCsvAsync(byte[] head) {
        var end = Array.IndexOf(head, (byte)'\n');
        var fields = new List<string?>();
        try {
            await new CsvLineParser(new StringReader(Decode(end < 0 ? head : head[..end]))).ReadRecordAsync(fields);
        } catch (FormatException) {
            return false;
        }

        return FileContent.IsBulkRow(fields);
    }

    /// <summary>形式の誤り・空欄・重複を知らせる。</summary>
    public async Task WriteNotesAsync(TextWriter stderr) {
        if (this._invalid.Count > 0) {
            await stderr.WriteLineAsync($"注意: 法人番号として正しくない値が {this._invalid.Count} 件ありました（取得しません）。");
            foreach (var x in this._invalid) {
                await stderr.WriteLineAsync($"  {x}");
            }
        }

        if (this._blanks > 0) {
            await stderr.WriteLineAsync($"注意: 法人番号が空欄の行が {this._blanks} 件ありました。");
        }

        if (this._duplicates > 0) {
            await stderr.WriteLineAsync($"注意: 重複した法人番号が {this._duplicates} 件ありました（1 回だけ取得します）。");
        }
    }

    /// <summary>見つからなかった法人番号を知らせる。</summary>
    public async Task WriteNotFoundAsync(IReadOnlySet<string> found, TextWriter stderr) {
        var missing = this._numbers.Where(n => !found.Contains(n)).ToList();
        if (missing.Count == 0) {
            return;
        }

        await stderr.WriteLineAsync($"注意: 見つからない法人番号が {missing.Count} 件ありました。");
        foreach (var n in missing) {
            await stderr.WriteLineAsync($"  {this._locations[n]}: {n}");
        }
    }

    private void Add(string? value, string location) {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value)) {
            this._blanks++;
        } else if (value.Length != 13 || !value.All(char.IsAsciiDigit)) {
            this._invalid.Add($"{location}: {value}（13 桁の半角数字ではありません）");
        } else if (!CorporateNumber.IsValid(value)) {
            this._invalid.Add($"{location}: {value}（チェックデジットが一致しません）");
        } else if (this._locations.TryAdd(value, location)) {
            this._numbers.Add(value);
        } else {
            this._duplicates++;
        }
    }

    private async Task ReadDelimitedAsync(string text, char delimiter, string path, string? column) {
        var parser = new CsvLineParser(new StringReader(text), delimiter);
        var fields = new List<string?>();
        int? index = null;
        while (true) {
            var line = parser.LineNumber + 1;
            try {
                if (!await parser.ReadRecordAsync(fields)) {
                    break;
                }
            } catch (FormatException ex) {
                throw new FormatException($"{path} の {line} 行目を読めません（{ex.Message}）。");
            }

            if (fields.All(string.IsNullOrWhiteSpace)) {
                continue; // 空行
            }

            if (index is null) {
                var header = fields.Select(f => f!.Trim()).ToList();
                var name = FindColumn(header, column);
                if (name is not null) {
                    index = header.IndexOf(name);
                    continue;
                }

                // 列名の行がなく、法人番号だけが並ぶファイル
                if (column is not null || fields.Count > 1) {
                    throw ColumnNotFound(path, column, header);
                }

                index = 0;
            }
            this.Add(index < fields.Count ? fields[index.Value] : null, $"{line} 行目");
        }
    }

    private void ReadJson(string text, string path, string? column) {
        JsonDocument doc;
        try {
            doc = JsonDocument.Parse(text);
        } catch (JsonException) {
            throw new FormatException($"JSON として読めません: {path}");
        }

        using (doc) {
            if (doc.RootElement.ValueKind != JsonValueKind.Array) {
                throw new FormatException($"JSON は、法人番号の配列か、法人番号を含むオブジェクトの配列にしてください: {path}");
            }

            var items = doc.RootElement.EnumerateArray().ToList();
            var keys = items.Where(x => x.ValueKind == JsonValueKind.Object)
                .SelectMany(x => x.EnumerateObject().Select(p => p.Name)).Distinct().ToList();
            var name = FindColumn(keys, column);
            if (name is null && (column is not null || items.Any(x => x.ValueKind == JsonValueKind.Object))) {
                throw ColumnNotFound(path, column, keys);
            }

            for (var i = 0; i < items.Count; i++) {
                var value = items[i];
                if (value.ValueKind == JsonValueKind.Object && !value.TryGetProperty(name!, out value)) {
                    value = default; // このオブジェクトには列がない
                }

                var location = $"{i + 1} 件目";
                switch (value.ValueKind) {
                    case JsonValueKind.String:
                        this.Add(value.GetString(), location);
                        break;
                    case JsonValueKind.Number:
                        this.Add(value.GetRawText(), location);
                        break;
                    case JsonValueKind.Undefined or JsonValueKind.Null:
                        this.Add(null, location);
                        break;
                    default:
                        this._invalid.Add($"{location}: 文字列でも数値でもありません");
                        break;
                }
            }
        }
    }

    private static string? FindColumn(List<string> names, string? column)
        => column is not null
            ? (names.Contains(column) ? column : null)
            : DefaultColumns.FirstOrDefault(names.Contains);

    private static UsageException ColumnNotFound(string path, string? column, List<string> names) {
        var what = column is null
            ? "法人番号の列が分かりません。--column で列名を指定してください"
            : $"列「{column}」がありません";
        return new UsageException($"{what}: {path}（ある列: {string.Join(", ", names)}）");
    }

    /// <summary>BOM があればそれに従い、なければ UTF-8、だめなら Shift_JIS とみなす（Excel の CSV は Shift_JIS のことが多い）。</summary>
    private static string Decode(byte[] bytes) {
        var fallback = CorporationFile.LooksLikeUtf8(bytes, endOfStream: true) ? new UTF8Encoding(false) : CorporationFile.ShiftJis;
        using var reader = new StreamReader(new MemoryStream(bytes), fallback, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
