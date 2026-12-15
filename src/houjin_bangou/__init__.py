"""国税庁 法人番号システム Web-API (Ver.4) と一括ダウンロードファイルを扱うライブラリ。

C# 版 HoujinBangou（https://github.com/k14a/HoujinBangou）の Python 移植。
"""

from houjin_bangou.bulk_file import CsvEncoding, read_csv, read_file, read_xml
from houjin_bangou.codes import CLOSE_CAUSE, KIND, PROCESS, CorporationCategory, get_category
from houjin_bangou.corporate_number import compute_check_digit, is_valid
from houjin_bangou.errors import HoujinBangouFormatError
from houjin_bangou.models import Corporation, CorporationsResponse
from houjin_bangou.xml_parser import parse_response

__version__ = "0.1.0"

#: Web-API 利用規約 第6条で、サービス内に明示することが求められる文言。
ATTRIBUTION = (
    "このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、"
    "サービスの内容は国税庁によって保証されたものではない"
)

#: アプリケーションID を読む環境変数の名前。
APP_ID_ENVIRONMENT_VARIABLE = "HOUJIN_BANGOU_APP_ID"

__all__ = [
    "APP_ID_ENVIRONMENT_VARIABLE",
    "ATTRIBUTION",
    "CLOSE_CAUSE",
    "KIND",
    "PROCESS",
    "Corporation",
    "CorporationCategory",
    "CorporationsResponse",
    "CsvEncoding",
    "HoujinBangouFormatError",
    "__version__",
    "compute_check_digit",
    "get_category",
    "is_valid",
    "parse_response",
    "read_csv",
    "read_file",
    "read_xml",
]
