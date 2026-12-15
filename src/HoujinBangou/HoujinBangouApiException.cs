using System.Net;

namespace HoujinBangou;

/// <summary>
/// Web-API がエラーを返したときの例外。
/// メッセージやプロパティにはアプリケーションIDを含めない。
/// </summary>
public sealed class HoujinBangouApiException : Exception {
    /// <summary>HTTP ステータスコード（400, 403, 404, 500 など）。</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>API のエラーコード（例: "041"）。HTTP 400 のときに設定される。</summary>
    public string? ErrorCode { get; }

    /// <summary>API が返したエラーメッセージ（日本語）。</summary>
    public string? ApiMessage { get; }

    /// <summary>例外を作成する。</summary>
    public HoujinBangouApiException(HttpStatusCode statusCode, string? errorCode, string? apiMessage)
        : base(BuildMessage(statusCode, errorCode, apiMessage)) {
        this.StatusCode = statusCode;
        this.ErrorCode = errorCode;
        this.ApiMessage = apiMessage;
    }

    private static string BuildMessage(HttpStatusCode statusCode, string? errorCode, string? apiMessage) {
        var status = (int)statusCode;
        if (errorCode is not null) {
            return $"法人番号Web-APIがエラーを返しました (HTTP {status}, コード {errorCode}): {apiMessage}";
        }

        var detail = status switch {
            403 => "アクセスが制限されています。短時間に多数のリクエストを送っていないか確認してください。",
            404 => "アプリケーションIDが登録されていないか、無効です。",
            500 => "法人番号公表サイト側で障害が発生している可能性があります。",
            _ => apiMessage,
        };
        return $"法人番号Web-APIがエラーを返しました (HTTP {status}): {detail}";
    }
}
