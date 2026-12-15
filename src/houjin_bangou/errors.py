"""例外。"""

from __future__ import annotations


class HoujinBangouFormatError(ValueError):
    """応答 XML や一括ファイルの形式が想定と違う（C# 版の FormatException に相当）。"""


_STATUS_DETAIL = {
    403: "アクセスが制限されています。短時間に多数のリクエストを送っていないか確認してください。",
    404: "アプリケーションIDが登録されていないか、無効です。",
    500: "法人番号公表サイト側で障害が発生している可能性があります。",
}


class HoujinBangouApiError(Exception):
    """Web-API がエラーを返したときの例外（C# 版 HoujinBangouApiException に相当）。

    メッセージや属性にはアプリケーションID を含めない。
    """

    def __init__(self, status_code: int, error_code: str | None, api_message: str | None) -> None:
        self.status_code = status_code
        """HTTP ステータスコード（400, 403, 404, 500 など）。"""
        self.error_code = error_code
        """API のエラーコード（例: "041"）。HTTP 400 のときに設定される。"""
        self.api_message = api_message
        """API が返したエラーメッセージ（日本語）。"""
        if error_code is not None:
            message = f"法人番号Web-APIがエラーを返しました (HTTP {status_code}, コード {error_code}): {api_message}"
        else:
            detail = _STATUS_DETAIL.get(status_code, api_message)
            message = f"法人番号Web-APIがエラーを返しました (HTTP {status_code}): {detail}"
        super().__init__(message)
