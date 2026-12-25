"""法人情報のデータ型。"""

from __future__ import annotations

from dataclasses import dataclass, fields
from datetime import date
from typing import Any


@dataclass(frozen=True, slots=True)
class Corporation:
    """法人情報 1 件（応答 XML の ``corporation`` 要素、一括ファイルの CSV 1 行）。

    属性の並びは Web-API Ver.4 の XML 要素の順番と同じ。属性名は XML 要素名を snake_case にしたもの。
    コード値は API の値（文字列）のまま保持する。意味は :mod:`houjin_bangou.codes` を参照。
    """

    sequence_number: int = 0
    """一連番号（分割された全ファイルを通した連番）。"""
    corporate_number: str = ""
    """法人番号（13 桁）。"""
    process: str = ""
    """処理区分（01 新規, 11 商号又は名称の変更 など）。"""
    correct: bool = False
    """訂正区分（True: 訂正）。"""
    update_date: date | None = None
    """更新年月日。"""
    change_date: date | None = None
    """変更年月日。"""
    name: str | None = None
    """商号又は名称。"""
    name_image_id: str | None = None
    """商号又は名称イメージID。"""
    kind: str | None = None
    """法人種別（301 株式会社 など）。"""
    prefecture_name: str | None = None
    """国内所在地（都道府県）。"""
    city_name: str | None = None
    """国内所在地（市区町村）。"""
    street_number: str | None = None
    """国内所在地（丁目番地等）。"""
    address_image_id: str | None = None
    """国内所在地イメージID。"""
    prefecture_code: str | None = None
    """都道府県コード（JIS X 0401）。"""
    city_code: str | None = None
    """市区町村コード（JIS X 0402）。"""
    post_code: str | None = None
    """郵便番号。"""
    address_outside: str | None = None
    """国外所在地。"""
    address_outside_image_id: str | None = None
    """国外所在地イメージID。"""
    close_date: date | None = None
    """登記記録の閉鎖等年月日。"""
    close_cause: str | None = None
    """登記記録の閉鎖等の事由（01 清算の結了等 など）。"""
    successor_corporate_number: str | None = None
    """承継先法人番号。"""
    change_cause: str | None = None
    """変更事由の詳細。"""
    assignment_date: date | None = None
    """法人番号指定年月日。"""
    latest: bool = False
    """最新履歴（True: 最新情報, False: 過去情報）。"""
    en_name: str | None = None
    """商号又は名称（英語表記）。"""
    en_prefecture_name: str | None = None
    """国内所在地（都道府県）（英語表記）。"""
    en_city_name: str | None = None
    """国内所在地（市区町村丁目番地等）（英語表記）。"""
    en_address_outside: str | None = None
    """国外所在地（英語表記）。"""
    furigana: str | None = None
    """フリガナ。"""
    hihyoji: bool = False
    """検索対象除外（True: 検索対象除外）。Ver.4 で追加。"""

    def to_dict(self) -> dict[str, Any]:
        """XML 要素名（camelCase）をキーにした辞書を返す。日付は ISO 形式の文字列にする。

        C# 版の JSON 出力と同じキー・値になる。
        """
        result: dict[str, Any] = {}
        for xml_name, attr in FIELD_NAMES:
            value = getattr(self, attr)
            result[xml_name] = value.isoformat() if isinstance(value, date) else value
        return result


def _to_camel(snake: str) -> str:
    head, *rest = snake.split("_")
    return head + "".join(p[:1].upper() + p[1:] for p in rest)


#: (XML 要素名, 属性名) の組。並びは CSV の列順・XML の要素順と同じ。
FIELD_NAMES: tuple[tuple[str, str], ...] = tuple((_to_camel(f.name), f.name) for f in fields(Corporation))


@dataclass(frozen=True, slots=True)
class CorporationsResponse:
    """Web-API の応答 1 回分（応答 XML の ``corporations`` 要素）。"""

    last_update_date: date | None = None
    """最終更新年月日。"""
    count: int = 0
    """総件数（分割された全ファイル分）。"""
    divide_number: int = 0
    """分割番号（1 始まり）。"""
    divide_size: int = 0
    """分割数。"""
    corporations: tuple[Corporation, ...] = ()
    """この応答に含まれる法人情報。"""

    @property
    def has_next_division(self) -> bool:
        """まだ取得していない分割ファイルがあるかどうか。"""
        return self.divide_number < self.divide_size
