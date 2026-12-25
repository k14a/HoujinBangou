using System.Text;

namespace HoujinBangou;

/// <summary>ファイルの先頭のバイト列から中身の種類を推測する。読めなかったときのメッセージに使う。</summary>
internal static class FileContent {
    public const string Empty = "空のファイル";
    public const string Zip = "zip ファイル";
    public const string Office = "Excel などの Office ファイル";
    public const string Xml = "XML ファイル";
    public const string Json = "JSON ファイル";
    public const string Utf16 = "UTF-16 のテキスト";

    /// <summary>中身の種類を返す。CSV などのふつうのテキストか、分からなければ null。</summary>
    public static string? Describe(ReadOnlySpan<byte> head) {
        if (head.StartsWith("PK\x03\x04"u8) || head.StartsWith("PK\x05\x06"u8)) {
            return head.IndexOf("[Content_Types].xml"u8) >= 0 ? Office : Zip;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0])) {
            return Office;
        }

        if (head.StartsWith("%PDF-"u8)) {
            return "PDF ファイル";
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B])) {
            return "gzip ファイル";
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || head.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) {
            return Utf16;
        }

        if (head.Contains((byte)0)) {
            return "テキストではないファイル";
        }

        var text = SkipBom(head).TrimStart(" \t\r\n"u8);
        if (text.IsEmpty) {
            return Empty;
        }

        if (text[0] == '<') {
            var start = Encoding.ASCII.GetString(text[..Math.Min(text.Length, 1024)]);
            return start.Contains("<html", StringComparison.OrdinalIgnoreCase) || start.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase)
                ? "HTML（Web ページ）"
                : Xml;
        }

        return text[0] is (byte)'{' or (byte)'[' ? Json : null;
    }

    public static ReadOnlySpan<byte> SkipBom(ReadOnlySpan<byte> bytes)
        => bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes;

    /// <summary>先頭が一括ファイルの行か（30 列で、2 列目が法人番号）。</summary>
    public static bool IsBulkRow(IReadOnlyList<string?> fields)
        => fields.Count == CorporationFile.CsvColumnCount && CorporateNumber.IsThirteenDigits(fields[1]);
}
