"""Web-API のコード値と名称の対応表（Web-API 機能仕様 Ver.4 より）。"""

from __future__ import annotations

from enum import IntEnum
from types import MappingProxyType


class CorporationCategory(IntEnum):
    """検索条件の法人種別（kind パラメータ。最大 4 件まで指定可能）。"""

    NATIONAL_ORGAN = 1
    """01: 国の機関。"""
    LOCAL_GOVERNMENT = 2
    """02: 地方公共団体。"""
    REGISTERED_CORPORATION = 3
    """03: 設立登記法人。"""
    OTHER = 4
    """04: 外国会社等・その他。"""

    @property
    def code(self) -> str:
        """API に送る 2 桁のコード（"01"〜"04"）。"""
        return f"{self.value:02d}"


#: 処理区分（process）。
PROCESS = MappingProxyType(
    {
        "01": "新規",
        "11": "商号又は名称の変更",
        "12": "国内所在地の変更",
        "13": "国外所在地の変更",
        "21": "登記記録の閉鎖等",
        "22": "登記記録の復活等",
        "71": "吸収合併",
        "72": "吸収合併無効",
        "81": "商号の登記の抹消",
        "99": "削除",
    }
)

#: 法人種別（kind）。
KIND = MappingProxyType(
    {
        "101": "国の機関",
        "201": "地方公共団体",
        "301": "株式会社",
        "302": "有限会社",
        "303": "合名会社",
        "304": "合資会社",
        "305": "合同会社",
        "399": "その他の設立登記法人",
        "401": "外国会社等",
        "499": "その他",
    }
)

#: 登記記録の閉鎖等の事由（closeCause）。
CLOSE_CAUSE = MappingProxyType(
    {
        "01": "清算の結了等",
        "11": "合併による解散等",
        "21": "登記官による閉鎖",
        "31": "その他の清算の結了等",
    }
)

_CATEGORY_BY_FIRST_DIGIT = {
    "1": CorporationCategory.NATIONAL_ORGAN,
    "2": CorporationCategory.LOCAL_GOVERNMENT,
    "3": CorporationCategory.REGISTERED_CORPORATION,
    "4": CorporationCategory.OTHER,
}


def get_category(kind: str | None) -> CorporationCategory | None:
    """法人種別（kind、3 桁）を検索条件の区分（01〜04）に対応させる。該当しなければ None。

    1xx 国の機関、2xx 地方公共団体、3xx 設立登記法人、4xx 外国会社等・その他。
    """
    if kind is None or len(kind) != 3:
        return None
    return _CATEGORY_BY_FIRST_DIGIT.get(kind[0])
