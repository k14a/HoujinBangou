using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;

namespace HoujinBangou;

/// <summary>
/// 国税庁 法人番号システム Web-API (Ver.4) のクライアント。応答は XML (type=12) で受け取る。
/// </summary>
public sealed class HoujinBangouClient : IDisposable {
    /// <summary>一度に指定できる法人番号の最大件数。</summary>
    public const int MaxNumbersPerRequest = 10;

    /// <summary>一度に指定できる法人種別の最大件数。</summary>
    public const int MaxKinds = 4;

    /// <summary>
    /// 利用規約第6条で表示が求められる取得元明示の文言。
    /// このライブラリを使ったサービスを公開する場合は、サービス内の適宜の場所に表示すること。
    /// （文言は2026-09-24施行の利用規約の要約から転記。原本で一字一句の確認が必要）
    /// </summary>
    public const string Attribution =
        "このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない";

    private const string XmlResponseType = "12";

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly HoujinBangouClientOptions _options;

    /// <summary>既存の <see cref="HttpClient"/> を使うクライアントを作る（破棄は呼び出し側の責任）。</summary>
    public HoujinBangouClient(HttpClient httpClient, HoujinBangouClientOptions options) {
        this._http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this._options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.ApplicationId)) {
            throw new ArgumentException("アプリケーションIDが空です。", nameof(options));
        }

        if (options.MaxRetries < 0) {
            throw new ArgumentException("再試行の回数は 0 以上を指定してください。", nameof(options));
        }

        if (options.RetryDelay < TimeSpan.Zero) {
            throw new ArgumentException("再試行までの待ち時間は 0 以上を指定してください。", nameof(options));
        }
    }

    /// <summary>内部で <see cref="HttpClient"/> を作るクライアントを作る。</summary>
    public HoujinBangouClient(HoujinBangouClientOptions options)
        : this(new HttpClient(), options) {
        this._ownsHttpClient = true;
    }

    /// <summary>法人番号を指定して取得する（/num）。最大 10 件。</summary>
    /// <param name="corporateNumbers">13 桁の法人番号。</param>
    /// <param name="includeHistory">変更履歴を含めるか（history=1）。</param>
    /// <param name="cancellationToken">キャンセル。</param>
    public Task<CorporationsResponse> GetByNumberAsync(
        IEnumerable<string> corporateNumbers,
        bool includeHistory = false,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(corporateNumbers);
        var numbers = corporateNumbers.Select(n => n?.Trim() ?? "").ToList();
        if (numbers.Count == 0) {
            throw new ArgumentException("法人番号を 1 件以上指定してください。", nameof(corporateNumbers));
        }

        if (numbers.Count > MaxNumbersPerRequest) {
            throw new ArgumentException($"法人番号は {MaxNumbersPerRequest} 件以内で指定してください。", nameof(corporateNumbers));
        }

        foreach (var n in numbers) {
            if (n.Length != 13 || !n.All(char.IsAsciiDigit)) {
                throw new ArgumentException($"法人番号は 13 桁の半角数字で指定してください: {n}", nameof(corporateNumbers));
            }
        }

        var query = new QueryBuilder()
            .Add("number", string.Join(",", numbers))
            .Add("history", includeHistory ? "1" : "0");
        return this.SendAsync("num", query, cancellationToken);
    }

    /// <summary>法人番号を 1 件指定して取得する（/num）。</summary>
    public Task<CorporationsResponse> GetByNumberAsync(
        string corporateNumber,
        bool includeHistory = false,
        CancellationToken cancellationToken = default)
        => this.GetByNumberAsync([corporateNumber], includeHistory, cancellationToken);

    /// <summary>取得期間を指定して取得する（/diff）。分割ファイルのうち <see cref="DiffQuery.Divide"/> 番目だけを返す。</summary>
    public Task<CorporationsResponse> GetDiffAsync(DiffQuery query, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To) {
            throw new ArgumentException("取得期間開始日は終了日以前を指定してください。", nameof(query));
        }

        var days = query.To.DayNumber - query.From.DayNumber + 1;
        if (days > DiffQuery.MaxPeriodDays) {
            var last = query.From.AddDays(DiffQuery.MaxPeriodDays - 1);
            throw new ArgumentException(
                $"取得期間は開始日と終了日を含めて {DiffQuery.MaxPeriodDays} 日以内で指定してください（指定は {days} 日間。"
                + $"開始日が {FormatDate(query.From)} なら終了日は {FormatDate(last)} まで）。"
                + "変更の内容を調べるときは、期間を分けて取得してください。"
                + "最新の状態だけが必要なときは、国税庁の全件データ（zip）を使ってください。",
                nameof(query));
        }

        ValidateDivide(query.Divide, nameof(query));

        var q = new QueryBuilder()
            .Add("from", FormatDate(query.From))
            .Add("to", FormatDate(query.To))
            .AddIfNotEmpty("address", query.Address)
            .AddIfNotEmpty("kind", FormatKinds(query.Kinds, nameof(query)))
            .Add("divide", query.Divide.ToString(CultureInfo.InvariantCulture));
        return this.SendAsync("diff", q, cancellationToken);
    }

    /// <summary>法人名を指定して検索する（/name）。分割ファイルのうち <see cref="NameQuery.Divide"/> 番目だけを返す。</summary>
    public Task<CorporationsResponse> SearchByNameAsync(NameQuery query, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(query);
        if (string.IsNullOrWhiteSpace(query.Name)) {
            throw new ArgumentException("商号又は名称を指定してください。", nameof(query));
        }

        if (query.AssignedFrom is { } f && query.AssignedTo is { } t && f > t) {
            throw new ArgumentException("法人番号指定年月日の開始日は終了日以前を指定してください。", nameof(query));
        }

        ValidateDivide(query.Divide, nameof(query));

        var q = new QueryBuilder()
            .Add("name", query.Name)
            .AddIfNotEmpty("mode", query.Mode is { } m ? ((int)m).ToString(CultureInfo.InvariantCulture) : null)
            .AddIfNotEmpty("target", query.Target is { } tg ? ((int)tg).ToString(CultureInfo.InvariantCulture) : null)
            .AddIfNotEmpty("address", query.Address)
            .AddIfNotEmpty("kind", FormatKinds(query.Kinds, nameof(query)))
            .AddIfNotEmpty("change", query.IncludeHistory is { } h ? (h ? "1" : "0") : null)
            .AddIfNotEmpty("close", query.IncludeClosed is { } c ? (c ? "1" : "0") : null)
            .AddIfNotEmpty("from", query.AssignedFrom is { } af ? FormatDate(af) : null)
            .AddIfNotEmpty("to", query.AssignedTo is { } at ? FormatDate(at) : null)
            .Add("divide", query.Divide.ToString(CultureInfo.InvariantCulture));
        return this.SendAsync("name", q, cancellationToken);
    }

    /// <summary>取得期間指定の結果を、分割ファイルを順に取得しながらすべて列挙する。</summary>
    public IAsyncEnumerable<Corporation> GetAllDiffAsync(DiffQuery query, CancellationToken cancellationToken = default)
        => this.EnumerateAllAsync(query.Divide, d => this.GetDiffAsync(query with { Divide = d }, cancellationToken), cancellationToken);

    /// <summary>法人名指定の結果を、分割ファイルを順に取得しながらすべて列挙する。</summary>
    public IAsyncEnumerable<Corporation> SearchAllByNameAsync(NameQuery query, CancellationToken cancellationToken = default)
        => this.EnumerateAllAsync(query.Divide, d => this.SearchByNameAsync(query with { Divide = d }, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public void Dispose() {
        if (this._ownsHttpClient) {
            this._http.Dispose();
        }
    }

    private async IAsyncEnumerable<Corporation> EnumerateAllAsync(
        int startDivide,
        Func<int, Task<CorporationsResponse>> fetch,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var divide = startDivide;
        while (true) {
            var response = await fetch(divide).ConfigureAwait(false);
            foreach (var c in response.Corporations) {
                yield return c;
            }

            if (!response.HasNextDivision) {
                yield break;
            }

            divide = response.DivideNumber + 1;
            if (this._options.DivisionRequestInterval > TimeSpan.Zero) {
                await Task.Delay(this._options.DivisionRequestInterval, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<CorporationsResponse> SendAsync(string endpoint, QueryBuilder query, CancellationToken cancellationToken) {
        var uri = this.BuildUri(endpoint, query);
        for (var attempt = 1; ; attempt++) {
            TimeSpan delay;
            try {
                return await this.SendOnceAsync(uri, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) when (attempt <= this._options.MaxRetries && IsTransient(ex, cancellationToken)) {
                delay = this.GetRetryDelay(attempt);
                this._options.Retrying?.Invoke(new HoujinBangouRetry(attempt, this._options.MaxRetries, delay, ex));
            }

            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 時間をおけば直る可能性がある失敗か。HTTP 403 は短時間の大量アクセスによる制限なので、再試行で悪化させないように除く。
    /// </summary>
    private static bool IsTransient(Exception ex, CancellationToken cancellationToken) => ex switch {
        HoujinBangouApiException api => (int)api.StatusCode >= 500,
        HttpRequestException => true,
        // HttpClient.Timeout による中断（呼び出し側のキャンセルは除く）
        TaskCanceledException { InnerException: TimeoutException } => !cancellationToken.IsCancellationRequested,
        _ => false,
    };

    internal TimeSpan GetRetryDelay(int attempt) {
        var delay = this._options.RetryDelay * Math.Pow(2, attempt - 1);
        return delay > this._options.DivisionRequestInterval ? delay : this._options.DivisionRequestInterval;
    }

    private async Task<CorporationsResponse> SendOnceAsync(Uri uri, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        // 本文まで読み終えてから返す。途中で切れたときもタイムアウトしたときも、ここで例外になり再試行できる
        using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode) {
            throw await CreateApiExceptionAsync(response, cancellationToken).ConfigureAwait(false);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await CorporationXmlParser.ParseAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    internal Uri BuildUri(string endpoint, QueryBuilder query) {
        var full = new QueryBuilder()
            .Add("id", this._options.ApplicationId)
            .AddRange(query)
            .Add("type", XmlResponseType);
        var path = $"{this._options.ApiVersion.ToString(CultureInfo.InvariantCulture)}/{endpoint}?{full}";
        return new Uri(this._options.BaseAddress, path);
    }

    /// <summary>
    /// エラー応答を例外にする。HTTP 400 の本文は「コード,メッセージ」の行が 1 つ以上並ぶ CSV
    /// （ヘッダー行なし・引用符なし・UTF-8・改行は LF。2026-12-25 に実際の API で確認）。
    /// 404 などの本文は HTML なので、CSV として読めなければ本文をそのままメッセージにする。
    /// 不正な UTF-8 なら念のため Shift_JIS とみなす。
    /// </summary>
    internal static async Task<HoujinBangouApiException> CreateApiExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken) {
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var body = DecodeErrorBody(bytes).Trim();
        var errors = ParseErrorBody(body);
        if (errors.Count > 0) {
            return new HoujinBangouApiException(response.StatusCode, errors);
        }

        // HTML のエラーページ等は長すぎるので切り詰める
        var message = body.Length == 0 ? null : body.Length > 200 ? body[..200] + "…" : body;
        return new HoujinBangouApiException(response.StatusCode, null, message);
    }

    /// <summary>「コード,メッセージ」の行を読む。1 行目がその形でなければ空を返す。</summary>
    internal static IReadOnlyList<HoujinBangouApiErrorDetail> ParseErrorBody(string body) {
        var errors = new List<HoujinBangouApiErrorDetail>();
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var comma = line.IndexOf(',');
            var code = comma > 0 ? line[..comma].Trim().Trim('"') : "";
            if (code.Length is >= 3 and <= 4 && code.All(char.IsAsciiDigit)) {
                errors.Add(new(code, line[(comma + 1)..].Trim().Trim('"')));
            } else if (errors.Count == 0) {
                return [];
            }
        }
        return errors;
    }

    private static string DecodeErrorBody(byte[] bytes) {
        try {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        } catch (DecoderFallbackException) {
            var sjis = CodePagesEncodingProvider.Instance.GetEncoding(932);
            return sjis is null ? Encoding.UTF8.GetString(bytes) : sjis.GetString(bytes);
        }
    }

    private static void ValidateDivide(int divide, string paramName) {
        if (divide < 1) {
            throw new ArgumentException("分割番号は 1 以上を指定してください。", paramName);
        }
    }

    private static string? FormatKinds(IReadOnlyCollection<CorporationCategory>? kinds, string paramName) {
        if (kinds is null || kinds.Count == 0) {
            return null;
        }

        if (kinds.Count > MaxKinds) {
            throw new ArgumentException($"法人種別は {MaxKinds} 件以内で指定してください。", paramName);
        }

        return string.Join(",", kinds.Select(k => ((int)k).ToString("00", CultureInfo.InvariantCulture)));
    }

    private static string FormatDate(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>クエリ文字列を組み立てる（値は UTF-8 で URL エンコード）。</summary>
internal sealed class QueryBuilder {
    private readonly List<KeyValuePair<string, string>> _items = [];

    public QueryBuilder Add(string key, string value) {
        this._items.Add(new(key, value));
        return this;
    }

    public QueryBuilder AddIfNotEmpty(string key, string? value)
        => string.IsNullOrEmpty(value) ? this : this.Add(key, value);

    public QueryBuilder AddRange(QueryBuilder other) {
        this._items.AddRange(other._items);
        return this;
    }

    public override string ToString()
        => string.Join("&", this._items.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
}
