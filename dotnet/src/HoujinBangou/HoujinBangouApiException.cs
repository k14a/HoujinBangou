using System.Net;

namespace HoujinBangou;

/// <summary>
/// Web-API がエラーを返したときの例外。
/// メッセージやプロパティにはアプリケーションIDを含めない。
/// </summary>
public sealed class HoujinBangouApiException : Exception {
    /// <summary>HTTP ステータスコード（400, 403, 404, 500 など）。</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>API が返したエラーの一覧。1 回の応答に複数入ることがある。HTTP 400 以外では空。</summary>
    public IReadOnlyList<HoujinBangouApiErrorDetail> Errors { get; }

    /// <summary>API のエラーコード（例: "041"）。HTTP 400 のときに設定される。複数あるときは最初のもの。</summary>
    public string? ErrorCode { get; }

    /// <summary>API が返したエラーメッセージ（日本語）。複数あるときは最初のもの。</summary>
    public string? ApiMessage { get; }

    /// <summary>例外を作成する。</summary>
    public HoujinBangouApiException(HttpStatusCode statusCode, string? errorCode, string? apiMessage)
        : base(BuildMessage(statusCode, errorCode, apiMessage)) {
        this.StatusCode = statusCode;
        this.Errors = errorCode is null ? [] : [new(errorCode, apiMessage ?? "")];
        this.ErrorCode = errorCode;
        this.ApiMessage = apiMessage;
    }

    /// <summary>API が返した 1 件以上のエラーから例外を作成する。</summary>
    public HoujinBangouApiException(HttpStatusCode statusCode, IReadOnlyList<HoujinBangouApiErrorDetail> errors)
        : base(BuildMessage(statusCode, errors)) {
        this.StatusCode = statusCode;
        this.Errors = errors;
        this.ErrorCode = errors[0].Code;
        this.ApiMessage = errors[0].Message;
    }

    private static string BuildMessage(HttpStatusCode statusCode, IReadOnlyList<HoujinBangouApiErrorDetail> errors) {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0) {
            throw new ArgumentException("エラーを 1 件以上指定してください。", nameof(errors));
        }

        if (errors.Count == 1) {
            return BuildMessage(statusCode, errors[0].Code, errors[0].Message);
        }

        var details = string.Join(" / ", errors.Select(e => $"{e.Code} {e.Message}"));
        return $"法人番号Web-APIがエラーを返しました (HTTP {(int)statusCode}, {errors.Count} 件): {details}";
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

/// <summary>Web-API が返したエラー 1 件。</summary>
/// <param name="Code">エラーコード（例: "041"）。</param>
/// <param name="Message">エラーメッセージ（日本語）。</param>
public sealed record HoujinBangouApiErrorDetail(string Code, string Message);
