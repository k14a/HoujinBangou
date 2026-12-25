using System.IO.Compression;
using System.Text;

namespace HoujinBangou.Tests;

public class CorporationFileTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-file-tests").FullName;

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    private static async Task<List<Corporation>> ToListAsync(IAsyncEnumerable<Corporation> source) {
        var list = new List<Corporation>();
        await foreach (var c in source) {
            list.Add(c);
        }

        return list;
    }

    private string MakeZip(string name, params (string Entry, string SourceFile)[] entries) {
        var path = Path.Combine(this._dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, source) in entries) {
            zip.CreateEntryFromFile(source, entry);
        }
        // 一括ファイルには PGP 署名が同梱される
        using (var w = new StreamWriter(zip.CreateEntry(entries[0].Entry + ".asc").Open())) {
            w.Write("-----BEGIN PGP SIGNATURE-----\n...\n-----END PGP SIGNATURE-----\n");
        }

        return path;
    }

    [Fact]
    public async Task Reads_utf8_csv_with_all_30_columns() {
        var list = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_utf8_head.csv")));

        Assert.Equal(7, list.Count);
        var first = list[0];
        Assert.Equal(1, first.SequenceNumber);
        Assert.Equal("1000012160013", first.CorporateNumber);
        Assert.Equal("01", first.Process);
        Assert.True(first.Correct);
        Assert.Equal(new DateOnly(2018, 4, 2), first.UpdateDate);
        Assert.Equal("さいたま第一検察審査会", first.Name);
        Assert.Null(first.NameImageId);
        Assert.Equal("101", first.Kind);
        Assert.Equal("11", first.PrefectureCode);
        Assert.Equal("107", first.CityCode);
        Assert.Equal("3300063", first.PostCode);
        Assert.Null(first.CloseDate);
        Assert.Equal(new DateOnly(2015, 10, 5), first.AssignmentDate);
        Assert.True(first.Latest);
        Assert.Equal("3-16-45, Takasago, Urawa ku, Saitama shi", first.EnCityName); // カンマを含む項目
        Assert.Equal("サイタマダイイチケンサツシンサカイ", first.Furigana);
        Assert.False(first.Hihyoji);

        Assert.Equal("有限会社𣳾山工業", list[^1].Name); // JIS 第一・第二水準外の文字
        Assert.Equal("00018158", list[^1].NameImageId);
        Assert.Contains("シティハイム谷沖Ⅱ", list[^2].StreetNumber);
    }

    [Fact]
    public async Task Detects_shift_jis_csv_and_reports_it() {
        var resolved = new List<(string, bool)>();
        var options = new CorporationFileOptions { CsvEncodingResolved = (f, sjis) => resolved.Add((f, sjis)) };

        var list = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_sjis_head.csv"), options));

        Assert.Equal([("saitama_all_sjis_head.csv", true)], resolved);
        Assert.Equal("さいたま第一検察審査会", list[0].Name);
        Assert.Equal("サイタマダイイチケンサツシンサカイ", list[0].Furigana); // CRLF の CR が残らない
        Assert.False(list[0].Hihyoji);
        Assert.Equal("有限会社泰山工業", list[^1].Name);
    }

    [Fact]
    public async Task Detects_utf8_csv() {
        var resolved = new List<bool>();
        var options = new CorporationFileOptions { CsvEncodingResolved = (_, sjis) => resolved.Add(sjis) };
        await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_utf8_head.csv"), options));
        Assert.Equal([false], resolved);
    }

    [Fact]
    public async Task Utf8_detection_survives_multibyte_char_cut_at_detection_boundary() {
        // 判定に使う先頭 64KB の境界で 4 バイト文字が切れても UTF-8 と判定する
        var line = File.ReadAllLines(TestData.Path("bulk/saitama_all_utf8_head.csv"), Encoding.UTF8)[^1];
        var sb = new StringBuilder();
        while (Encoding.UTF8.GetByteCount(sb.ToString()) < 200_000) {
            sb.Append(line).Append('\n');
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        for (var offset = 0; offset < 4; offset++) {
            var padded = new byte[offset].Select(_ => (byte)'\n').Concat(bytes).ToArray();
            var list = await ToListAsync(CorporationFile.ReadCsvAsync(new MemoryStream(padded)));
            Assert.All(list, c => Assert.Equal("有限会社𣳾山工業", c.Name));
        }
    }

    [Fact]
    public void LooksLikeUtf8_rejects_shift_jis_bytes() {
        var sjis = File.ReadAllBytes(TestData.Path("bulk/saitama_all_sjis_head.csv"));
        Assert.False(CorporationFile.LooksLikeUtf8(sjis, endOfStream: true));
        Assert.True(CorporationFile.LooksLikeUtf8("株式会社"u8, endOfStream: true));
        Assert.True(CorporationFile.LooksLikeUtf8("株式会社"u8[..^1], endOfStream: false));
        Assert.False(CorporationFile.LooksLikeUtf8("株式会社"u8[..^1], endOfStream: true));
    }

    [Fact]
    public async Task Reads_xml_without_header_elements() {
        var list = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_xml_head.xml")));

        Assert.Equal([1, 2], list.Select(c => c.SequenceNumber));
        Assert.Equal("さいたま第一検察審査会", list[0].Name);
        Assert.Null(list[0].NameImageId);
        Assert.True(list[0].Latest);
    }

    [Fact]
    public async Task Xml_and_csv_give_same_records() {
        var csv = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_utf8_head.csv")));
        var xml = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/saitama_all_xml_head.xml")));
        Assert.Equal(csv.Take(2), xml);
    }

    [Fact]
    public async Task Reads_api_response_xml_skipping_header_elements() {
        var list = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("num_two.xml")));
        Assert.Equal(2, list.Count);
        Assert.Equal("7000012050002", list[0].CorporateNumber);
    }

    [Fact]
    public async Task Reads_zip_skipping_signature_and_in_entry_name_order() {
        // _02 には sequenceNumber を 3〜4 に書き換えた XML を入れ、_02 を先に格納する
        var xml01 = TestData.Path("bulk/saitama_all_xml_head.xml");
        var xml02 = Path.Combine(this._dir, "part2.xml");
        File.WriteAllText(xml02, File.ReadAllText(xml01)
            .Replace("<sequenceNumber>2<", "<sequenceNumber>4<")
            .Replace("<sequenceNumber>1<", "<sequenceNumber>3<"));
        var zip = this.MakeZip("11_saitama_all_20261130.zip",
            ("11_saitama_all_20261130_02.xml", xml02), ("11_saitama_all_20261130_01.xml", xml01));

        var list = await ToListAsync(CorporationFile.ReadAsync(zip));

        Assert.Equal([1, 2, 3, 4], list.Select(c => c.SequenceNumber));
    }

    [Fact]
    public async Task Reads_diff_file_with_history_rows() {
        // 差分ファイル diff_20261208 の抜粋。2130001071100 は訂正があったため履歴 5 行がまとめて入る
        var csv = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/diff_utf8_excerpt.csv")));
        var xml = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/diff_xml_excerpt.xml")));
        var sjis = await ToListAsync(CorporationFile.ReadAsync(TestData.Path("bulk/diff_sjis_excerpt.csv")));

        Assert.Equal(8, csv.Count);
        Assert.Equal(csv, xml);
        Assert.Equal(csv.Select(c => c.CorporateNumber), sjis.Select(c => c.CorporateNumber));
        Assert.All(csv, c => Assert.Equal(new DateOnly(2026, 12, 8), c.UpdateDate));

        var history = csv.Where(c => c.CorporateNumber == "2130001071100").ToList();
        Assert.Equal([380, 381, 382, 383, 384], history.Select(c => c.SequenceNumber));
        Assert.Equal([false, false, false, false, true], history.Select(c => c.Latest));
        Assert.Equal(history.Select(c => c.ChangeDate).Order(), history.Select(c => c.ChangeDate));
        Assert.Equal([true, true, true, true, false], history.Select(c => c.Correct));
    }

    [Fact]
    public async Task Reads_csv_inside_zip() {
        var zip = this.MakeZip("11_saitama_all_20261130.zip", ("11_saitama_all_20261130.csv", TestData.Path("bulk/saitama_all_sjis_head.csv")));
        var list = await ToListAsync(CorporationFile.ReadAsync(zip));
        Assert.Equal(6, list.Count);
        Assert.Equal("有限会社泰山工業", list[^1].Name);
    }

    [Fact]
    public async Task Zip_without_data_files_is_an_error() {
        var path = Path.Combine(this._dir, "empty.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
            zip.CreateEntry("readme.txt");
        }

        await Assert.ThrowsAsync<CorporationFileFormatException>(() => ToListAsync(CorporationFile.ReadAsync(path)));
    }

    [Fact]
    public async Task Wrong_column_count_reports_line_number() {
        var csv = "1,1000012160013,01\n";
        var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(
            () => ToListAsync(CorporationFile.ReadCsvAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)), CsvFileEncoding.Utf8)));
        Assert.Contains("1 行目", ex.Message);
        Assert.Contains("3", ex.Message);
    }

    [Fact]
    public async Task Csv_quoted_fields_with_escaped_quotes_and_newlines() {
        var fields = Enumerable.Repeat("", CorporationFile.CsvColumnCount).ToArray();
        fields[0] = "9";
        fields[1] = "1234567890123";
        fields[2] = "01";
        fields[6] = "\"\"\"架空\"\"商事, 株式会社\"";
        fields[21] = "\"一行目\n二行目\"";
        var csv = string.Join(",", fields) + "\r\n";

        var list = await ToListAsync(CorporationFile.ReadCsvAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv))));

        var c = Assert.Single(list);
        Assert.Equal("\"架空\"商事, 株式会社", c.Name);
        Assert.Equal("一行目\n二行目", c.ChangeCause);
        Assert.False(c.Hihyoji);
    }

    [Fact]
    public async Task Unsupported_extension_is_an_error() {
        var path = Path.Combine(this._dir, "data.txt");
        File.WriteAllText(path, "");
        await Assert.ThrowsAsync<CorporationFileFormatException>(() => ToListAsync(CorporationFile.ReadAsync(path)));
    }

    [Theory]
    [InlineData("101", CorporationCategory.NationalOrgan)]
    [InlineData("201", CorporationCategory.LocalGovernment)]
    [InlineData("305", CorporationCategory.RegisteredCorporation)]
    [InlineData("499", CorporationCategory.Other)]
    public void GetCategory_maps_kind_codes(string kind, CorporationCategory expected)
        => Assert.Equal(expected, CodeTables.GetCategory(kind));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("999")]
    [InlineData("30")]
    public void GetCategory_returns_null_for_unknown(string? kind) => Assert.Null(CodeTables.GetCategory(kind));

    private string Write(string name, byte[] bytes) {
        var path = Path.Combine(this._dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] BulkCsv => File.ReadAllBytes(TestData.Path("bulk/saitama_all_utf8_head.csv"));

    public static TheoryData<string, string, string> NotBulkFiles => new() {
        { "a.csv", "法人番号,取引先名\n7000012050002,架空商事\n", "法人番号の一覧ファイル" },
        { "a.csv", "7000012050002\n", "法人番号の一覧ファイル" },
        { "a.csv", "sequenceNumber,corporateNumber\n1,7000012050002\n", "houjin が出力した CSV" },
        { "a.csv", "日付,金額\n2026-12-01,100\n", "1 行目の列数が 2" },
        { "a.csv", "<corporations/>", "XML ファイル" },
        { "a.csv", "PK\u0003\u0004....", "zip ファイル" },
        { "a.csv", "PK\u0003\u0004....[Content_Types].xml", "Office" },
        { "a.csv", "%PDF-1.7\n", "PDF" },
        { "a.xml", "<!DOCTYPE html><html></html>", "HTML" },
        { "a.xml", "<rss/>", "ルート要素が corporations ではありません" },
        { "a.xml", "日付,金額\n", "XML ではありません" },
        { "a.xml", "<corporations><corporation><name>架空</name></corporation></corporations>", "corporateNumber" },
        { "a.zip", "<html>404</html>", "HTML" },
    };

    [Theory]
    [MemberData(nameof(NotBulkFiles))]
    public async Task Other_kinds_of_files_are_reported(string name, string text, string message) {
        var path = this.Write(name, Encoding.UTF8.GetBytes(text));
        var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(() => CorporationFile.CheckFormatAsync(path));
        Assert.Equal(CorporationFileError.NotBulkFile, ex.Error);
        Assert.Contains(message, ex.Message);
        Assert.Contains(name, ex.Message);
    }

    [Theory]
    [InlineData("a.csv")]
    [InlineData("a.xml")]
    [InlineData("a.zip")]
    public async Task Empty_file_is_an_error(string name) {
        var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(() => CorporationFile.CheckFormatAsync(this.Write(name, [])));
        Assert.Equal(CorporationFileError.Corrupted, ex.Error);
        Assert.Contains("空のファイル", ex.Message);
    }

    [Fact]
    public async Task Truncated_files_are_reported_as_corrupted() {
        var csv = BulkCsv;
        var xml = File.ReadAllBytes(TestData.Path("bulk/saitama_all_xml_head.xml"));
        var zip = File.ReadAllBytes(TestData.Path("bulk/signed/diff_20261208.zip"));
        string[] paths = [
            this.Write("row.csv", csv[..^60]),
            this.Write("quote.csv", csv[..csv.AsSpan().LastIndexOf((byte)'"')]),
            this.Write("cut.xml", xml[..^200]),
            this.Write("cut.zip", zip[..90_000]),
        ];
        foreach (var path in paths) {
            var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(() => ToListAsync(CorporationFile.ReadAsync(path)));
            Assert.Equal(CorporationFileError.Corrupted, ex.Error);
        }
    }

    [Fact]
    public async Task Invalid_bytes_are_an_error_instead_of_being_replaced() {
        byte[] bad = [.. BulkCsv, .. BulkCsv];
        bad[bad.AsSpan().LastIndexOf("有限会社"u8)] = 0xFF;
        // 先頭 64KB の判定では Shift_JIS とみなされるので、文字コードを指定して読む
        var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(
            () => ToListAsync(CorporationFile.ReadCsvAsync(new MemoryStream(bad), CsvFileEncoding.Utf8)));
        Assert.Contains("UTF-8 として読めない文字", ex.Message);
    }

    [Fact]
    public async Task Utf8_csv_with_bom_is_read() {
        byte[] csv = [0xEF, 0xBB, 0xBF, .. BulkCsv];
        Assert.Equal(7, (await ToListAsync(CorporationFile.ReadCsvAsync(new MemoryStream(csv)))).Count);
    }

    [Fact]
    public async Task Zip_made_by_macos_is_read() {
        var path = Path.Combine(this._dir, "mac.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
            using (var w = zip.CreateEntry("__MACOSX/._a.csv").Open()) {
                w.Write([0, 5, 22, 7]);
            }

            zip.CreateEntryFromFile(TestData.Path("bulk/saitama_all_utf8_head.csv"), "a.csv");
        }

        Assert.Equal(7, (await ToListAsync(CorporationFile.ReadAsync(path))).Count);
        Assert.Equal("a.csv", Assert.Single(await BulkFileSignature.VerifyFileAsync(path)).Name);
    }

    [Fact]
    public async Task Zip_containing_zip_is_an_error() {
        var path = Path.Combine(this._dir, "outer.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
            zip.CreateEntryFromFile(TestData.Path("bulk/signed/diff_20261208.zip"), "diff_20261208.zip");
        }

        var ex = await Assert.ThrowsAsync<CorporationFileFormatException>(() => CorporationFile.CheckFormatAsync(path));
        Assert.Contains("展開して", ex.Message);
    }
}
