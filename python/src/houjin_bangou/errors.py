"""例外。"""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from enum import Enum


class HoujinBangouFormatError(ValueError):
    """応答 XML や一括ファイルの形式が想定と違う（C# 版の FormatException に相当）。"""


class BulkFileErrorReason(Enum):
    """一括ファイルを読めなかった理由。"""

    NOT_BULK_FILE = "not_bulk_file"
    """一括ファイルではない（別の種類のファイル、一覧ファイル、別のソフトで保存し直したファイルなど）。"""
    CORRUPTED = "corrupted"
    """空、途中で切れている、または壊れている。"""


class BulkFileFormatError(HoujinBangouFormatError):
    """指定されたファイルが、国税庁の一括ファイルとして読めない（C# 版の CorporationFileFormatException に相当）。"""

    def __init__(self, message: str, reason: BulkFileErrorReason) -> None:
        super().__init__(message)
        self.reason = reason
        """読めなかった理由。"""


_STATUS_DETAIL = {
    403: "アクセスが制限されています。短時間に多数のリクエストを送っていないか確認してください。",
    404: "アプリケーションIDが登録されていないか、無効です。",
    500: "法人番号公表サイト側で障害が発生している可能性があります。",
}


@dataclass(frozen=True)
class HoujinBangouApiErrorDetail:
    """Web-API が返したエラー 1 件。"""

    code: str
    """エラーコード（例: "041"）。"""
    message: str
    """エラーメッセージ（日本語）。"""


class HoujinBangouApiError(Exception):
    """Web-API がエラーを返したときの例外（C# 版 HoujinBangouApiException に相当）。

    メッセージや属性にはアプリケーションID を含めない。
    """

    def __init__(
        self,
        status_code: int,
        error_code: str | None,
        api_message: str | None,
        errors: Sequence[HoujinBangouApiErrorDetail] | None = None,
    ) -> None:
        self.status_code = status_code
        """HTTP ステータスコード（400, 403, 404, 500 など）。"""
        self.error_code = error_code
        """API のエラーコード（例: "041"）。HTTP 400 のときに設定される。複数あるときは最初のもの。"""
        self.api_message = api_message
        """API が返したエラーメッセージ（日本語）。複数あるときは最初のもの。"""
        if errors is None:
            errors = [] if error_code is None else [HoujinBangouApiErrorDetail(error_code, api_message or "")]
        self.errors = tuple(errors)
        """API が返したエラーの一覧。1 回の応答に複数入ることがある。HTTP 400 以外では空。"""
        if len(self.errors) > 1:
            details = " / ".join(f"{e.code} {e.message}" for e in self.errors)
            message = f"法人番号Web-APIがエラーを返しました (HTTP {status_code}, {len(self.errors)} 件): {details}"
        elif error_code is not None:
            message = f"法人番号Web-APIがエラーを返しました (HTTP {status_code}, コード {error_code}): {api_message}"
        else:
            detail = _STATUS_DETAIL.get(status_code, api_message)
            message = f"法人番号Web-APIがエラーを返しました (HTTP {status_code}): {detail}"
        super().__init__(message)
