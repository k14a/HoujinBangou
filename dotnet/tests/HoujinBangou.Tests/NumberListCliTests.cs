using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using HoujinBangou.Cli;

namespace HoujinBangou.Tests;

/// <summary>法人番号の一覧ファイル（--list）からの一括取得。</summary>
public sealed class NumberListCliTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-test-").FullName;

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    private string Write(string name, string text, Encoding? encoding = null) {
        var path = Path.Combine(this._dir, name);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    private static async Task<(int Exit, string Out, string Err)> Run(string[] args, FakeHandler? handler = null) {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await CliApp.RunAsync(
            args, stdout, stderr,
            _ => handler is null ? null : "TESTAPPID0001",
            handler is null ? null : o => new HoujinBangouClient(new HttpClient(handler), o));
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static List<string> Numbers(string json)
        => JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.GetProperty("corporateNumber").GetString()!).ToList();

    /// <summary>チェックデジットの合う法人番号を作る。</summary>
    private static string MakeNumber(int i) {
        var b = i.ToString("D12", CultureInfo.InvariantCulture);
        return CorporateNumber.ComputeCheckDigit(b).ToString(CultureInfo.InvariantCulture) + b;
    }

    private static string BulkCsv => TestData.Path("bulk/saitama_all_utf8_head.csv");

    [Theory]
    [InlineData("a.csv", "取引先,法人番号\r\n\"架空, 商事\",7000012050002\r\nサンプル,1180301018771\r\n")]
    [InlineData("a.csv", "7000012050002\n1180301018771\n")]
    [InlineData("a.csv", "corporateNumber\n7000012050002\n\n 1180301018771 \n")]
    [InlineData("a.tsv", "取引先\t法人番号\n架空, 商事\t7000012050002\nサンプル\t1180301018771\n")]
    [InlineData("a.json", """["7000012050002", 1180301018771]""")]
    [InlineData("a.json", """[{"name": "架空", "corporateNumber": "7000012050002"}, {"corporateNumber": 1180301018771}]""")]
    public async Task Num_reads_list_and_outputs_in_list_order(string name, string text) {
        var handler = new FakeHandler().RespondXml("num_two.xml");
        var (exit, output, err) = await Run(["num", "--list", this.Write(name, text)], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal("", err);
        Assert.Equal("7000012050002,1180301018771", QueryString.Parse(handler.Requests.Single())["number"]);
        Assert.Equal(["7000012050002", "1180301018771"], Numbers(output));
    }

    [Fact]
    public async Task Output_follows_list_order_not_response_order() {
        var handler = new FakeHandler().RespondXml("num_two.xml");
        var (_, output, _) = await Run(["num", "--list", this.Write("a.csv", "1180301018771\n7000012050002\n")], handler);
        Assert.Equal(["1180301018771", "7000012050002"], Numbers(output));
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("shift_jis")]
    public async Task List_encoding_is_detected(string encoding) {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var handler = new FakeHandler().RespondXml("num_two.xml");
        var path = this.Write("a.tsv", "名称\t番号\n架空商事\t7000012050002\nサンプル\t1180301018771\n", Encoding.GetEncoding(encoding));

        var (exit, _, err) = await Run(["num", "--list", path, "--column", "番号"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal("", err);
    }

    [Fact]
    public async Task Bad_values_duplicates_and_missing_numbers_are_reported() {
        var missing = MakeNumber(1);
        var path = this.Write("a.csv",
            $"名称,法人番号\na,7000012050002\nb,7.00001E+12\n\"c\nc\",8000012050002\nd,\ne,7000012050002\nf,{missing}\ng\n");
        var handler = new FakeHandler().RespondXml("api/num.xml");

        var (exit, output, err) = await Run(["num", "--list", path], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(["7000012050002"], Numbers(output));
        Assert.Equal($"7000012050002,{missing}", QueryString.Parse(handler.Requests.Single())["number"]);
        Assert.Equal(
            $"""
            注意: 法人番号として正しくない値が 2 件ありました（取得しません）。
              3 行目: 7.00001E+12（13 桁の半角数字ではありません）
              4 行目: 8000012050002（チェックデジットが一致しません）
            注意: 法人番号が空欄の行が 2 件ありました。
            注意: 重複した法人番号が 1 件ありました（1 回だけ取得します）。
            注意: 見つからない法人番号が 1 件ありました。
              8 行目: {missing}

            """.ReplaceLineEndings("\n"), err.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Json_values_that_are_not_numbers_are_reported() {
        var handler = new FakeHandler().RespondXml("api/num.xml");
        var path = this.Write("a.json", """[{"id": "7000012050002"}, {"id": null}, {"x": 1}, {"id": [1]}, true]""");

        var (exit, _, err) = await Run(["num", "--list", path, "--column", "id"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Contains("空欄の行が 2 件", err);
        Assert.Contains("4 件目: 文字列でも数値でもありません", err);
        Assert.Contains("5 件目: 文字列でも数値でもありません", err);
    }

    [Fact]
    public async Task Over_limit_suggests_bulk_file_without_calling_api() {
        var text = string.Join("\n", Enumerable.Range(1, CliApp.MaxNumbers + 1).Select(MakeNumber));
        var handler = new FakeHandler();

        var (exit, output, err) = await Run(["num", "--list", this.Write("a.csv", text)], handler);

        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Equal("", output);
        Assert.Empty(handler.Requests);
        Assert.Contains("1,001 件", err);
        Assert.Contains("1,000 件まで", err);
        Assert.Contains("zip", err);
        Assert.Contains("houjin file", err);
        Assert.DoesNotContain("変更履歴", err);

        (_, _, err) = await Run(["num", "--list", this.Write("a.csv", text), "--history"], handler);
        Assert.Contains("変更履歴", err);
    }

    [Fact]
    public async Task Limit_is_inclusive_and_counts_unique_numbers() {
        var numbers = Enumerable.Range(1, CliApp.MaxNumbers).Select(MakeNumber).ToList();
        var handler = new FakeHandler();
        for (var i = 0; i < CliApp.MaxNumbers / 10; i++) {
            handler.RespondXml("empty.xml");
        }

        var path = this.Write("a.csv", string.Join("\n", numbers.Append(numbers[0])));
        var (exit, _, err) = await Run(["num", "--list", path, "--interval", "0"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(CliApp.MaxNumbers / 10, handler.Requests.Count);
        Assert.Contains("見つからない法人番号が 1000 件", err);
    }

    [Fact]
    public async Task Error_in_later_request_keeps_existing_output_file() {
        var output = this.Write("out.csv", "前回の結果");
        var handler = new FakeHandler().RespondXml("num_two.xml").Respond(HttpStatusCode.Forbidden, []);
        var path = this.Write("a.csv", string.Join("\n", Enumerable.Range(1, 11).Select(MakeNumber)));

        var (exit, _, _) = await Run(["num", "--list", path, "--interval", "0", "-f", "csv", "-o", output], handler);

        Assert.Equal(CliApp.ExitError, exit);
        Assert.Equal("前回の結果", await File.ReadAllTextAsync(output));
    }

    [Fact]
    public async Task File_extracts_listed_numbers_without_app_id() {
        var missing = MakeNumber(1);
        var path = this.Write("a.csv", $"1000020112071\n{missing}\n1000013050031\n");

        var (exit, output, err) = await Run(["file", BulkCsv, "--list", path]);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(["1000013050031", "1000020112071"], Numbers(output)); // 一括ファイルの順
        Assert.Contains($"2 行目: {missing}", err);
        Assert.Contains("見つからない法人番号が 1 件", err);
    }

    [Fact]
    public async Task File_has_no_limit_and_filtered_rows_are_not_missing() {
        var many = Enumerable.Range(1, CliApp.MaxNumbers + 1).Select(MakeNumber);
        var path = this.Write("a.csv", string.Join("\n", many.Append("1000020112071").Append("1000013050031")));

        var (exit, output, err) = await Run(["file", BulkCsv, "--list", path, "--kind", "02"]);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(["1000020112071"], Numbers(output));
        Assert.Contains("見つからない法人番号が 1001 件", err);
    }

    [Fact]
    public async Task Output_of_houjin_can_be_used_as_list() {
        foreach (var format in new[] { "csv", "tsv", "json" }) {
            var path = Path.Combine(this._dir, "list." + format);
            var (exit, _, _) = await Run(["file", BulkCsv, "--kind", "02", "-f", format, "-o", path, "--bom"]);
            Assert.Equal(CliApp.ExitOk, exit);

            var (_, output, err) = await Run(["file", BulkCsv, "--list", path]);
            Assert.Equal(["1000020110001", "1000020112071"], Numbers(output));
            Assert.Equal("", err);
        }
    }

    [Fact]
    public async Task Tsv_output_quotes_only_when_needed() {
        var (exit, output, _) = await Run(["convert", TestData.Path("num_two.xml"), "-f", "tsv"]);

        Assert.Equal(CliApp.ExitOk, exit);
        var lines = output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("sequenceNumber\tcorporateNumber\tprocess\t", lines[0]);
        Assert.Contains("\t１－１, ２\t", lines[2]);
        Assert.Contains("\"\"\"合併\"\"により解散\"", lines[2]);
        Assert.All(lines, l => Assert.Equal(30, l.Split('\t').Length));
    }

    [Theory]
    [InlineData("a.csv", "名称,番号\na,7000012050002\n", null, CliApp.ExitUsage, "--column で列名を指定")]
    [InlineData("a.csv", "名称,番号\na,7000012050002\n", "法人", CliApp.ExitUsage, "列「法人」がありません")]
    [InlineData("a.json", """[{"no": "7000012050002"}]""", null, CliApp.ExitUsage, "ある列: no")]
    [InlineData("a.json", "[", null, CliApp.ExitError, "JSON として読めません")]
    [InlineData("a.json", "{}", null, CliApp.ExitError, "配列")]
    [InlineData("a.csv", "", null, CliApp.ExitUsage, "一覧ファイルが空です")]
    [InlineData("a.txt", "7000012050002", null, CliApp.ExitUsage, ".csv / .tsv / .json")]
    public async Task Unreadable_list_is_an_error(string name, string text, string? column, int expected, string message) {
        string[] args = ["num", "--list", this.Write(name, text)];
        var (exit, output, err) = await Run(column is null ? args : [.. args, "--column", column], new FakeHandler());

        Assert.Equal(expected, exit);
        Assert.Equal("", output);
        Assert.Contains(message, err);
    }

    [Fact]
    public async Task Conflicting_options_are_usage_errors() {
        var path = this.Write("a.csv", "7000012050002\n");
        string[][] cases = [
            ["num", "7000012050002", "--list", path],
            ["num", "7000012050002", "--column", "x"],
            ["num", "--list", path, "-o", path],
            ["num", "--list", path + ".none.csv"],
            ["name", "a", "--list", path],
        ];
        foreach (var args in cases) {
            var (exit, _, _) = await Run(args, new FakeHandler());
            Assert.Equal(CliApp.ExitUsage, exit);
        }
        Assert.Equal("7000012050002\n", await File.ReadAllTextAsync(path));
    }

    [Theory]
    [InlineData("a.csv", true)]
    [InlineData("a.TSV", true)]
    [InlineData("a.json", false)]
    public async Task Template_can_be_used_as_list_without_column(string name, bool bom) {
        var path = Path.Combine(this._dir, name);
        var (exit, output, err) = await Run(["template", path]);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal("", err);
        Assert.Contains(path, output);
        Assert.Equal(bom, output.Contains("Excel"));
        Assert.Equal(bom, (await File.ReadAllBytesAsync(path))[0] == 0xEF);

        var handler = new FakeHandler().RespondXml("api/num.xml");
        (exit, output, err) = await Run(["num", "--list", path], handler);
        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal("", err);
        Assert.Equal(["7000012050002"], Numbers(output));
    }

    [Fact]
    public async Task Template_does_not_overwrite_without_force() {
        var path = this.Write("a.csv", "記入済み");

        var (exit, _, err) = await Run(["template", path]);
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Contains("--force", err);
        Assert.Equal("記入済み", await File.ReadAllTextAsync(path));

        (exit, _, _) = await Run(["template", path, "--force"]);
        Assert.Equal(CliApp.ExitOk, exit);
        Assert.StartsWith("法人番号,取引先名\r\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Template_usage_errors() {
        string[][] cases = [["template"], ["template", "a.csv", "b.csv"], ["template", "a.xlsx"], ["template", "a.csv", "--unknown", "x"]];
        foreach (var args in cases) {
            var (exit, _, _) = await Run(args);
            Assert.Equal(CliApp.ExitUsage, exit);
        }
        Assert.False(File.Exists("a.csv"));
    }

    [Fact]
    public async Task Bulk_file_given_as_list_is_an_error() {
        var (exit, _, err) = await Run(["file", BulkCsv, "--list", BulkCsv]);
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Contains("--list に指定したのは国税庁の一括ファイルです", err);
    }

    [Fact]
    public async Task Wrong_file_stops_before_output_and_shows_how_to_specify() {
        var list = this.Write("list.csv", "法人番号\n7000012050002\n");
        var output = this.Write("out.csv", "前回の結果");
        var (exit, _, err) = await Run(["file", BulkCsv, list, "-f", "csv", "-o", output]); // 2 つめが違うファイル
        Assert.Equal(CliApp.ExitError, exit);
        Assert.Contains("list.csv は国税庁の一括ファイルではありません", err);
        Assert.Contains("--list <一覧ファイル>", err);
        Assert.DoesNotContain("途中まで", err);
        Assert.Equal("前回の結果", File.ReadAllText(output));
    }

    [Fact]
    public async Task Truncated_file_tells_that_output_is_incomplete() {
        var text = File.ReadAllText(BulkCsv);
        var (exit, _, err) = await Run(["file", this.Write("cut.csv", text[..^60]), "-f", "csv"]);
        Assert.Equal(CliApp.ExitError, exit);
        Assert.Contains("ダウンロードし直して", err);
        Assert.Contains("出力は途中まで", err);
    }

    [Fact]
    public async Task Convert_explains_files_that_are_not_responses() {
        var (exit, _, err) = await Run(["convert", this.Write("a.xml", "<!DOCTYPE html><html></html>")]);
        Assert.Equal(CliApp.ExitError, exit);
        Assert.Contains("HTML", err);
        Assert.Contains("houjin file で読みます", err);
    }
}
