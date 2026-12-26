using System.Net;
using System.Text;
using HoujinBangou.Cli;

namespace HoujinBangou.Tests;

/// <summary>一括ファイルのダウンロード。サイトにはアクセスしない。</summary>
public sealed class BulkFileDownloadTests : IDisposable {
    private static readonly byte[] Zip = File.ReadAllBytes(TestData.SignedZip);
    private static readonly byte[] CutZip = Zip[..(Zip.Length / 2)];

    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-test-").FullName;
    private readonly FakeSite _site = new();

    public BulkFileDownloadTests() => TestData.UseTestKey();

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    [Fact]
    public async Task Reads_links_of_each_format() {
        using var d = this._site.CreateDownloader();
        var links = await d.GetLinksAsync(BulkFileKind.All);
        Assert.Equal(
            [("00", null, 28565, "257MB"), ("01", null, 28568, "11MB"), ("13", 1, 28608, "36MB"), ("13", 2, 28609, "24MB"), ("99", null, 28729, "2MB")],
            links.Select(x => (x.AreaCode!, x.Part, x.FileNumber, x.Size)));
        Assert.All(links, x => Assert.Equal(new DateOnly(2026, 11, 30), x.Date));
        Assert.Equal(28566, (await d.GetLinksAsync(BulkFileKind.All, BulkFileFormat.XmlUnicode))[0].FileNumber);

        var diffs = await d.GetLinksAsync(BulkFileKind.Diff, BulkFileFormat.CsvShiftJis);
        Assert.Equal(
            new BulkFileLink {
                Kind = BulkFileKind.Diff, Date = new DateOnly(2026, 12, 25), Format = BulkFileFormat.CsvShiftJis, FileNumber = 28785, Size = "118KB",
            },
            diffs[0]);
        Assert.Equal(new DateOnly(2026, 10, 29), diffs[^1].Date);
    }

    [Theory]
    [InlineData("id=\"csv-unicode\"", "id=\"csv\"")]
    [InlineData("令和", "新元号")]
    [InlineData("zip 126KB", "126KB")]
    [InlineData("CNSFWTokenProcessor", "Token")]
    [InlineData("doDownload(", "download(")]
    public async Task Changed_page_is_an_error(string text, string replacement) {
        this._site.Pages["sabun"] = this._site.Pages["sabun"].Replace(text, replacement);
        using var d = this._site.CreateDownloader();
        var ex = await Assert.ThrowsAsync<BulkFileDownloadException>(() => d.GetLinksAsync(BulkFileKind.Diff));
        Assert.Contains("作りが変わった", ex.Message);
    }

    [Fact]
    public async Task Downloads_verified_file_with_form() {
        using var d = this._site.CreateDownloader();
        var path = await d.DownloadAsync((await d.GetLinksAsync(BulkFileKind.Diff))[0], this._dir);
        Assert.Equal(Path.Combine(this._dir, "diff_20261225.zip"), path);
        Assert.Equal(Zip, File.ReadAllBytes(path));
        Assert.Equal(["diff_20261225.zip"], this.Names());
        var form = Assert.Single(this._site.Forms);
        Assert.Contains("request.token=00000000-0000-0000-0000-000000000000", form);
        Assert.Contains("event=download", form);
        Assert.Contains("selDlFileNo=28786", form);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("cut")]
    [InlineData("unsigned")]
    public async Task Broken_or_unsigned_file_is_not_saved(string kind) {
        this._site.Body = kind switch {
            "empty" => [],
            "cut" => CutZip,
            _ => Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Zip).Replace("diff_20261208.csv.asc", "diff_20261208.csv.txt")),
        };
        using var d = this._site.CreateDownloader();
        var link = (await d.GetLinksAsync(BulkFileKind.Diff))[0];
        await Assert.ThrowsAsync<BulkFileDownloadException>(() => d.DownloadAsync(link, this._dir));
        Assert.Empty(this.Names());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("attachment; filename*=utf-8'jp'diff_20261224.zip")]
    [InlineData("attachment; filename=../diff_20261225.zip")]
    public async Task Unexpected_response_is_not_saved(string? disposition) {
        using var d = this._site.CreateDownloader();
        var link = (await d.GetLinksAsync(BulkFileKind.Diff))[0];
        this._site.Override = _ => FakeSite.File(Zip, disposition);
        var ex = await Assert.ThrowsAsync<BulkFileDownloadException>(() => d.DownloadAsync(link, this._dir));
        Assert.Contains("返ってきました", ex.Message);
        Assert.Empty(this.Names());
    }

    [Fact]
    public async Task Empty_folder_gets_all_and_later_diffs() {
        var folder = Path.Combine(this._dir, "new");
        var (code, output, error) = await this.RunAsync(folder);
        Assert.True(code == CliApp.ExitOk, error);
        Assert.Equal(
            ["00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261208.zip", "diff_20261224.zip", "diff_20261225.zip"], Names(folder));
        Assert.Contains("5 個のファイルをダウンロードしました。", output);

        // もう一度実行しても、一覧を 1 回見るだけ
        this._site.Log.Clear();
        (code, output, _) = await this.RunAsync(folder);
        Assert.Equal(CliApp.ExitOk, code);
        Assert.Equal(["sabun"], this._site.Log);
        Assert.Contains("ダウンロードするファイルはありません。", output);
    }

    [Fact]
    public async Task Existing_files_are_not_downloaded_again() {
        this.Put("00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261224.zip");
        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir)).Code);
        Assert.Equal(["sabun", "diff_20261208.zip", "diff_20261225.zip"], this._site.Log);
    }

    [Fact]
    public async Task Force_overwrites_existing_files() {
        this.Put("00_zenkoku_all_20261130.zip", "diff_20261127.zip", "diff_20261224.zip");
        File.WriteAllBytes(Path.Combine(this._dir, "diff_20261225.zip"), CutZip); // 壊れたファイル
        Assert.Equal(CliApp.ExitError, (await this.RunAsync(this._dir)).Code);
        var (code, _, error) = await this.RunAsync(this._dir, "--force");
        Assert.True(code == CliApp.ExitOk, error);
        Assert.Equal(
            ["sabun", "zenken", "00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261208.zip", "diff_20261224.zip", "diff_20261225.zip"],
            this._site.Log);
        Assert.Equal(Zip, File.ReadAllBytes(Path.Combine(this._dir, "diff_20261225.zip")));

        this._site.Log.Clear();
        await this.RunAsync(this._dir, "--force", "--all-date", "2026-12-24");
        Assert.Equal(["sabun", "diff_20261225.zip"], this._site.Log);
    }

    [Fact]
    public async Task Force_keeps_existing_file_when_download_fails() {
        this.Put("diff_20261225.zip");
        this._site.Body = CutZip;
        var (code, _, error) = await this.RunAsync(this._dir, "--force", "--all-date", "2026-12-24");
        Assert.Equal(CliApp.ExitError, code);
        Assert.Contains("最初からダウンロードし直します", error);
        Assert.Equal(Zip, File.ReadAllBytes(Path.Combine(this._dir, "diff_20261225.zip")));
        Assert.Equal(["diff_20261225.zip"], this.Names());
    }

    [Fact]
    public async Task Older_all_file_is_kept_while_diffs_continue() {
        this.Put("00_zenkoku_all_20261030.zip");
        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir, "--dry-run")).Code);
        Assert.Equal(["sabun"], this._site.Log);
    }

    [Fact]
    public async Task Latest_all_is_used_when_diffs_are_gone() {
        this.Put("00_zenkoku_all_20260930.zip");
        var (code, output, _) = await this.RunAsync(this._dir);
        Assert.Equal(CliApp.ExitOk, code);
        Assert.Contains("もう提供されていません", output);
        Assert.Contains("00_zenkoku_all_20261130.zip", this.Names());
    }

    [Fact]
    public async Task All_date_downloads_only_diffs_and_reports_lost_ones() {
        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir, "--all-date", "2026-12-08")).Code);
        Assert.Equal(["diff_20261224.zip", "diff_20261225.zip"], this.Names());

        var other = Path.Combine(this._dir, "b");
        var (code, output, _) = await this.RunAsync(other, "--all-date", "2026-10-27", "--dry-run");
        Assert.Equal(CliApp.ExitError, code);
        Assert.Contains("2026-10-28 の差分はもう提供されていない", output);
        Assert.False(Directory.Exists(other));
    }

    [Fact]
    public async Task Split_all_file_is_completed() {
        this.Put("13_tokyo_all_20261130_01.zip");
        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir, "--area", "13", "--no-diff")).Code);
        Assert.Equal(["zenken", "13_tokyo_all_20261130_02.zip"], this._site.Log);

        File.Delete(Path.Combine(this._dir, "13_tokyo_all_20261130_02.zip"));
        this._site.Log.Clear();
        await this.RunAsync(this._dir, "--area", "13");
        Assert.Equal(["sabun", "zenken", "13_tokyo_all_20261130_02.zip"], this._site.Log.Take(3));
    }

    [Fact]
    public async Task Other_format_in_folder_is_an_error() {
        File.Copy(TestData.Path("bulk/diff_sjis_excerpt.csv"), Path.Combine(this._dir, "diff_20261208.csv"));
        var (code, _, error) = await this.RunAsync(this._dir);
        Assert.Equal(CliApp.ExitUsage, code);
        Assert.Contains("CSV の Shift_JIS 版 です", error);
        Assert.Empty(this._site.Log);
        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir, "--type", "csv-sjis", "--dry-run")).Code);
    }

    [Theory]
    [InlineData("--area", "48")]
    [InlineData("--area", "1")]
    [InlineData("--type", "pdf")]
    [InlineData("--all-date", "2026-11-30", "--no-diff")]
    public async Task Wrong_options(params string[] args) {
        Assert.Equal(CliApp.ExitUsage, (await this.RunAsync([this._dir, .. args])).Code);
        Assert.Empty(this._site.Log);
    }

    [Fact]
    public async Task Retries_server_errors_and_resumes_after_failure() {
        this.Put("00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261208.zip");
        var failures = 2;
        this._site.Override = r => r.Method == HttpMethod.Post && failures-- > 0 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;
        this._site.MaxRetries = 1;
        var (code, _, error) = await this.RunAsync(this._dir);
        Assert.Equal(CliApp.ExitError, code);
        Assert.Contains("再試行します（1/1）", error);
        Assert.Contains("2 個のうち 0 個を保存しました", error);
        Assert.Empty(Directory.GetFiles(this._dir, "*.part"));

        Assert.Equal(CliApp.ExitOk, (await this.RunAsync(this._dir)).Code);
        Assert.Contains("diff_20261225.zip", this.Names());
    }

    [Fact]
    public async Task Access_limit_is_not_retried() {
        this._site.Override = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        this._site.MaxRetries = 3;
        var (code, _, error) = await this.RunAsync(this._dir);
        Assert.Equal(CliApp.ExitError, code);
        Assert.Contains("アクセスが制限", error);
        Assert.Equal(["override"], this._site.Log);
    }

    [Fact]
    public async Task Connection_failure_is_retried() {
        var calls = 0;
        this._site.Override = _ => calls++ == 0 ? throw new HttpRequestException("x") : null;
        this._site.MaxRetries = 1;
        using var d = this._site.CreateDownloader();
        Assert.NotEmpty(await d.GetLinksAsync(BulkFileKind.Diff));
    }

    [Fact]
    public async Task Stalled_download_times_out() {
        this._site.Override = r => r.Method == HttpMethod.Post
            ? FakeSite.File(new StallingStream(), "attachment; filename*=utf-8'jp'diff_20261225.zip")
            : null;
        using var d = this._site.CreateDownloader(timeout: TimeSpan.FromMilliseconds(100));
        var link = (await d.GetLinksAsync(BulkFileKind.Diff))[0];
        var ex = await Assert.ThrowsAsync<BulkFileDownloadException>(() => d.DownloadAsync(link, this._dir));
        Assert.Contains("時間内に応答がありません", ex.Message);
        Assert.Empty(this.Names());
    }

    private void Put(params string[] names) {
        foreach (var name in names) {
            File.WriteAllBytes(Path.Combine(this._dir, name), Zip);
        }
    }

    private List<string> Names() => Names(this._dir);

    private static List<string> Names(string dir)
        => Directory.GetFiles(dir).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToList();

    private async Task<(int Code, string Output, string Error)> RunAsync(params string[] args) {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = await CliApp.RunAsync(
            ["download", .. args, "--interval", "0"], stdout, stderr, _ => null,
            downloaderFactory: o => this._site.CreateDownloader(o.Retrying));
        return (code, stdout.ToString(), stderr.ToString());
    }

    /// <summary>ページと、番号に合う名前の zip を返すサイト。zip の中身はどれも同じ（署名は名前に関係なく正しい）。</summary>
    private sealed class FakeSite : HttpMessageHandler {
        private static readonly Dictionary<string, string> Areas = new() {
            ["00"] = "zenkoku", ["01"] = "hokkaido", ["13"] = "tokyo", ["99"] = "kokugai",
        };

        private readonly Dictionary<string, string> _names = [];

        public FakeSite() {
            foreach (var (kind, key) in new[] { (BulkFileKind.All, "zenken"), (BulkFileKind.Diff, "sabun") }) {
                this.Pages[key] = TestData.Read($"download/{key}.html");
                foreach (var x in Enum.GetValues<BulkFileFormat>().SelectMany(f => BulkFileDownloader.ParseLinks(this.Pages[key], kind, f))) {
                    var head = x.AreaCode is null ? "diff" : $"{x.AreaCode}_{Areas[x.AreaCode]}_all";
                    var part = x.Part is { } p ? $"_{p:00}" : "";
                    this._names[x.FileNumber.ToString()] = $"{head}_{x.Date:yyyyMMdd}{part}.zip";
                }
            }
        }

        public Dictionary<string, string> Pages { get; } = [];
        public List<string> Log { get; } = [];
        public List<string> Forms { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage?> Override { get; set; } = _ => null;
        public byte[] Body { get; set; } = Zip;
        public int MaxRetries { get; set; }

        public BulkFileDownloader CreateDownloader(Action<HoujinBangouRetry>? retrying = null, TimeSpan? timeout = null)
            => new(new HttpClient(this, disposeHandler: false), new BulkFileDownloaderOptions {
                MaxRetries = this.MaxRetries, RetryDelay = TimeSpan.Zero, Retrying = retrying, Timeout = timeout ?? TimeSpan.FromSeconds(30),
            });

        public static HttpResponseMessage File(byte[] body, string? disposition) => File(new MemoryStream(body), disposition);

        public static HttpResponseMessage File(Stream body, string? disposition) {
            var content = new StreamContent(body);
            if (disposition is not null) {
                content.Headers.TryAddWithoutValidation("Content-Disposition", disposition);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            if (this.Override(request) is { } response) {
                this.Log.Add("override");
                return response;
            }

            if (request.Method == HttpMethod.Get) {
                var key = request.RequestUri!.AbsolutePath.Contains("/zenken/") ? "zenken" : "sabun";
                this.Log.Add(key);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.Pages[key], Encoding.UTF8, "text/html") };
            }

            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            this.Forms.Add(form);
            var name = this._names[form.Split("selDlFileNo=")[1]];
            this.Log.Add(name);
            return File(this.Body, $"attachment; filename*=utf-8'jp'{name}");
        }
    }

    /// <summary>何も届かないまま止まる応答。</summary>
    private sealed class StallingStream : MemoryStream {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
