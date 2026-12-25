"""Web-API の XML 応答（type=12）を解析する（C# 版 CorporationXmlParser の移植）。

DTD・外部実体は defusedxml で拒否する。
"""

from __future__ import annotations

from collections.abc import Callable
from datetime import date
from typing import IO, Any
from xml.etree.ElementTree import Element

import defusedxml.ElementTree as SafeET

from houjin_bangou.errors import HoujinBangouFormatError
from houjin_bangou.models import FIELD_NAMES, Corporation, CorporationsResponse

_BOOL_FIELDS = frozenset({"correct", "latest", "hihyoji"})
_DATE_FIELDS = frozenset({"update_date", "change_date", "close_date", "assignment_date"})
_INT_FIELDS = frozenset({"sequence_number"})
_REQUIRED_STR_FIELDS = frozenset({"corporate_number", "process"})


def _local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def _child_text(parent: Element, name: str) -> str | None:
    for child in parent:
        if _local(child.tag) == name:
            return child.text or None
    return None


def _subject(name: str) -> str:
    """メッセージの主語。英字の項目名のあとだけ空白を入れる（「count が」「5 列目が」）。"""
    return f"{name} " if name[-1].isascii() else name


def parse_int(text: str | None, name: str) -> int:
    """数値項目を読む。空なら 0。"""
    if text is None:
        return 0
    s = text.strip()
    if not s.isascii() or not s.isdigit():
        raise HoujinBangouFormatError(f"{_subject(name)}が数値ではありません: {text}")
    return int(s)


def parse_date(text: str | None, name: str) -> date | None:
    """yyyy-MM-dd 形式の日付を読む。空なら None。"""
    if text is None:
        return None
    s = text.strip()
    try:
        if len(s) != 10:
            raise ValueError
        return date.fromisoformat(s)
    except ValueError:
        raise HoujinBangouFormatError(f"{_subject(name)}の日付形式が不正です: {text}") from None


def parse_flag(text: str | None) -> bool:
    """0/1 の項目を読む（1 なら True）。"""
    return text is not None and text.strip() == "1"


def build_corporation(get: Callable[[str], str | None], where: Callable[[str], str] = lambda n: n) -> Corporation:
    """項目名（XML 要素名）から値を返す関数をもとに Corporation を作る。CSV と XML で共通。"""
    values: dict[str, Any] = {}
    for xml_name, attr in FIELD_NAMES:
        text = get(xml_name) or None
        if attr in _INT_FIELDS:
            values[attr] = parse_int(text, where(xml_name))
        elif attr in _BOOL_FIELDS:
            values[attr] = parse_flag(text)
        elif attr in _DATE_FIELDS:
            values[attr] = parse_date(text, where(xml_name))
        elif attr in _REQUIRED_STR_FIELDS:
            values[attr] = text or ""
        else:
            values[attr] = text or None
    return Corporation(**values)


def parse_corporation(element: Element) -> Corporation:
    """``corporation`` 要素 1 つを Corporation にする。"""
    return build_corporation(lambda name: _child_text(element, name))


def _parse_root(root: Element) -> CorporationsResponse:
    if _local(root.tag) != "corporations":
        raise HoujinBangouFormatError(f"ルート要素が corporations ではありません: {_local(root.tag)}")
    return CorporationsResponse(
        last_update_date=parse_date(_child_text(root, "lastUpdateDate"), "lastUpdateDate"),
        count=parse_int(_child_text(root, "count"), "count"),
        divide_number=parse_int(_child_text(root, "divideNumber"), "divideNumber"),
        divide_size=parse_int(_child_text(root, "divideSize"), "divideSize"),
        corporations=tuple(parse_corporation(e) for e in root if _local(e.tag) == "corporation"),
    )


def parse_response(source: str | bytes | IO[bytes]) -> CorporationsResponse:
    """XML 文字列・バイト列・バイナリストリームを解析する（文字コードは XML 宣言に従う）。"""
    root: Element | None
    if isinstance(source, (str, bytes)):
        root = SafeET.fromstring(source, forbid_dtd=True)
    else:
        root = SafeET.parse(source, forbid_dtd=True).getroot()
    if root is None:
        raise HoujinBangouFormatError("XML にルート要素がありません。")
    return _parse_root(root)
