"""国税庁 法人番号システム Web-API (Ver.4) と一括ダウンロードファイルを扱うライブラリ。

C# 版 HoujinBangou（https://github.com/k14a/HoujinBangou）の Python 移植。
"""

from houjin_bangou.bulk_file import CsvEncoding, check_file_format, read_csv, read_file, read_xml
from houjin_bangou.bulk_files import (
    DIFF_RETENTION_DAYS,
    BulkFileKind,
    BulkFileName,
    BulkFileVerification,
    DiffCoverageResult,
    check_diff_coverage,
    diff_provided_dates,
    get_holidays,
    is_diff_provided_on,
    is_holiday,
    oldest_available_diff,
    verify_bulk_file,
)
from houjin_bangou.changes import CorporationChange, group_changes
from houjin_bangou.client import AsyncHoujinBangouClient, HoujinBangouClient, HoujinBangouRetry, app_id_from_env
from houjin_bangou.codes import CLOSE_CAUSE, KIND, PROCESS, CorporationCategory, get_category
from houjin_bangou.comparison import DiffFileComparisonResult, compare_diff_file
from houjin_bangou.constants import APP_ID_ENVIRONMENT_VARIABLE, ATTRIBUTION
from houjin_bangou.corporate_number import compute_check_digit, is_valid
from houjin_bangou.downloader import BulkFileDownloader, BulkFileDownloadError, BulkFileFormat, BulkFileLink
from houjin_bangou.errors import (
    BulkFileErrorReason,
    BulkFileFormatError,
    HoujinBangouApiError,
    HoujinBangouApiErrorDetail,
    HoujinBangouFormatError,
)
from houjin_bangou.models import Corporation, CorporationsResponse
from houjin_bangou.queries import MAX_DIFF_PERIOD_DAYS, DiffQuery, NameQuery, NameSearchMode, NameSearchTarget
from houjin_bangou.signature import (
    PUBLIC_KEY_FINGERPRINT,
    SignatureCheck,
    SignatureStatus,
    verify_file_signatures,
    verify_signature,
)
from houjin_bangou.xml_parser import parse_response

__version__ = "0.1.0"

__all__ = [
    "verify_signature",
    "verify_file_signatures",
    "SignatureStatus",
    "SignatureCheck",
    "PUBLIC_KEY_FINGERPRINT",
    "verify_bulk_file",
    "is_holiday",
    "is_diff_provided_on",
    "get_holidays",
    "diff_provided_dates",
    "check_diff_coverage",
    "DiffCoverageResult",
    "DiffFileComparisonResult",
    "compare_diff_file",
    "BulkFileErrorReason",
    "BulkFileFormatError",
    "BulkFileVerification",
    "check_file_format",
    "BulkFileName",
    "BulkFileDownloader",
    "BulkFileDownloadError",
    "BulkFileFormat",
    "BulkFileLink",
    "oldest_available_diff",
    "BulkFileKind",
    "DIFF_RETENTION_DAYS",
    "APP_ID_ENVIRONMENT_VARIABLE",
    "ATTRIBUTION",
    "CLOSE_CAUSE",
    "KIND",
    "PROCESS",
    "AsyncHoujinBangouClient",
    "Corporation",
    "CorporationChange",
    "CorporationCategory",
    "CorporationsResponse",
    "CsvEncoding",
    "DiffQuery",
    "MAX_DIFF_PERIOD_DAYS",
    "HoujinBangouApiError",
    "HoujinBangouApiErrorDetail",
    "HoujinBangouClient",
    "HoujinBangouFormatError",
    "HoujinBangouRetry",
    "NameQuery",
    "NameSearchMode",
    "NameSearchTarget",
    "__version__",
    "app_id_from_env",
    "compute_check_digit",
    "get_category",
    "group_changes",
    "is_valid",
    "parse_response",
    "read_csv",
    "read_file",
    "read_xml",
]
