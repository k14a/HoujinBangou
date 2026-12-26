namespace HoujinBangou.Tests;

public class BulkFilesTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-check-tests").FullName;

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args) {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await HoujinBangou.Cli.CliApp.RunAsync(args, stdout, stderr, _ => null);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    /// <summary>差分の抜粋から、先頭の行（一連番号 1〜3）だけの差分ファイルを作る。</summary>
    private string WriteDiff(string name, int rows = 3) {
        var lines = File.ReadLines(TestData.Path("bulk/diff_utf8_excerpt.csv")).Take(rows);
        var path = Path.Combine(this._dir, name);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
        return path;
    }

    [Fact]
    public void Holidays_of_2026() {
        Assert.Equal(
            [
                D(2026, 1, 1), D(2026, 1, 12), D(2026, 2, 11), D(2026, 2, 23), D(2026, 3, 20), D(2026, 4, 29),
                D(2026, 5, 3), D(2026, 5, 4), D(2026, 5, 5), D(2026, 5, 6), D(2026, 7, 20), D(2026, 8, 11),
                D(2026, 9, 21), D(2026, 9, 22), D(2026, 9, 23), D(2026, 10, 12), D(2026, 11, 3), D(2026, 11, 23),
            ],
            JapaneseHolidays.GetHolidays(2026).Keys);
        Assert.Equal("振替休日", JapaneseHolidays.GetHolidays(2026)[D(2026, 5, 6)]);
        Assert.Equal("国民の休日", JapaneseHolidays.GetHolidays(2026)[D(2026, 9, 22)]);
    }

    [Theory]
    [InlineData(2025, 2, 24, "振替休日")]
    [InlineData(2025, 11, 24, "振替休日")]
    [InlineData(2027, 3, 21, "春分の日")]
    [InlineData(2027, 3, 22, "振替休日")]
    [InlineData(2027, 1, 11, "成人の日")]
    [InlineData(2027, 9, 23, "秋分の日")]
    public void Holidays_of_other_years(int y, int m, int d, string name) {
        Assert.Equal(name, JapaneseHolidays.GetHolidays(y)[D(y, m, d)]);
    }

    [Fact]
    public void Holidays_outside_supported_years_throw() {
        Assert.Throws<ArgumentOutOfRangeException>(() => JapaneseHolidays.IsHoliday(D(2021, 7, 23)));
        Assert.Throws<ArgumentOutOfRangeException>(() => JapaneseHolidays.IsHoliday(D(2100, 1, 1)));
    }

    [Fact]
    public void Diff_provided_dates_match_the_download_page() {
        // 2026-12-15 に法人番号公表サイトの差分データ一覧に並んでいた日付（11/23 勤労感謝の日・土日は出ない）
        Assert.Equal(
            [
                D(2026, 11, 24), D(2026, 11, 25), D(2026, 11, 26), D(2026, 11, 27), D(2026, 11, 30),
                D(2026, 12, 1), D(2026, 12, 2), D(2026, 12, 3), D(2026, 12, 4), D(2026, 12, 7),
                D(2026, 12, 8), D(2026, 12, 9), D(2026, 12, 10), D(2026, 12, 11), D(2026, 12, 14),
            ],
            DiffFileCalendar.GetProvidedDates(D(2026, 11, 22), D(2026, 12, 14)));
    }

    [Fact]
    public void No_diff_from_dec_29_to_jan_3() {
        Assert.Equal([D(2026, 12, 28), D(2027, 1, 4)], DiffFileCalendar.GetProvidedDates(D(2026, 12, 27), D(2027, 1, 4)));
    }

    [Theory]
    [InlineData("00_zenkoku_all_20261130.zip", BulkFileKind.All, "2026-11-30", "00_zenkoku", null)]
    [InlineData("/x/11_saitama_all_20261130_02.zip", BulkFileKind.All, "2026-11-30", "11_saitama", 2)]
    [InlineData("00_zenkoku_all_20261130_06.xml", BulkFileKind.All, "2026-11-30", "00_zenkoku", 6)]
    [InlineData("diff_20261208.zip", BulkFileKind.Diff, "2026-12-08", null, null)]
    [InlineData("DIFF_20261208.CSV", BulkFileKind.Diff, "2026-12-08", null, null)]
    public void Parses_bulk_file_names(string path, BulkFileKind kind, string date, string? area, int? part) {
        var name = BulkFileName.TryParse(path);
        Assert.NotNull(name);
        Assert.Equal(kind, name.Kind);
        Assert.Equal(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), name.Date);
        Assert.Equal(area, name.Area);
        Assert.Equal(part, name.Part);
    }

    [Theory]
    [InlineData("diff_20261208.zip.asc")]
    [InlineData("diff_20261332.zip")]
    [InlineData("saitama.csv")]
    public void Other_names_are_not_bulk_files(string path) {
        Assert.Null(BulkFileName.TryParse(path));
    }

    [Fact]
    public void Coverage_reports_missing_expired_unneeded_and_unexpected_dates() {
        var have = new[] { D(2026, 11, 27), D(2026, 12, 1), D(2026, 12, 3), D(2026, 12, 5) };
        var r = DiffCoverage.Check(D(2026, 11, 30), have, D(2026, 12, 4), today: D(2027, 2, 3));

        Assert.False(r.IsComplete);
        Assert.Equal([D(2026, 12, 1), D(2026, 12, 2), D(2026, 12, 3), D(2026, 12, 4)], r.ExpectedDates);
        Assert.Equal([D(2026, 12, 2), D(2026, 12, 4)], r.MissingDates);
        Assert.Equal([D(2026, 12, 2)], r.ExpiredDates); // 2027-02-03 から数えて 40 個目の提供日は 2026-12-03
        Assert.Equal([D(2026, 11, 27)], r.UnneededDates);
        Assert.Equal([D(2026, 12, 5)], r.UnexpectedDates); // 土曜日
    }

    [Fact]
    public void Oldest_available_diff_counts_provided_dates() {
        // 2026-12-26（土）のサイトの一覧は 2026-12-25 から 2026-10-29 までの 40 個だった
        Assert.Equal(D(2026, 10, 29), DiffFileCalendar.GetOldestAvailable(D(2026, 12, 26)));
        Assert.Equal(D(2026, 10, 29), DiffFileCalendar.GetOldestAvailable(D(2026, 12, 25)));
    }

    [Fact]
    public void Coverage_is_complete_when_all_dates_are_present() {
        var r = DiffCoverage.Check(D(2026, 11, 30), DiffFileCalendar.GetProvidedDates(D(2026, 11, 30), D(2026, 12, 14)), D(2026, 12, 14));
        Assert.True(r.IsComplete);
        Assert.Equal(10, r.ExpectedDates.Count);
    }

    [Fact]
    public async Task Verifier_accepts_consistent_diff_file() {
        var v = await BulkFileVerifier.VerifyAsync([BulkFileName.TryParse(this.WriteDiff("diff_20261208.csv"))!]);
        Assert.True(v.IsValid);
        Assert.Equal(3, v.RowCount);
    }

    [Fact]
    public async Task Verifier_reports_wrong_update_date_and_sequence_gap() {
        var wrongDate = await BulkFileVerifier.VerifyAsync([BulkFileName.TryParse(this.WriteDiff("diff_20261209.csv"))!]);
        Assert.Equal(3, wrongDate.ProblemCount);
        Assert.Contains("2026-12-08", wrongDate.Problems[0]);

        var path = Path.Combine(this._dir, "diff_20261208.csv");
        File.Copy(TestData.Path("bulk/diff_utf8_excerpt.csv"), path);
        var gap = await BulkFileVerifier.VerifyAsync([BulkFileName.TryParse(path)!]);
        Assert.Equal(1, gap.ProblemCount); // 3 の次が 380
        Assert.Contains("380", gap.Problems[0]);
    }

    [Fact]
    public async Task Verifier_reads_split_files_as_one_sequence() {
        var head = File.ReadAllLines(TestData.Path("bulk/saitama_all_utf8_head.csv"));
        var p1 = Path.Combine(this._dir, "11_saitama_all_20261130_01.csv");
        var p2 = Path.Combine(this._dir, "11_saitama_all_20261130_02.csv");
        File.WriteAllLines(p2, head.Skip(3)); // 一連番号 4〜
        File.WriteAllLines(p1, head.Take(3));

        var v = await BulkFileVerifier.VerifyAsync([BulkFileName.TryParse(p2)!, BulkFileName.TryParse(p1)!]);

        Assert.Equal([p1, p2], v.Files.Select(f => f.Path));
        Assert.Equal(2, v.ProblemCount); // 5 の次が 238、238 の次が 842（抜粋のため）
    }

    [Fact]
    public async Task Cli_check_reports_complete_set() {
        File.WriteAllText(Path.Combine(this._dir, "00_zenkoku_all_20261130.zip"), "");
        foreach (var d in DiffFileCalendar.GetProvidedDates(D(2026, 11, 30), D(2026, 12, 14))) {
            File.WriteAllText(Path.Combine(this._dir, $"diff_{d:yyyyMMdd}.zip"), "");
        }

        File.WriteAllText(Path.Combine(this._dir, "memo.txt"), "");

        var (exit, output, err) = await Run("check", this._dir, "--today", "2026-12-15");

        Assert.Equal(0, exit);
        Assert.Equal("", err);
        Assert.Contains("確認した期間: 2026-12-01 〜 2026-12-14（差分の提供日 10 日）", output);
        Assert.Contains("そろっています", output);
    }

    [Fact]
    public async Task Cli_check_reports_missing_dates_with_exit_code_1() {
        this.WriteDiff("diff_20261201.csv");
        var (exit, output, _) = await Run("check", this._dir, "--all-date", "2026-11-30", "--until", "2026-12-02", "--today", "2026-12-03");

        Assert.Equal(1, exit);
        Assert.Contains("差分ファイル: 1 日分が足りません: 2026-12-02", output);
    }

    [Fact]
    public async Task Cli_check_verify_reads_contents() {
        this.WriteDiff("diff_20261208.csv");
        this.WriteDiff("diff_20261209.csv");
        var (exit, output, _) = await Run(
            "check", this._dir, "--all-date", "2026-12-07", "--until", "2026-12-09", "--today", "2026-12-10", "--verify");

        Assert.Equal(1, exit);
        Assert.Contains("  OK  " + Path.Combine(this._dir, "diff_20261208.csv") + "（3 行、署名なし）", output);
        Assert.Contains("  NG  " + Path.Combine(this._dir, "diff_20261209.csv") + "（3 行、問題 3 件）", output);
    }

    [Fact]
    public async Task Cli_check_without_all_file_is_usage_error() {
        this.WriteDiff("diff_20261201.csv");
        var (exit, _, err) = await Run("check", this._dir);
        Assert.Equal(2, exit);
        Assert.Contains("--all-date", err);
    }

    /// <summary>API の応答（diff_page1.xml・diff_page2.xml の 2 法人）と同じ日付の差分ファイルを作る。</summary>
    private string WriteApiDiff(string name, params string[] corporateNumbers) {
        var path = Path.Combine(this._dir, name);
        File.WriteAllLines(path, corporateNumbers.Select((n, i) =>
            $"{i + 1},{n},01,0,2026-12-01,,\"テスト\",,301,,,,,,,,,,,,,,,1,,,,,,0"));
        return path;
    }

    private async Task<(int Exit, string Out, string Err)> RunApi(FakeHandler handler, string? appId = "TESTAPPID0001") {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await HoujinBangou.Cli.CliApp.RunAsync(
            ["check", this._dir, "--all-date", "2026-11-30", "--until", "2026-12-01", "--today", "2026-12-15", "--api", "--interval", "0"],
            stdout, stderr, _ => appId, o => new HoujinBangouClient(new HttpClient(handler), o));
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task Cli_check_api_accepts_file_with_rows_corrected_later() {
        var path = this.WriteApiDiff("diff_20261201.csv", "5111101000006", "4111101000007", "7000012050002");
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");

        var (exit, output, err) = await this.RunApi(handler);

        Assert.Equal("", err);
        Assert.Equal(0, exit);
        Assert.Contains(
            $"API との突き合わせ:{Environment.NewLine}  OK  {path}（ファイル 3 行、API 2 行、ファイルだけにある 1 行はあとから訂正されたとみられます）", output);
        Assert.Equal(["1", "2"], handler.Requests.Select(r => QueryString.Parse(r)["divide"]));
        Assert.All(handler.Requests, r => Assert.Equal("2026-12-01", QueryString.Parse(r)["to"]));
    }

    [Fact]
    public async Task Cli_check_api_reports_rows_missing_from_file_even_if_counts_match() {
        var path = this.WriteApiDiff("diff_20261201.csv", "5111101000006", "7000012050002");
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");

        var (exit, output, _) = await this.RunApi(handler);

        Assert.Equal(1, exit);
        Assert.Contains($"  NG  {path}（ファイル 2 行、API 2 行、", output);
        Assert.Contains("      API にある 1 行がファイルにありません:", output);
        Assert.Contains("        法人番号 4111101000007（処理区分 01、変更年月日 なし）", output);
    }

    [Fact]
    public async Task Cli_check_api_fetches_each_date_once_for_several_files() {
        this.WriteApiDiff("diff_20261201.csv", "5111101000006", "4111101000007");
        Directory.CreateDirectory(Path.Combine(this._dir, "sub"));
        this.WriteApiDiff(Path.Combine("sub", "diff_20261201.csv"), "5111101000006", "4111101000007");
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");

        var (exit, output, _) = await this.RunApi(handler);

        Assert.Equal(0, exit);
        Assert.Equal(2, output.Split("  OK  ").Length - 1);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Cli_check_api_does_not_judge_dates_not_yet_in_the_api() {
        this.WriteApiDiff("diff_20261201.csv", "5111101000006");
        var xml = TestData.Read("empty.xml");
        xml = System.Text.RegularExpressions.Regex.Replace(xml, "<lastUpdateDate>.*?</lastUpdateDate>", "<lastUpdateDate>2026-11-30</lastUpdateDate>");
        var handler = new FakeHandler().Respond(System.Net.HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes(xml));

        var (exit, output, _) = await this.RunApi(handler);

        Assert.Equal(1, exit);
        Assert.Contains("（API にはまだ 2026-11-30 の分までしかないため、比べられません）", output);
    }

    [Fact]
    public async Task Cli_check_api_needs_app_id() {
        this.WriteApiDiff("diff_20261201.csv", "5111101000006");
        var handler = new FakeHandler();
        var (exit, output, _) = await this.RunApi(handler, appId: null);

        Assert.Equal(3, exit);
        Assert.Equal("", output);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void Comparison_ignores_latest_and_names_but_counts_duplicates() {
        var row = new Corporation { CorporateNumber = "7000012050002", Process = "12", UpdateDate = D(2026, 12, 8), Latest = true, Name = "Ⅱ" };
        var api = row with { SequenceNumber = 9, Latest = false, Name = "ＩＩ" };

        Assert.True(DiffFileComparison.Compare([row], [api]).IsComplete);

        var twice = DiffFileComparison.Compare([row], [api, api]);
        Assert.Single(twice.MissingFromFile);
        Assert.Empty(twice.OnlyInFile);
    }
}
