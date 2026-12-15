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
