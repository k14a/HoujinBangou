using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace HoujinBangou.Cli;

internal enum OutputFormat { Json, Csv, Tsv }

/// <summary>法人情報を JSON 配列または CSV / TSV で書き出す。</summary>
internal static class OutputWriters {
    /// <summary>CSV / TSV の列（API の XML 要素名と同じ名前・順序）。</summary>
    internal static readonly (string Header, Func<Corporation, string?> Get)[] CsvColumns =
    [
        ("sequenceNumber", c => c.SequenceNumber.ToString(CultureInfo.InvariantCulture)),
        ("corporateNumber", c => c.CorporateNumber),
        ("process", c => c.Process),
        ("correct", c => Flag(c.Correct)),
        ("updateDate", c => Date(c.UpdateDate)),
        ("changeDate", c => Date(c.ChangeDate)),
        ("name", c => c.Name),
        ("nameImageId", c => c.NameImageId),
        ("kind", c => c.Kind),
        ("prefectureName", c => c.PrefectureName),
        ("cityName", c => c.CityName),
        ("streetNumber", c => c.StreetNumber),
        ("addressImageId", c => c.AddressImageId),
        ("prefectureCode", c => c.PrefectureCode),
        ("cityCode", c => c.CityCode),
        ("postCode", c => c.PostCode),
        ("addressOutside", c => c.AddressOutside),
        ("addressOutsideImageId", c => c.AddressOutsideImageId),
        ("closeDate", c => Date(c.CloseDate)),
        ("closeCause", c => c.CloseCause),
        ("successorCorporateNumber", c => c.SuccessorCorporateNumber),
        ("changeCause", c => c.ChangeCause),
        ("assignmentDate", c => Date(c.AssignmentDate)),
        ("latest", c => Flag(c.Latest)),
        ("enName", c => c.EnName),
        ("enPrefectureName", c => c.EnPrefectureName),
        ("enCityName", c => c.EnCityName),
        ("enAddressOutside", c => c.EnAddressOutside),
        ("furigana", c => c.Furigana),
        ("hihyoji", c => Flag(c.Hihyoji)),
    ];

    internal static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // 日本語をエスケープせずに出力する
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static async Task WriteAsync(IAsyncEnumerable<Corporation> items, OutputFormat format, TextWriter writer, CancellationToken ct) {
        if (format == OutputFormat.Json) {
            await WriteJsonAsync(items, writer, ct);
        } else {
            await WriteDelimitedAsync(items, format == OutputFormat.Tsv ? '\t' : ',', writer, ct);
        }

        await writer.FlushAsync(ct);
    }

    private static async Task WriteJsonAsync(IAsyncEnumerable<Corporation> items, TextWriter writer, CancellationToken ct) {
        // 全件をメモリに溜めずに 1 件ずつ書く
        await writer.WriteAsync("[");
        var first = true;
        await foreach (var c in items.WithCancellation(ct)) {
            await writer.WriteAsync(first ? "\n" : ",\n");
            first = false;
            var json = JsonSerializer.Serialize(c, JsonOptions);
            await writer.WriteAsync(Indent(json));
        }
        await writer.WriteAsync(first ? "]\n" : "\n]\n");
    }

    internal static string Indent(string json)
        => "  " + json.Replace("\n", "\n  ", StringComparison.Ordinal);

    private static async Task WriteDelimitedAsync(IAsyncEnumerable<Corporation> items, char delimiter, TextWriter writer, CancellationToken ct) {
        await writer.WriteAsync(string.Join(delimiter, CsvColumns.Select(col => col.Header)) + "\r\n");
        var sb = new StringBuilder();
        await foreach (var c in items.WithCancellation(ct)) {
            sb.Clear();
            for (var i = 0; i < CsvColumns.Length; i++) {
                if (i > 0) {
                    sb.Append(delimiter);
                }

                AppendField(sb, CsvColumns[i].Get(c), delimiter);
            }
            sb.Append("\r\n");
            await writer.WriteAsync(sb.ToString());
        }
    }

    internal static void AppendField(StringBuilder sb, string? value, char delimiter) {
        if (string.IsNullOrEmpty(value)) {
            return;
        }

        if (value.AsSpan().IndexOfAny([delimiter, '"', '\r', '\n']) < 0) {
            sb.Append(value);
            return;
        }
        sb.Append('"').Append(value.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }

    private static string Flag(bool b) => b ? "1" : "0";

    internal static string? Date(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
