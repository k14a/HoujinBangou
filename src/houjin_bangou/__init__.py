"""国税庁 法人番号システム Web-API (Ver.4) と一括ダウンロードファイルを扱うライブラリ。

C# 版 HoujinBangou（https://github.com/k14a/HoujinBangou）の Python 移植。
"""

from houjin_bangou.bulk_file import CsvEncoding, read_csv, read_file, read_xml
from houjin_bangou.changes import CorporationChange, group_changes
from houjin_bangou.client import AsyncHoujinBangouClient, HoujinBangouClient, app_id_from_env
from houjin_bangou.codes import CLOSE_CAUSE, KIND, PROCESS, CorporationCategory, get_category
from houjin_bangou.constants import APP_ID_ENVIRONMENT_VARIABLE, ATTRIBUTION
from houjin_bangou.corporate_number import compute_check_digit, is_valid
from houjin_bangou.errors import HoujinBangouApiError, HoujinBangouFormatError
from houjin_bangou.models import Corporation, CorporationsResponse
from houjin_bangou.queries import DiffQuery, NameQuery, NameSearchMode, NameSearchTarget
from houjin_bangou.xml_parser import parse_response

__version__ = "0.1.0"

__all__ = [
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
    "HoujinBangouApiError",
    "HoujinBangouClient",
    "HoujinBangouFormatError",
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
