using System.Net;
using System.Text;
using System.Text.Json;
using HoujinBangou.Cli;

namespace HoujinBangou.Tests;

public class CliTests {
    private static async Task<(int Exit, string Out, string Err)> Run(
        string[] args, FakeHandler? handler = null, string? appId = "TESTAPPID0001") {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await CliApp.RunAsync(
            args, stdout, stderr,
            name => name == HoujinBangouClientOptions.DefaultEnvironmentVariable ? appId : null,
            handler is null ? null : o => new HoujinBangouClient(new HttpClient(handler), o));
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task Version_is_shown_without_commit_hash() {
        var (exit, output, _) = await Run(["--version"], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Matches(@"^houjin \d+\.\d+\.\d+(-[0-9A-Za-z.]+)?\s*$", output);
    }

    [Fact]
    public async Task Convert_outputs_json_array() {
        var (exit, output, _) = await Run(["convert", TestData.Path("num_two.xml")], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        using var doc = JsonDocument.Parse(output);
        var arr = doc.RootElement;
        Assert.Equal(2, arr.GetArrayLength());
        Assert.Equal("7000012050002", arr[0].GetProperty("corporateNumber").GetString());
        Assert.Equal("架空商事株式会社", arr[0].GetProperty("name").GetString());
        Assert.Equal("2018-04-02", arr[0].GetProperty("updateDate").GetString());
        Assert.True(arr[0].GetProperty("latest").GetBoolean());
        Assert.Contains("架空商事株式会社", output); // 日本語がエスケープされていない
    }

    [Fact]
    public async Task Convert_outputs_csv_with_quoting() {
        var (exit, output, _) = await Run(["convert", TestData.Path("num_two.xml"), "--format", "csv"], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        var lines = output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("sequenceNumber,corporateNumber,process,correct,updateDate,", lines[0]);
        Assert.EndsWith(",furigana,hihyoji", lines[0]);
        Assert.StartsWith("1,7000012050002,01,0,2018-04-02,2015-10-05,架空商事株式会社,,301,", lines[1]);
        Assert.Contains("\"１－１, ２\"", lines[2]);
        Assert.Contains("\"\"\"合併\"\"により解散\"", lines[2]);
    }

    [Fact]
    public async Task Empty_result_is_empty_json_array() {
        var (_, output, _) = await Run(["convert", TestData.Path("empty.xml")], appId: null);
        Assert.Equal(0, JsonDocument.Parse(output).RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Missing_app_id_returns_exit_code_3() {
        var (exit, _, err) = await Run(["num", "7000012050002"], appId: null);
        Assert.Equal(CliApp.ExitNoAppId, exit);
        Assert.Contains("HOUJIN_BANGOU_APP_ID", err);
    }

    [Fact]
    public async Task Num_splits_more_than_ten_numbers() {
        var handler = new FakeHandler().RespondXml("empty.xml").RespondXml("empty.xml");
        var numbers = Enumerable.Repeat("7000012050002", 12).ToArray();

        var (exit, _, _) = await Run(["num", .. numbers, "--interval", "0"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(10, QueryString.Parse(handler.Requests[0])["number"].Split(',').Length);
        Assert.Equal(2, QueryString.Parse(handler.Requests[1])["number"].Split(',').Length);
    }

    [Fact]
    public async Task Num_warns_on_bad_check_digit() {
        var handler = new FakeHandler().RespondXml("empty.xml");
        var (exit, _, err) = await Run(["num", "8000012050002"], handler);
        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Contains("チェックデジット", err);
    }

    [Fact]
    public async Task Diff_without_all_warns_about_remaining_divisions() {
        var handler = new FakeHandler().RespondXml("diff_page1.xml");
        var (exit, output, err) = await Run(["diff", "--from", "2026-12-01", "--to", "2026-12-01"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(1, JsonDocument.Parse(output).RootElement.GetArrayLength());
        Assert.Contains("--all", err);
    }

    [Fact]
    public async Task Diff_all_fetches_every_division() {
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");
        var (exit, output, _) = await Run(
            ["diff", "--from", "2026-12-01", "--to", "2026-12-01", "--all", "--interval", "0", "-f", "csv"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(3, output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task Name_maps_options_to_query() {
        var handler = new FakeHandler().RespondXml("empty.xml");
        var (exit, _, _) = await Run(
            ["name", "サンプル", "--mode", "partial", "--target", "exact", "--kind", "03", "--exclude-closed", "--history"], handler);

        Assert.Equal(CliApp.ExitOk, exit);
        var q = QueryString.Parse(handler.Requests.Single());
        Assert.Equal("サンプル", q["name"]);
        Assert.Equal("2", q["mode"]);
        Assert.Equal("2", q["target"]);
        Assert.Equal("03", q["kind"]);
        Assert.Equal("0", q["close"]);
        Assert.Equal("1", q["change"]);
    }

    [Theory]
    [InlineData("num")]
    [InlineData("num", "123")]
    [InlineData("diff", "--from", "2026-12-01")]
    [InlineData("diff", "--from", "2026/12/01", "--to", "2026-12-01")]
    [InlineData("name", "a", "--mode", "fuzzy")]
    [InlineData("name", "a", "--kind", "05")]
    [InlineData("name", "a", "--unknown", "x")]
    [InlineData("name", "a", "--all", "--divide", "2")]
    [InlineData("bogus")]
    public async Task Usage_errors_return_exit_code_2(params string[] args) {
        var (exit, _, err) = await Run(args, new FakeHandler());
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Contains("エラー", err);
    }

    [Theory]
    [InlineData]
    [InlineData("--all")]
    public async Task Diff_over_50_days_is_usage_error_without_request(params string[] paging) {
        var handler = new FakeHandler();
        var (exit, output, err) = await Run(["diff", "--from", "2026-10-01", "--to", "2026-12-01", .. paging], handler);

        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Equal("", output);
        Assert.Contains("50 日以内", err);
        Assert.Contains("期間を分けて", err);
        Assert.Contains("全件データ（zip）", err);
        Assert.DoesNotContain("Parameter", err);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("csv")]
    public async Task Api_error_writes_nothing_and_keeps_existing_file(string format) {
        var body = Encoding.UTF8.GetBytes("013,取得期間開始日は2015-12-01以降を指定してください。\n");
        string[] args = ["diff", "--from", "2015-11-30", "--to", "2015-12-01", "-f", format];
        var path = Path.GetTempFileName();
        try {
            await File.WriteAllTextAsync(path, "前回の結果");
            var handler = new FakeHandler().Respond(HttpStatusCode.BadRequest, body).Respond(HttpStatusCode.BadRequest, body);

            var (exit, output, err) = await Run(args, handler);
            Assert.Equal(CliApp.ExitError, exit);
            Assert.Equal("", output);
            Assert.Contains("コード 013", err);

            (exit, _, _) = await Run([.. args, "-o", path], handler);
            Assert.Equal(CliApp.ExitError, exit);
            Assert.Equal("前回の結果", await File.ReadAllTextAsync(path));
        } finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Api_error_returns_exit_code_1_without_app_id() {
        var handler = new FakeHandler().Respond(System.Net.HttpStatusCode.NotFound, []);
        var (exit, _, err) = await Run(["num", "7000012050002"], handler, appId: "SECRETAPPID99");

        Assert.Equal(CliApp.ExitError, exit);
        Assert.Contains("HTTP 404", err);
        Assert.DoesNotContain("SECRETAPPID99", err);
    }

    [Fact]
    public async Task Output_file_with_bom() {
        var path = Path.Combine(Path.GetTempPath(), $"houjin-test-{Guid.NewGuid():N}.csv");
        try {
            var (exit, stdout, _) = await Run(["convert", TestData.Path("empty.xml"), "-f", "csv", "-o", path, "--bom"], appId: null);
            Assert.Equal(CliApp.ExitOk, exit);
            Assert.Equal("", stdout);
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        } finally {
            File.Delete(path);
        }
    }

    private static List<string> CorporateNumbers(string json)
        => JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.GetProperty("corporateNumber").GetString()!).ToList();

    [Fact]
    public async Task File_reads_bulk_csv_without_app_id() {
        var (exit, output, err) = await Run(["file", TestData.Path("bulk/saitama_all_utf8_head.csv")], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal("", err);
        Assert.Equal(7, CorporateNumbers(output).Count);
    }

    [Fact]
    public async Task File_filters_by_kind_address_and_name() {
        var csv = TestData.Path("bulk/saitama_all_utf8_head.csv");

        var (_, byKind, _) = await Run(["file", csv, "--kind", "02"], appId: null);
        Assert.Equal(["1000020110001", "1000020112071"], CorporateNumbers(byKind));

        var (_, byCity, _) = await Run(["file", csv, "--address", "11207"], appId: null);
        Assert.Equal(["1000013050031", "1000020112071"], CorporateNumbers(byCity));

        var (_, byName, _) = await Run(["file", csv, "--name", "裁判所", "--kind", "01"], appId: null);
        Assert.Equal(["1000013050023", "1000013050031"], CorporateNumbers(byName));

        var (_, byPref, _) = await Run(["file", csv, "--address", "13"], appId: null);
        Assert.Empty(CorporateNumbers(byPref));
    }

    [Fact]
    public async Task File_warns_when_reading_shift_jis() {
        var (exit, output, err) = await Run(["file", TestData.Path("bulk/saitama_all_sjis_head.csv"), "-f", "csv"], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Contains("Shift_JIS", err);
        Assert.Contains("有限会社泰山工業", output);
    }

    [Fact]
    public async Task File_reads_multiple_files_in_order() {
        var xml = TestData.Path("bulk/saitama_all_xml_head.xml");
        var csv = TestData.Path("bulk/saitama_all_utf8_head.csv");
        var (exit, output, _) = await Run(["file", xml, csv], appId: null);

        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(9, CorporateNumbers(output).Count);
    }

    [Fact]
    public async Task File_latest_only_drops_history_rows_of_diff_file() {
        var csv = TestData.Path("bulk/diff_utf8_excerpt.csv");

        var (_, all, _) = await Run(["file", csv], appId: null);
        Assert.Equal(8, CorporateNumbers(all).Count);

        var (exit, latest, _) = await Run(["file", csv, "--latest-only"], appId: null);
        Assert.Equal(CliApp.ExitOk, exit);
        var numbers = CorporateNumbers(latest);
        Assert.Equal(4, numbers.Count);
        Assert.Equal(numbers.Distinct(), numbers);
        Assert.Contains("2130001071100", numbers);
        Assert.Contains("\"sequenceNumber\": 384", latest);
    }

    [Theory]
    [InlineData("--address", "123")]
    [InlineData("--kind", "05")]
    [InlineData("--encoding", "euc")]
    public async Task File_rejects_bad_options(string option, string value) {
        var (exit, _, _) = await Run(["file", TestData.Path("bulk/saitama_all_utf8_head.csv"), option, value], appId: null);
        Assert.Equal(CliApp.ExitUsage, exit);
    }

    [Fact]
    public async Task File_missing_file_is_usage_error() {
        var (exit, _, err) = await Run(["file", "no-such-file.zip"], appId: null);
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Contains("no-such-file.zip", err);
    }
}
