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

    private const string StreamName = "(stream)";

    private static Encoding StrictShiftJis
        => Encoding.GetEncoding(ShiftJis.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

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
    /// <exception cref="CorporationFileFormatException">一括ファイルではない、または壊れている。</exception>
    public static IAsyncEnumerable<Corporation> ReadAsync(
        string path, CorporationFileOptions? options = null, CancellationToken cancellationToken = default)
        => ReadCoreAsync(path, options ?? new CorporationFileOptions(), firstOnly: false, cancellationToken);

    /// <summary>
    /// 一括ファイルとして読める形式かを調べ、違えば例外を投げる。
    /// 中の CSV・XML ごとに最初の 1 件だけを読むので、大きなファイルでもすぐに終わる（途中の壊れは <see cref="ReadAsync"/> で読むときに分かる）。
    /// </summary>
    /// <exception cref="CorporationFileFormatException">一括ファイルではない、または壊れている。</exception>
    public static async Task CheckFormatAsync(
        string path, CorporationFileOptions? options = null, CancellationToken cancellationToken = default) {
        options = (options ?? new CorporationFileOptions()) with { CsvEncodingResolved = null };
        await foreach (var _ in ReadCoreAsync(path, options, firstOnly: true, cancellationToken).ConfigureAwait(false)) {
        }
    }

    /// <summary>CSV（ヘッダー行なし・30 列）をストリームから読む。</summary>
    public static IAsyncEnumerable<Corporation> ReadCsvAsync(
        Stream stream, CsvFileEncoding encoding = CsvFileEncoding.Auto, CancellationToken cancellationToken = default)
        => ReadCsvCoreAsync(stream, StreamName, StreamName, encoding, null, cancellationToken);

    /// <summary>XML（ルート corporations の直下に corporation が並ぶ形式）をストリームから 1 件ずつ読む。</summary>
    public static IAsyncEnumerable<Corporation> ReadXmlAsync(Stream stream, CancellationToken cancellationToken = default)
        => ReadXmlCoreAsync(stream, StreamName, cancellationToken);

    private static async IAsyncEnumerable<Corporation> ReadCoreAsync(
        string path, CorporationFileOptions options, bool firstOnly, [EnumeratorCancellation] CancellationToken ct) {
        var fileName = Path.GetFileName(path);
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
            using var zip = OpenZip(path);
            foreach (var entry in GetDataEntries(zip, path)) {
                var label = $"{fileName} の中の {entry.FullName}";
                await using var s = OpenEntry(entry, label);
                await foreach (var c in ReadStreamAsync(s, entry.FullName, label, options, ct).ConfigureAwait(false)) {
                    yield return c;
                    if (firstOnly) {
                        break;
                    }
                }
            }
        } else if (GetKind(path) is not null) {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
            await foreach (var c in ReadStreamAsync(fs, fileName, fileName, options, ct).ConfigureAwait(false)) {
                yield return c;
                if (firstOnly) {
                    break;
                }
            }
        } else {
            throw NotBulkFile($"対応していないファイルです（.zip / .csv / .xml を指定してください）: {path}");
        }
    }

    /// <summary>一括ファイルの形式を、先頭だけを読んで調べる（同じ名前で 3 つの形式があり、名前では分からない）。</summary>
    internal static BulkFileFormat DetectFormat(string path) {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
            return Detect(Path.GetFileName(path), ReadHead(path));
        }

        using var zip = OpenZip(path);
        var entry = GetDataEntries(zip, path)[0];
        if (GetKind(entry.FullName) == FileKind.Xml) {
            return BulkFileFormat.XmlUnicode;
        }

        using var s = OpenEntry(entry, $"{Path.GetFileName(path)} の中の {entry.FullName}");
        var head = new byte[DetectBytes];
        try {
            return Detect(entry.FullName, head[..s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)]);
        } catch (InvalidDataException ex) {
            throw Corrupted($"{Path.GetFileName(path)} の中の {entry.FullName} を読めません。", ex);
        }

        static BulkFileFormat Detect(string name, byte[] head)
            => GetKind(name) == FileKind.Xml ? BulkFileFormat.XmlUnicode
                : LooksLikeUtf8(head, head.Length < DetectBytes) ? BulkFileFormat.CsvUnicode
                : BulkFileFormat.CsvShiftJis;
    }

    /// <summary>中身の種類を推測するために、ファイルの先頭を読む。</summary>
    internal static byte[] ReadHead(string path) {
        var head = new byte[DetectBytes];
        using var fs = File.OpenRead(path);
        return head[..fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
    }

    private static ZipArchive OpenZip(string path) {
        try {
            var zip = ZipFile.OpenRead(path);
            try {
                _ = zip.Entries; // 一覧が壊れていれば、ここで分かる
                return zip;
            } catch {
                zip.Dispose();
                throw;
            }
        } catch (InvalidDataException ex) {
            var content = FileContent.Describe(ReadHead(path));
            throw content switch {
                FileContent.Empty => Corrupted($"{Path.GetFileName(path)} は空のファイルです。", ex),
                FileContent.Zip or FileContent.Office => Corrupted($"{Path.GetFileName(path)} は zip として読めません（途中で切れています）。", ex),
                null => NotBulkFile($"{Path.GetFileName(path)} は zip ではありません。", ex),
                _ => NotBulkFile($"{Path.GetFileName(path)} は zip ではありません。中身は「{content}」のようです。", ex),
            };
        }
    }

    private static List<ZipArchiveEntry> GetDataEntries(ZipArchive zip, string path) {
        var name = Path.GetFileName(path);
        if (zip.GetEntry("[Content_Types].xml") is not null) {
            throw NotBulkFile($"{name} の中身は「{FileContent.Office}」のようです。");
        }

        var entries = zip.Entries
            .Where(e => IsDataEntry(e.FullName))
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .ToList();
        if (entries.Count > 0) {
            return entries;
        }

        throw zip.Entries.Any(e => Path.GetExtension(e.FullName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            ? NotBulkFile($"{name} の中に zip が入っています。展開して、中の zip を指定してください。")
            : NotBulkFile($"zip の中に CSV / XML ファイルがありません: {path}");
    }

    private static Stream OpenEntry(ZipArchiveEntry entry, string label) {
        try {
            return entry.Open();
        } catch (InvalidDataException ex) {
            throw BrokenEntry(label, ex);
        }
    }

    private static async IAsyncEnumerable<Corporation> ReadXmlCoreAsync(
        Stream stream, string label, [EnumeratorCancellation] CancellationToken ct) {
        var head = new byte[DetectBytes];
        int headLength;
        try {
            headLength = await ReadAtLeastAsync(stream, head, ct).ConfigureAwait(false);
        } catch (InvalidDataException ex) {
            throw BrokenEntry(label, ex);
        }

        using var reader = XmlReader.Create(new PrefixedStream(head, headLength, stream), XmlSettings);
        var first = true;
        while (true) {
            ct.ThrowIfCancellationRequested();
            Corporation? c;
            try {
                c = await ReadNextCorporationAsync(reader, isRoot: first, label, ct).ConfigureAwait(false);
            } catch (XmlException ex) {
                throw XmlError(ex, label, first ? FileContent.Describe(head.AsSpan(0, headLength)) : FileContent.Xml);
            } catch (InvalidDataException ex) {
                throw BrokenEntry(label, ex);
            }

            if (c is null) {
                yield break;
            }

            yield return c;
            first = false;
        }
    }

    /// <summary>XML として読めなかったときの例外。<paramref name="content"/> は <see cref="FileContent.Describe"/> の結果。</summary>
    internal static CorporationFileFormatException XmlError(XmlException ex, string label, string? content) => content switch {
        FileContent.Xml => Corrupted($"{label} の {ex.LineNumber} 行目付近を XML として読めません。", ex),
        FileContent.Empty => Corrupted($"{label} は空のファイルです。", ex),
        null => NotBulkFile($"{label} は XML ではありません。", ex),
        _ => NotBulkFile($"{label} は XML ではありません。中身は「{content}」のようです。", ex),
    };

    /// <summary>次の corporation 要素を読む。終わりなら null。</summary>
    private static async Task<Corporation?> ReadNextCorporationAsync(XmlReader reader, bool isRoot, string label, CancellationToken ct) {
        if (isRoot) {
            await reader.MoveToContentAsync().ConfigureAwait(false);
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "corporations") {
                throw NotBulkFile($"{label} のルート要素が corporations ではありません: {reader.LocalName}");
            }

            if (reader.IsEmptyElement) {
                return null;
            }

            await reader.ReadAsync().ConfigureAwait(false);
        }

        while (!reader.EOF) {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "corporation") {
                var element = (XElement)await XNode.ReadFromAsync(reader, ct).ConfigureAwait(false);
                Corporation c;
                try {
                    c = CorporationXmlParser.ParseCorporation(element);
                } catch (FormatException ex) {
                    throw new CorporationFileFormatException($"{label} の {ex.Message}", isRoot ? CorporationFileError.NotBulkFile : CorporationFileError.Corrupted, ex);
                }

                return CorporateNumber.IsThirteenDigits(c.CorporateNumber)
                    ? c
                    : throw new CorporationFileFormatException(
                        $"{label} の corporateNumber が 13 桁の法人番号ではありません: {c.CorporateNumber}",
                        isRoot ? CorporationFileError.NotBulkFile : CorporationFileError.Corrupted);
            }

            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "corporations") {
                return null;
            }

            if (reader.NodeType == XmlNodeType.Element) {
                await reader.SkipAsync().ConfigureAwait(false); // Web-API 応答のヘッダー要素（lastUpdateDate など）
            } else {
                await reader.ReadAsync().ConfigureAwait(false);
            }
        }

        return null;
    }

    private static CorporationFileFormatException NotBulkFile(string message, Exception? inner = null)
        => new(message, CorporationFileError.NotBulkFile, inner);

    private static CorporationFileFormatException Corrupted(string message, Exception? inner = null)
        => new(message, CorporationFileError.Corrupted, inner);

    private static CorporationFileFormatException BrokenEntry(string label, Exception inner)
        => Corrupted($"{label} を取り出せません（zip が壊れているか、対応していない圧縮方式です）。", inner);

    private enum FileKind { Csv, Xml }

    private static FileKind? GetKind(string name) => Path.GetExtension(name).ToLowerInvariant() switch {
        ".csv" => FileKind.Csv,
        ".xml" => FileKind.Xml,
        _ => null,
    };

    /// <summary>zip の中のデータファイルか。macOS が zip に入れる付属ファイル（__MACOSX/、._ で始まる名前）は除く。</summary>
    internal static bool IsDataEntry(string name)
        => GetKind(name) is not null
            && !name.StartsWith("__MACOSX/", StringComparison.Ordinal)
            && !Path.GetFileName(name).StartsWith("._", StringComparison.Ordinal);

    private static IAsyncEnumerable<Corporation> ReadStreamAsync(
        Stream stream, string name, string label, CorporationFileOptions options, CancellationToken ct)
        => GetKind(name) == FileKind.Csv
            ? ReadCsvCoreAsync(stream, name, label, options.CsvEncoding, options.CsvEncodingResolved, ct)
            : ReadXmlCoreAsync(stream, label, ct);

    private static async IAsyncEnumerable<Corporation> ReadCsvCoreAsync(
        Stream stream, string name, string label, CsvFileEncoding encoding, Action<string, bool>? resolved,
        [EnumeratorCancellation] CancellationToken ct) {
        // 判定のために先頭を読んだ分も含めて読み直せるよう、読んだバイトを前に付け直す
        var head = new byte[DetectBytes];
        int headLength;
        try {
            headLength = await ReadAtLeastAsync(stream, head, ct).ConfigureAwait(false);
        } catch (InvalidDataException ex) {
            throw BrokenEntry(label, ex);
        }

        var isShiftJis = encoding switch {
            CsvFileEncoding.Utf8 => false,
            CsvFileEncoding.ShiftJis => true,
            _ => !LooksLikeUtf8(head.AsSpan(0, headLength), endOfStream: headLength < head.Length),
        };

        // 文字コードに合わないバイトは、置き換えずにエラーにする（StreamReader に BOM を見せると置き換える設定に変わるので、先に除く）
        var bom = isShiftJis ? 0 : headLength - FileContent.SkipBom(head.AsSpan(0, headLength)).Length;
        using var reader = new StreamReader(
            new PrefixedStream(head, headLength, stream, bom), isShiftJis ? StrictShiftJis : StrictUtf8,
            detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 16);
        var parser = new CsvLineParser(reader);
        var fields = new List<string?>(CsvColumnCount);
        var first = true;
        while (true) {
            ct.ThrowIfCancellationRequested();
            string? problem = null;
            Exception? inner = null;
            var error = first ? CorporationFileError.NotBulkFile : CorporationFileError.Corrupted;
            try {
                if (!await parser.ReadRecordAsync(fields).ConfigureAwait(false)) {
                    break;
                }
            } catch (FormatException ex) {
                problem = $"{label} の {parser.RecordLine} 行目を CSV として読めません（{ex.Message}）。";
                inner = ex;
            } catch (DecoderFallbackException ex) {
                problem = $"{label} に {(isShiftJis ? "Shift_JIS" : "UTF-8")} として読めない文字があります{(encoding == CsvFileEncoding.Auto ? "" : "（文字コードの指定が違う可能性があります）")}。";
                error = CorporationFileError.Corrupted;
                inner = ex;
            } catch (InvalidDataException ex) {
                throw BrokenEntry(label, ex);
            }

            if (problem is null) {
                if (fields.Count == 1 && string.IsNullOrEmpty(fields[0])) {
                    continue; // 空行
                }

                problem = fields.Count == CsvColumnCount
                    ? null
                    : $"{label} の {parser.LineNumber} 行目の列数が {fields.Count} です（{CsvColumnCount} 列のはず）。";
            }

            Corporation? c = null;
            if (problem is null) {
                try {
                    c = FromFields(fields, label, parser.LineNumber);
                } catch (FormatException ex) {
                    problem = ex.Message;
                }
            }

            if (c is null) {
                // 最初の行から読めないときは、別のファイルを指定したとみて、中身が何かを伝える
                if (first) {
                    if (FileContent.Describe(head.AsSpan(0, headLength)) is { } content) {
                        throw NotBulkFile($"{label} は CSV ではありません。中身は「{content}」のようです。", inner);
                    }

                    if (inner is null && DescribeCsv(fields) is { } csv) {
                        throw NotBulkFile($"{label} は国税庁の一括ファイルではありません。{csv}のようです。");
                    }
                }

                throw new CorporationFileFormatException(problem!, error, inner);
            }

            if (first) {
                resolved?.Invoke(name, isShiftJis);
                first = false;
            }

            yield return c;
        }

        if (first) {
            throw Corrupted($"{label} は空のファイルです。");
        }
    }

    /// <summary>一括ファイルではない CSV の最初の行から、よくある取り違えを見つける。</summary>
    private static string? DescribeCsv(List<string?> fields) {
        if (fields[0] == "sequenceNumber") {
            return "houjin が出力した CSV";
        }

        return fields.Any(f => f?.Trim() is "法人番号" or "corporateNumber")
            || (fields.Count == 1 && CorporateNumber.IsThirteenDigits(fields[0]?.Trim()))
            ? "法人番号の一覧ファイル"
            : null;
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

        if (!CorporateNumber.IsThirteenDigits(f[1])) {
            throw new FormatException($"{name} の {line} 行目 2 列目が 13 桁の法人番号ではありません: {f[1]}");
        }

        return new Corporation {
            SequenceNumber = I(0),
            CorporateNumber = f[1]!,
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

    /// <summary>先に読んだバイト列のあとに、元のストリームの続きを返すストリーム。</summary>
    private sealed class PrefixedStream(byte[] prefix, int prefixLength, Stream inner, int start = 0) : Stream {
        private int _pos = start;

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
