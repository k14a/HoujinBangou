using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace HoujinBangou;

/// <summary>CSV の文字コードの指定方法。</summary>
public enum CsvFileEncoding {
    /// <summary>先頭を読んで UTF-8 か Shift_JIS かを判定する（既定）。</summary>
    Auto,
    /// <summary>UTF-8（Unicode 版。BOM の有無は問わない）。</summary>
    Utf8,
    /// <summary>Shift_JIS（JIS 第一・第二水準版）。</summary>
    ShiftJis,
}

/// <summary><see cref="CorporationFile"/> の読み込みオプション。</summary>
public sealed record CorporationFileOptions {
    /// <summary>CSV の文字コード（既定: 自動判定）。XML は XML 宣言に従う。</summary>
    public CsvFileEncoding CsvEncoding { get; init; } = CsvFileEncoding.Auto;

    /// <summary>
    /// CSV の文字コードが決まったときに呼ばれる（ファイル名, Shift_JIS なら true）。
    /// Shift_JIS 版は JIS 第一・第二水準にない文字が置き換えられているため、警告を出す用途を想定。
    /// </summary>
    public Action<string, bool>? CsvEncodingResolved { get; init; }
}

/// <summary>
/// 国税庁 法人番号公表サイトからダウンロードできる一括ファイル（全件データ・差分データ）を読む。
/// zip のまま、または展開済みの CSV / XML を 1 件ずつ <see cref="Corporation"/> として返す。
/// 項目と並びは Web-API Ver.4 と同じ（CSV はヘッダー行なしの 30 列、XML はヘッダー要素なし）。
/// </summary>
public static class CorporationFile {
    /// <summary>CSV 1 行の列数。</summary>
    public const int CsvColumnCount = 30;

    private const int DetectBytes = 64 * 1024;

    private static readonly XmlReaderSettings XmlSettings = new() {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreWhitespace = true,
        Async = true,
    };

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Shift_JIS（コードページ 932）。</summary>
    internal static Encoding ShiftJis {
        get {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }
    }

    /// <summary>
    /// ファイルを読む。拡張子で形式を判断する（.zip / .csv / .xml）。
    /// zip の中の CSV・XML はエントリ名の順に読み、署名ファイル（.asc）などは読み飛ばす。
    /// </summary>
    public static async IAsyncEnumerable<Corporation> ReadAsync(
        string path, CorporationFileOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        options ??= new CorporationFileOptions();
        var ext = Path.GetExtension(path).ToLowerInvariant();
        switch (ext) {
            case ".zip":
                using (var zip = ZipFile.OpenRead(path)) {
                    var entries = zip.Entries
                        .Where(e => GetKind(e.FullName) is not null)
                        .OrderBy(e => e.FullName, StringComparer.Ordinal)
                        .ToList();
                    if (entries.Count == 0) {
                        throw new FormatException($"zip の中に CSV / XML ファイルがありません: {path}");
                    }

                    foreach (var entry in entries) {
                        await using var s = entry.Open();
                        await foreach (var c in ReadStreamAsync(s, entry.FullName, GetKind(entry.FullName)!.Value, options, cancellationToken).ConfigureAwait(false)) {
                            yield return c;
                        }
                    }
                }
                break;
            case ".csv":
            case ".xml":
                await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true)) {
                    await foreach (var c in ReadStreamAsync(fs, Path.GetFileName(path), GetKind(path)!.Value, options, cancellationToken).ConfigureAwait(false)) {
                        yield return c;
                    }
                }
                break;
            default:
                throw new FormatException($"対応していないファイルです（.zip / .csv / .xml を指定してください）: {path}");
        }
    }

    /// <summary>CSV（ヘッダー行なし・30 列）をストリームから読む。</summary>
    public static async IAsyncEnumerable<Corporation> ReadCsvAsync(
        Stream stream, CsvFileEncoding encoding = CsvFileEncoding.Auto,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        await foreach (var c in ReadCsvCoreAsync(stream, "(stream)", encoding, null, cancellationToken).ConfigureAwait(false)) {
            yield return c;
        }
    }

    /// <summary>XML（ルート corporations の直下に corporation が並ぶ形式）をストリームから 1 件ずつ読む。</summary>
    public static async IAsyncEnumerable<Corporation> ReadXmlAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        using var reader = XmlReader.Create(stream, XmlSettings);
        await reader.MoveToContentAsync().ConfigureAwait(false);
        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "corporations") {
            throw new FormatException($"ルート要素が corporations ではありません: {reader.LocalName}");
        }

        if (reader.IsEmptyElement) {
            yield break;
        }

        await reader.ReadAsync().ConfigureAwait(false);

        while (!reader.EOF) {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "corporation") {
                var element = (XElement)await XNode.ReadFromAsync(reader, cancellationToken).ConfigureAwait(false);
                yield return CorporationXmlParser.ParseCorporation(element);
            } else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "corporations") {
                yield break;
            } else if (reader.NodeType == XmlNodeType.Element) {
                await reader.SkipAsync().ConfigureAwait(false); // Web-API 応答のヘッダー要素（lastUpdateDate など）
            } else {
                await reader.ReadAsync().ConfigureAwait(false);
            }
        }
    }

    private enum FileKind { Csv, Xml }

    private static FileKind? GetKind(string name) => Path.GetExtension(name).ToLowerInvariant() switch {
        ".csv" => FileKind.Csv,
        ".xml" => FileKind.Xml,
        _ => null,
    };

    private static IAsyncEnumerable<Corporation> ReadStreamAsync(
        Stream stream, string name, FileKind kind, CorporationFileOptions options, CancellationToken ct)
        => kind == FileKind.Csv
            ? ReadCsvCoreAsync(stream, name, options.CsvEncoding, options.CsvEncodingResolved, ct)
            : ReadXmlAsync(stream, ct);

    private static async IAsyncEnumerable<Corporation> ReadCsvCoreAsync(
        Stream stream, string name, CsvFileEncoding encoding, Action<string, bool>? resolved,
        [EnumeratorCancellation] CancellationToken ct) {
        // 判定のために先頭を読んだ分も含めて読み直せるよう、読んだバイトを前に付け直す
        var head = new byte[DetectBytes];
        var headLength = await ReadAtLeastAsync(stream, head, ct).ConfigureAwait(false);
        var isShiftJis = encoding switch {
            CsvFileEncoding.Utf8 => false,
            CsvFileEncoding.ShiftJis => true,
            _ => !LooksLikeUtf8(head.AsSpan(0, headLength), endOfStream: headLength < head.Length),
        };
        resolved?.Invoke(name, isShiftJis);

        var combined = new PrefixedStream(head, headLength, stream);
        using var reader = new StreamReader(combined, isShiftJis ? ShiftJis : new UTF8Encoding(false), detectEncodingFromByteOrderMarks: !isShiftJis, bufferSize: 1 << 16);
        var parser = new CsvLineParser(reader);
        var fields = new List<string?>(CsvColumnCount);
        while (await parser.ReadRecordAsync(fields).ConfigureAwait(false)) {
            ct.ThrowIfCancellationRequested();
            if (fields.Count == 1 && string.IsNullOrEmpty(fields[0])) {
                continue; // 空行
            }

            if (fields.Count != CsvColumnCount) {
                throw new FormatException($"{name} の {parser.LineNumber} 行目の列数が {fields.Count} です（{CsvColumnCount} 列のはず）。");
            }

            yield return FromFields(fields, name, parser.LineNumber);
        }
    }

    private static async Task<int> ReadAtLeastAsync(Stream stream, byte[] buffer, CancellationToken ct) {
        var total = 0;
        while (total < buffer.Length) {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (n == 0) {
                break;
            }

            total += n;
        }
        return total;
    }

    /// <summary>UTF-8 として正しく読めるか。途中で切れた末尾の 1 文字は判定から外す。</summary>
    internal static bool LooksLikeUtf8(ReadOnlySpan<byte> bytes, bool endOfStream) {
        if (!endOfStream) {
            // 末尾の不完全な UTF-8 文字（最大 3 バイト）を切り捨てる
            var cut = bytes.Length;
            for (var i = 1; i <= 3 && i <= bytes.Length; i++) {
                var b = bytes[^i];
                if ((b & 0xC0) == 0x80) {
                    continue;      // 継続バイト
                }

                if ((b & 0x80) != 0) {
                    cut = bytes.Length - i; // 先頭バイト: ここから後ろを捨てる
                }

                break;
            }
            bytes = bytes[..cut];
        }
        try {
            StrictUtf8.GetCharCount(bytes);
            return true;
        } catch (DecoderFallbackException) {
            return false;
        }
    }

    private static Corporation FromFields(List<string?> f, string name, long line) {
        string? S(int i) => string.IsNullOrEmpty(f[i]) ? null : f[i];
        bool Flag(int i) => f[i] == "1";
        DateOnly? D(int i) {
            var s = S(i);
            if (s is null) {
                return null;
            }

            return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d
                : throw new FormatException($"{name} の {line} 行目 {i + 1} 列目の日付形式が不正です: {s}");
        }
        int I(int i) {
            var s = S(i);
            if (s is null) {
                return 0;
            }

            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v)
                ? v
                : throw new FormatException($"{name} の {line} 行目 {i + 1} 列目が数値ではありません: {s}");
        }

        return new Corporation {
            SequenceNumber = I(0),
            CorporateNumber = f[1] ?? "",
            Process = f[2] ?? "",
            Correct = Flag(3),
            UpdateDate = D(4),
            ChangeDate = D(5),
            Name = S(6),
            NameImageId = S(7),
            Kind = S(8),
            PrefectureName = S(9),
            CityName = S(10),
            StreetNumber = S(11),
            AddressImageId = S(12),
            PrefectureCode = S(13),
            CityCode = S(14),
            PostCode = S(15),
            AddressOutside = S(16),
            AddressOutsideImageId = S(17),
            CloseDate = D(18),
            CloseCause = S(19),
            SuccessorCorporateNumber = S(20),
            ChangeCause = S(21),
            AssignmentDate = D(22),
            Latest = Flag(23),
            EnName = S(24),
            EnPrefectureName = S(25),
            EnCityName = S(26),
            EnAddressOutside = S(27),
            Furigana = S(28),
            Hihyoji = Flag(29),
        };
    }

    /// <summary>ダブルクォートで囲まれた項目（"" はエスケープ、改行を含んでもよい）に対応する CSV リーダー。</summary>
    private sealed class CsvLineParser(TextReader reader) {
        private readonly StringBuilder _field = new();

        public long LineNumber { get; private set; }

        public async Task<bool> ReadRecordAsync(List<string?> fields) {
            fields.Clear();
            var line = await reader.ReadLineAsync().ConfigureAwait(false);
            if (line is null) {
                return false;
            }

            this.LineNumber++;
            var startLine = this.LineNumber;

            var pos = 0;
            while (true) {
                this._field.Clear();
                if (pos < line.Length && line[pos] == '"') {
                    pos++;
                    while (true) {
                        var q = line.IndexOf('"', pos);
                        if (q < 0) {
                            // 項目の中の改行
                            this._field.Append(line, pos, line.Length - pos).Append('\n');
                            line = await reader.ReadLineAsync().ConfigureAwait(false)
                                ?? throw new FormatException($"{startLine} 行目のダブルクォートが閉じていません。");
                            this.LineNumber++;
                            pos = 0;
                            continue;
                        }
                        this._field.Append(line, pos, q - pos);
                        if (q + 1 < line.Length && line[q + 1] == '"') {
                            this._field.Append('"');
                            pos = q + 2;
                            continue;
                        }
                        pos = q + 1;
                        break;
                    }
                    fields.Add(this._field.ToString());
                    if (pos < line.Length && line[pos] != ',') {
                        throw new FormatException($"{this.LineNumber} 行目のダブルクォートの後ろに余分な文字があります。");
                    }
                } else {
                    var comma = line.IndexOf(',', pos);
                    var end = comma < 0 ? line.Length : comma;
                    fields.Add(line.Substring(pos, end - pos));
                    pos = end;
                }

                if (pos >= line.Length) {
                    return true;
                }

                pos++; // ','
                if (pos == line.Length) {
                    fields.Add("");
                    return true;
                }
            }
        }
    }

    /// <summary>先に読んだバイト列のあとに、元のストリームの続きを返すストリーム。</summary>
    private sealed class PrefixedStream(byte[] prefix, int prefixLength, Stream inner) : Stream {
        private int _pos;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer) {
            if (this._pos < prefixLength) {
                var n = Math.Min(buffer.Length, prefixLength - this._pos);
                prefix.AsSpan(this._pos, n).CopyTo(buffer);
                this._pos += n;
                return n;
            }
            return inner.Read(buffer);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            if (this._pos < prefixLength) {
                return ValueTask.FromResult(this.Read(buffer.Span));
            }

            return inner.ReadAsync(buffer, cancellationToken);
        }
    }
}
