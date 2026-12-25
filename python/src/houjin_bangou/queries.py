"""検索条件（C# 版 SearchOptions の移植）。"""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import date
from enum import IntEnum

from houjin_bangou.codes import CorporationCategory


class NameSearchMode(IntEnum):
    """商号又は名称の検索方式（mode パラメータ）。"""

    PREFIX = 1
    """1: 前方一致（API の既定値）。"""
    PARTIAL = 2
    """2: 部分一致。"""


class NameSearchTarget(IntEnum):
    """商号又は名称の検索対象（target パラメータ）。"""

    FUZZY = 1
    """1: JIS 第一・第二水準であいまい検索（API の既定値）。"""
    EXACT = 2
    """2: JIS 第一～第四水準で完全一致検索。"""
    ENGLISH = 3
    """3: 英語表記で検索。"""


#: 取得期間（/diff）の最大日数。開始日と終了日の両方を含めて数える（超えると API はエラーコード 031 を返す）。
MAX_DIFF_PERIOD_DAYS = 50


@dataclass(frozen=True)
class DiffQuery:
    """取得期間指定（/diff）の条件。"""

    from_date: date
    """取得期間開始日（2015-12-01 以降）。"""
    to_date: date
    """取得期間終了日（開始日を含めて 50 日以内）。"""
    address: str | None = None
    """所在地（都道府県コード 2 桁、または都道府県+市区町村コード 5 桁。国外は 99）。"""
    kinds: Sequence[CorporationCategory] | None = None
    """法人種別（最大 4 件）。"""
    divide: int = 1
    """分割番号（1 始まり）。"""


@dataclass(frozen=True)
class NameQuery:
    """法人名指定（/name）の条件。"""

    name: str
    """商号又は名称（必須）。"""
    mode: NameSearchMode | None = None
    """検索方式。None なら API の既定（前方一致）。"""
    target: NameSearchTarget | None = None
    """検索対象。None なら API の既定（あいまい検索）。"""
    address: str | None = None
    """所在地（都道府県コード 2 桁、または 5 桁）。"""
    kinds: Sequence[CorporationCategory] | None = None
    """法人種別（最大 4 件）。"""
    include_history: bool | None = None
    """変更履歴を含めるか。None なら API の既定（含めない）。"""
    include_closed: bool | None = None
    """登記記録の閉鎖等を含めるか。None なら API の既定（含める）。"""
    assigned_from: date | None = None
    """法人番号指定年月日の開始日（2015-10-05 以降）。"""
    assigned_to: date | None = None
    """法人番号指定年月日の終了日。"""
    divide: int = 1
    """分割番号（1 始まり）。"""
