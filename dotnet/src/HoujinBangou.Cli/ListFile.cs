using System.Text;
using System.Text.Json;

namespace HoujinBangou.Cli;

/// <summary>--list に渡す一覧ファイル（CSV / TSV / JSON）の読み込みのうち、法人番号の一覧と会社名の一覧に共通の部分。</summary>
internal static class ListFile {
    /// <summary>形式を拡張子（.csv / .tsv / .json）と中身の先頭で確かめ、全体を文字列にして返す。</summary>
    public static async Task<(string Extension, string Text)> LoadAsync(string path, string bulkFileHint, CancellationToken ct) {
        if (!File.Exists(path)) {
            throw new UsageException($"ファイルが見つかりません: {path}");
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".csv" or ".tsv" or ".json")) {
            var message = $"--list には .csv / .tsv / .json のファイルを指定してください: {path}";
            throw new UsageException(ext is ".zip" or ".xml" ? $"{message}\n{bulkFileHint}" : message);
        }

        await CheckContentAsync(CorporationFile.ReadHead(path), ext, path, bulkFileHint);
        return (ext, Decode(await File.ReadAllBytesAsync(path, ct)));
    }

    /// <summary>CSV / TSV を、レコードの最初の行番号と一緒に 1 件ずつ返す（空行は除く）。</summary>
    public static async IAsyncEnumerable<(long Line, List<string?> Fields)> ReadRecordsAsync(string text, char delimiter, string path) {
        var parser = new CsvLineParser(new StringReader(text), delimiter);
        while (true) {
            var fields = new List<string?>();
            var line = parser.LineNumber + 1;
            try {
                if (!await parser.ReadRecordAsync(fields)) {
                    yield break;
                }
            } catch (FormatException ex) {
                throw new FormatException($"{path} の {line} 行目を読めません（{ex.Message}）。");
            }

            if (!fields.All(string.IsNullOrWhiteSpace)) {
                yield return (line, fields);
            }
        }
    }

    public static JsonDocument ParseJsonArray(string text, string path, string what) {
        JsonDocument doc;
        try {
            doc = JsonDocument.Parse(text);
        } catch (JsonException) {
            throw new FormatException($"JSON として読めません: {path}");
        }

        if (doc.RootElement.ValueKind == JsonValueKind.Array) {
            return doc;
        }

        doc.Dispose();
        throw new FormatException($"JSON は、{what}の配列か、{what}を含むオブジェクトの配列にしてください: {path}");
    }

    public static string? FindColumn(List<string> names, string? column, string[] defaults)
        => column is not null
            ? (names.Contains(column) ? column : null)
            : defaults.FirstOrDefault(names.Contains);

    public static UsageException ColumnNotFound(string path, string? column, List<string> names, string what, string option) {
        var message = column is null
            ? $"{what}の列が分かりません。{option} で列名を指定してください"
            : $"列「{column}」がありません";
        return new UsageException($"{message}: {path}（ある列: {string.Join(", ", names)}）");
    }

    /// <summary>先頭だけを見て、一覧ファイルではないものを止める（一括ファイルは 1 GB を超えるので、全体を読む前に調べる）。</summary>
    private static async Task CheckContentAsync(byte[] head, string ext, string path, string bulkFileHint) {
        var content = FileContent.Describe(head);
        if (content == FileContent.Empty) {
            throw new UsageException($"一覧ファイルが空です: {path}");
        }

        if (content is null && await IsBulkCsvAsync(head)) {
            throw new UsageException($"--list に指定したのは国税庁の一括ファイルです: {path}\n{bulkFileHint}");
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

    /// <summary>BOM があればそれに従い、なければ UTF-8、だめなら Shift_JIS とみなす（Excel の CSV は Shift_JIS のことが多い）。</summary>
    private static string Decode(byte[] bytes) {
        var fallback = CorporationFile.LooksLikeUtf8(bytes, endOfStream: true) ? new UTF8Encoding(false) : CorporationFile.ShiftJis;
        using var reader = new StreamReader(new MemoryStream(bytes), fallback, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
