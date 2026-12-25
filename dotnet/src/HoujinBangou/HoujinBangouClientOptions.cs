namespace HoujinBangou;

/// <summary><see cref="HoujinBangouClient"/> の設定。</summary>
public sealed class HoujinBangouClientOptions {
    /// <summary>アプリケーションIDを読む環境変数名の既定値。</summary>
    public const string DefaultEnvironmentVariable = "HOUJIN_BANGOU_APP_ID";

    /// <summary>Web-API のベース URL。</summary>
    public static readonly Uri DefaultBaseAddress = new("https://api.houjin-bangou.nta.go.jp/");

    /// <summary>
    /// アプリケーションID（国税庁から発行される 13 桁の英数字）。
    /// ソースコードや設定ファイルに書かず、環境変数などから渡すこと。
    /// </summary>
    public required string ApplicationId { get; init; }

    /// <summary>Web-API のベース URL（テスト用に差し替え可能）。</summary>
    public Uri BaseAddress { get; init; } = DefaultBaseAddress;

    /// <summary>API バージョン（URL の先頭パス）。既定は 4。</summary>
    public int ApiVersion { get; init; } = 4;

    /// <summary>分割ファイルを続けて取得するときのリクエスト間隔。既定は 0。</summary>
    public TimeSpan DivisionRequestInterval { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// 一時的な失敗のときに再試行する回数の上限（リクエスト 1 回あたり）。既定は 3。0 なら再試行しない。
    /// 再試行するのは、接続の失敗・切断・タイムアウトと HTTP 5xx だけ。
    /// アクセス制限（HTTP 403）や条件の誤り（HTTP 400）などは、繰り返しても直らないので再試行しない。
    /// </summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>
    /// 最初の再試行までの待ち時間。既定は 2 秒。2 回目からは倍に延ばす（2 秒、4 秒、8 秒）。
    /// <see cref="DivisionRequestInterval"/> のほうが長ければ、そちらを使う。
    /// </summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>再試行の前（待ち始める前）に呼ばれる。ログや画面への表示に使う。</summary>
    public Action<HoujinBangouRetry>? Retrying { get; init; }

    /// <summary>
    /// 環境変数からアプリケーションIDを読んで設定を作る。
    /// 環境変数が未設定または空なら <see cref="InvalidOperationException"/>。
    /// </summary>
    public static HoujinBangouClientOptions FromEnvironment(string variable = DefaultEnvironmentVariable) {
        var id = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(id)) {
            throw new InvalidOperationException($"環境変数 {variable} にアプリケーションIDが設定されていません。");
        }

        return new HoujinBangouClientOptions { ApplicationId = id.Trim() };
    }
}

/// <summary>これから行う再試行の内容。</summary>
/// <param name="Attempt">何回目の再試行か（1 から）。</param>
/// <param name="MaxRetries">再試行の回数の上限。</param>
/// <param name="Delay">再試行までの待ち時間。</param>
/// <param name="Exception">再試行の原因になった例外。</param>
public sealed record HoujinBangouRetry(int Attempt, int MaxRetries, TimeSpan Delay, Exception Exception);
