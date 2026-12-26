using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace HoujinBangou;

/// <summary>ダウンロードする一括ファイルの形式。</summary>
public enum BulkFileFormat {
    /// <summary>CSV 形式・Unicode（UTF-8）。</summary>
    CsvUnicode,
    /// <summary>CSV 形式・Shift_JIS（JIS 第一・第二水準にない文字は置き換えられている）。</summary>
    CsvShiftJis,
    /// <summary>XML 形式・Unicode（UTF-8）。</summary>
    XmlUnicode,
}

/// <summary>法人番号公表サイトのダウンロードページに載っているファイル 1 つ。</summary>
public sealed record BulkFileLink {
    /// <summary>全件か差分か。</summary>
    public required BulkFileKind Kind { get; init; }

    /// <summary>ページに載っている日付（全件は更新日、差分は作成日）。ファイル名の日付と同じ。</summary>
    public required DateOnly Date { get; init; }

    /// <summary>形式。</summary>
    public required BulkFileFormat Format { get; init; }

    /// <summary>全件ファイルの地域（00 全国、01〜47 都道府県、99 国外）。差分は null。</summary>
    public string? AreaCode { get; init; }

    /// <summary>分割番号。分割されていなければ null。</summary>
    public int? Part { get; init; }

    /// <summary>サイトがファイルに付けている番号。</summary>
    public required int FileNumber { get; init; }

    /// <summary>ページに載っている大きさ（例: 257MB）。</summary>
    public required string Size { get; init; }
}

/// <summary><see cref="BulkFileDownloader"/> の設定。</summary>
public sealed class BulkFileDownloaderOptions {
    /// <summary>法人番号公表サイトの URL。</summary>
    public static readonly Uri DefaultBaseAddress = new("https://www.houjin-bangou.nta.go.jp/");

    /// <summary>法人番号公表サイトの URL（テスト用に差し替え可能）。</summary>
    public Uri BaseAddress { get; init; } = DefaultBaseAddress;

    /// <summary>応答がない、または受信が止まったとみなすまでの時間。既定は 100 秒。全体の時間は制限しない。</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(100);

    /// <summary>
    /// 一時的な失敗（接続の失敗・切断・タイムアウト・HTTP 5xx）のときに再試行する回数の上限。既定は 3。0 なら再試行しない。
    /// </summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>最初の再試行までの待ち時間。既定は 2 秒。2 回目からは倍に延ばす。</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>再試行の前（待ち始める前）に呼ばれる。</summary>
    public Action<HoujinBangouRetry>? Retrying { get; init; }
}

/// <summary>法人番号公表サイトからダウンロードできなかったときの例外。</summary>
public sealed class BulkFileDownloadException : Exception {
    /// <summary>例外を作成する。</summary>
    public BulkFileDownloadException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException) {
        this.StatusCode = statusCode;
    }

    /// <summary>HTTP ステータスコード。応答がエラーだったときだけ設定される。</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>時間をおけば直る可能性がある失敗か。</summary>
    internal bool IsTransient { get; init; }
}

/// <summary>
/// 法人番号公表サイトのダウンロードページから、全件・差分ファイルの一覧を読み、ファイルをダウンロードする。
/// アプリケーションID は使わない。
/// </summary>
/// <remarks>
/// サイトには一括ファイル用の API がないので、ページのフォームを送信して受け取る（2026-12-26 に実際のページで確認）。
/// ページの作りが変わると使えなくなる。そのときは <see cref="BulkFileDownloadException"/> になる。
/// 続けてダウンロードするときの間隔は、呼び出し側で空けること。
/// </remarks>
public sealed partial class BulkFileDownloader : IDisposable {
    private const string TokenName = "jp.go.nta.houjin_bangou.framework.web.common.CNSFWTokenProcessor.request.token";

    private static readonly string[] Prefectures = [
        "全国", "北海道", "青森県", "岩手県", "宮城県", "秋田県", "山形県", "福島県", "茨城県", "栃木県", "群馬県", "埼玉県",
        "千葉県", "東京都", "神奈川県", "新潟県", "富山県", "石川県", "福井県", "山梨県", "長野県", "岐阜県", "静岡県", "愛知県",
        "三重県", "滋賀県", "京都府", "大阪府", "兵庫県", "奈良県", "和歌山県", "鳥取県", "島根県", "岡山県", "広島県", "山口県",
        "徳島県", "香川県", "愛媛県", "高知県", "福岡県", "佐賀県", "長崎県", "熊本県", "大分県", "宮崎県", "鹿児島県", "沖縄県",
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly BulkFileDownloaderOptions _options;
    private readonly Dictionary<BulkFileKind, string> _tokens = [];

    /// <summary>既存の <see cref="HttpClient"/> を使う（破棄は呼び出し側の責任）。</summary>
    public BulkFileDownloader(HttpClient httpClient, BulkFileDownloaderOptions? options = null) {
        this._http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this._options = options ?? new BulkFileDownloaderOptions();
        if (this._options.MaxRetries < 0) {
            throw new ArgumentException("再試行の回数は 0 以上を指定してください。", nameof(options));
        }

        if (this._options.RetryDelay < TimeSpan.Zero) {
            throw new ArgumentException("再試行までの待ち時間は 0 以上を指定してください。", nameof(options));
        }
    }

    /// <summary>内部で <see cref="HttpClient"/> を作る。</summary>
    public BulkFileDownloader(BulkFileDownloaderOptions? options = null)
        : this(new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan }, options) {
        this._ownsHttpClient = true;
    }

    /// <inheritdoc />
    public void Dispose() {
        if (this._ownsHttpClient) {
            this._http.Dispose();
        }
    }

    /// <summary>いまダウンロードできるファイルの一覧を取得する。</summary>
    public async Task<IReadOnlyList<BulkFileLink>> GetLinksAsync(
        BulkFileKind kind, BulkFileFormat format = BulkFileFormat.CsvUnicode, CancellationToken cancellationToken = default) {
        var html = await this.WithRetryAsync(
            ct => this.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, this.PageUri(kind)), ReadPageAsync, ct),
            cancellationToken).ConfigureAwait(false);
        this._tokens[kind] = ParseToken(html);
        return ParseLinks(html, kind, format);
    }

    /// <summary>
    /// ファイルを 1 つダウンロードし、国税庁の署名を確かめてから <paramref name="directory"/> に置く。名前はサイトが付けたもの。
    /// 途中で失敗したときや署名が正しくないときは、ファイルを残さない。同じ名前のファイルがあれば <see cref="IOException"/>
    /// （<paramref name="overwrite"/> が true なら、署名を確かめたあとで置き換える）。
    /// </summary>
    /// <returns>置いたファイルのパス。</returns>
    public async Task<string> DownloadAsync(
        BulkFileLink link, string directory, bool overwrite = false, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(directory);
        if (!this._tokens.ContainsKey(link.Kind)) {
            await this.GetLinksAsync(link.Kind, link.Format, cancellationToken).ConfigureAwait(false);
        }

        // 拡張子を .part にして、途中のファイルが一括ファイルとして読まれないようにする
        var temp = Path.Combine(directory, $"houjin-download-{Guid.NewGuid():N}.part");
        try {
            var name = await this.WithRetryAsync(
                ct => this.SendAsync(() => this.DownloadRequest(link), (r, idle) => SaveAsync(r, link, temp, idle), ct),
                cancellationToken).ConfigureAwait(false);
            await VerifySignatureAsync(temp, name, cancellationToken).ConfigureAwait(false);
            var path = Path.Combine(directory, name);
            File.Move(temp, path, overwrite);
            return path;
        } finally {
            File.Delete(temp);
        }
    }

    private Uri PageUri(BulkFileKind kind)
        => new(this._options.BaseAddress, kind == BulkFileKind.All ? "download/zenken/index.html" : "download/sabun/index.html");

    private HttpRequestMessage DownloadRequest(BulkFileLink link) => new(HttpMethod.Post, this.PageUri(link.Kind)) {
        Content = new FormUrlEncodedContent([
            new(TokenName, this._tokens[link.Kind]),
            new("event", "download"),
            new("selDlFileNo", link.FileNumber.ToString(CultureInfo.InvariantCulture)),
        ]),
    };

    // ---- 通信 ----

    private async Task<T> WithRetryAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct) {
        for (var attempt = 1; ; attempt++) {
            TimeSpan delay;
            try {
                return await action(ct).ConfigureAwait(false);
            } catch (BulkFileDownloadException ex) when (ex.IsTransient && attempt <= this._options.MaxRetries) {
                delay = this._options.RetryDelay * Math.Pow(2, attempt - 1);
                this._options.Retrying?.Invoke(new HoujinBangouRetry(attempt, this._options.MaxRetries, delay, ex));
            }

            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    private async Task<T> SendAsync<T>(
        Func<HttpRequestMessage> createRequest, Func<HttpResponseMessage, IdleTimeout, Task<T>> read, CancellationToken ct) {
        using var idle = new IdleTimeout(this._options.Timeout, ct);
        try {
            using var request = createRequest();
            using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                throw StatusError(response.StatusCode);
            }

            return await read(response, idle).ConfigureAwait(false);
        } catch (Exception ex) when (ex is HttpRequestException or HttpIOException) {
            throw new BulkFileDownloadException($"法人番号公表サイトとの通信に失敗しました（{ex.Message}）。", innerException: ex) { IsTransient = true };
        } catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) {
            throw new BulkFileDownloadException("法人番号公表サイトから時間内に応答がありませんでした。", innerException: ex) { IsTransient = true };
        }
    }

    private static BulkFileDownloadException StatusError(HttpStatusCode status) {
        var detail = (int)status switch {
            403 or 429 => "アクセスが制限されている可能性があります。時間をおいてからやり直してください。",
            >= 500 => "サイト側で障害が発生しているか、メンテナンス中の可能性があります。",
            _ => "ダウンロードページの場所が変わった可能性があります。",
        };
        return new BulkFileDownloadException($"法人番号公表サイトがエラーを返しました (HTTP {(int)status}): {detail}", status) {
            IsTransient = (int)status >= 500,
        };
    }

    private static async Task<string> ReadPageAsync(HttpResponseMessage response, IdleTimeout idle)
        => Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(idle.Token).ConfigureAwait(false));

    private static async Task<string> SaveAsync(HttpResponseMessage response, BulkFileLink link, string path, IdleTimeout idle) {
        // 中身を受け取る前に、頼んだファイルかを名前で確かめる
        var name = GetFileName(response, link);
        await using var body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buffer = new byte[1 << 16];
        int n;
        while ((n = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false)) > 0) {
            idle.Reset();
            await file.WriteAsync(buffer.AsMemory(0, n), idle.Token).ConfigureAwait(false);
        }

        return name;
    }

    private static string GetFileName(HttpResponseMessage response, BulkFileLink link) {
        // 実際の値は「attachment; filename*=utf-8'jp'diff_20261225.zip」
        var header = response.Content.Headers.TryGetValues("Content-Disposition", out var values) ? string.Join(";", values) : "";
        var m = FileNamePattern().Match(header);
        if (!m.Success) {
            throw PageChanged("ファイルの代わりに別の内容が返ってきました");
        }

        var name = m.Groups["name"].Value;
        // 名前は一括ファイルの形（英数字と _）だけを受け付けるので、フォルダの外を指すことはない
        var parsed = BulkFileName.TryParse(name);
        if (parsed is null || parsed.Path != Path.GetFileName(name) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || parsed.Kind != link.Kind || parsed.Date != link.Date || parsed.Part != link.Part || parsed.Area?[..2] != link.AreaCode) {
            throw PageChanged($"頼んだものと違うファイルが返ってきました: {name}");
        }

        return name;
    }

    private static async Task VerifySignatureAsync(string path, string name, CancellationToken ct) {
        IReadOnlyList<SignatureCheck> checks;
        try {
            checks = await BulkFileSignature.VerifyZipAsync(path, ct).ConfigureAwait(false);
        } catch (InvalidDataException ex) {
            throw new BulkFileDownloadException($"ダウンロードした {name} は zip として読めません。もう一度実行してください。", innerException: ex);
        }

        if (checks.Count == 0 || checks.Any(c => c.Status != SignatureStatus.Valid)) {
            throw new BulkFileDownloadException($"ダウンロードした {name} の署名を確かめられなかったので、保存しませんでした。");
        }
    }

    // ---- ページの読み取り ----

    private static BulkFileDownloadException PageChanged(string what)
        => new($"{what}。ダウンロードページの作りが変わった可能性があります。");

    internal static string ParseToken(string html) {
        var m = TokenPattern().Match(html);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : throw PageChanged("ダウンロード用のフォームが見つかりません");
    }

    /// <summary>ページから、指定した形式のファイルの一覧を読む。読めないリンクが 1 つでもあれば例外にする（抜けに気付けるように）。</summary>
    internal static IReadOnlyList<BulkFileLink> ParseLinks(string html, BulkFileKind kind, BulkFileFormat format) {
        var id = format switch {
            BulkFileFormat.CsvUnicode => "csv-unicode",
            BulkFileFormat.CsvShiftJis => "csv-sjis",
            BulkFileFormat.XmlUnicode => "xml-unicode",
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
        var start = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        if (start < 0) {
            throw PageChanged("ファイルの一覧が見つかりません");
        }

        var end = html.IndexOf("<h2", start, StringComparison.Ordinal);
        var section = end < 0 ? html[start..] : html[start..end];

        // 日付・地域・リンクを前から順に読み、リンクには直前の日付と地域を付ける
        var links = new List<BulkFileLink>();
        DateOnly? date = null;
        string? area = null;
        foreach (Match m in ItemPattern().Matches(section)) {
            if (m.Groups["year"].Success) {
                date = ParseDate(m);
            } else if (m.Groups["area"].Success) {
                area = AreaCode(m.Groups["area"].Value);
            } else {
                links.Add(new BulkFileLink {
                    Kind = kind,
                    Date = date ?? throw PageChanged("ファイルの日付が読めません"),
                    Format = format,
                    AreaCode = kind == BulkFileKind.All ? area ?? throw PageChanged("ファイルの地域が読めません") : null,
                    Part = m.Groups["part"].Success ? int.Parse(m.Groups["part"].Value, CultureInfo.InvariantCulture) : null,
                    FileNumber = int.Parse(m.Groups["no"].Value, CultureInfo.InvariantCulture),
                    Size = m.Groups["size"].Value,
                });
            }
        }

        if (links.Count == 0 || links.Count != section.Split("doDownload(").Length - 1) {
            throw PageChanged("ファイルの一覧を読み取れません");
        }

        return links;
    }

    private static DateOnly ParseDate(Match m) {
        var year = m.Groups["year"].Value is "元" ? 1 : int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture);
        var text = $"{2018 + year}-{m.Groups["month"].Value}-{m.Groups["day"].Value}";
        return DateOnly.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw PageChanged($"ファイルの日付が読めません: {m.Value}");
    }

    private static string AreaCode(string name) {
        var index = name == "国外" ? 99 : Array.IndexOf(Prefectures, name);
        return index >= 0 ? index.ToString("00", CultureInfo.InvariantCulture) : throw PageChanged($"知らない地域があります: {name}");
    }

    [GeneratedRegex(@"filename\*?=(?:utf-8'[^']*')?""?(?<name>[^"";]+)""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileNamePattern();

    [GeneratedRegex(@"name=""jp\.go\.nta\.houjin_bangou\.framework\.web\.common\.CNSFWTokenProcessor\.request\.token""\s+value=""([^""]+)""")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(
        @"令和(?<year>[0-9]{1,2}|元)年(?<month>[0-9]{1,2})月(?<day>[0-9]{1,2})日"
        + @"|<dt[^>]*>\s*(?<area>[^<\s]+)\s*</dt>"
        + @"|doDownload\((?<no>[0-9]{1,9})\);?"">\s*(?:分割(?<part>[0-9]{1,2})\s*)?zip\s*(?<size>[^<\s]+)\s*</a>")]
    private static partial Regex ItemPattern();

    /// <summary>データが届くたびに数え直すタイムアウト。大きなファイルでも、受信が続いているあいだは止めない。</summary>
    private sealed class IdleTimeout : IDisposable {
        private readonly TimeSpan _timeout;
        private readonly CancellationTokenSource _cts;

        public IdleTimeout(TimeSpan timeout, CancellationToken ct) {
            this._timeout = timeout;
            this._cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            this.Reset();
        }

        public CancellationToken Token => this._cts.Token;

        public void Reset() => this._cts.CancelAfter(this._timeout);

        public void Dispose() => this._cts.Dispose();
    }
}
