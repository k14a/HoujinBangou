"""差分ファイルの行を法人ごとにまとめる（C# 版 CorporationChanges に相当）。"""

from __future__ import annotations

from collections.abc import Iterable, Iterator
from dataclasses import dataclass

from houjin_bangou.errors import HoujinBangouFormatError
from houjin_bangou.models import Corporation


@dataclass(frozen=True, slots=True)
class CorporationChange:
    """差分ファイルに含まれる 1 法人分の行をまとめたもの。

    差分ファイルでは、訂正があった法人の過去情報（``latest`` が False の行）もまとめて入るため、
    同じ法人番号が複数行出る。それを「最新の 1 行」と「過去の行」に分けて持つ。
    """

    corporate_number: str
    """法人番号（13 桁）。"""
    latest: Corporation
    """最新情報の行（``latest`` が True の行）。データベースの「現在の状態」はこの行で上書きする。"""
    history: tuple[Corporation, ...]
    """過去情報の行（``latest`` が False の行）。ファイルの順（変更年月日の古い順）。ない場合は空。"""
    rows: tuple[Corporation, ...]
    """この法人の全行（ファイルの順）。履歴テーブルに入れる場合に使う。"""


def group_changes(rows: Iterable[Corporation]) -> Iterator[CorporationChange]:
    """行を法人ごとにまとめ、1 法人につき 1 つの :class:`CorporationChange` を返す。データベースには依存しない。

    差分ファイル向け。国税庁の差分ファイルでは、同じ法人の行は続けて並び、変更年月日の古い順で最後が最新情報になっている
    （2026-12-08 の差分ファイルで確認）。この並びを前提に、前から順に読みながらまとめる。
    同じ法人の行が離れて出てきた場合や、最新情報の行がちょうど 1 行でない場合は
    :class:`HoujinBangouFormatError` を投げる。
    離れて出てきたことを見つけるため、読んだ法人番号を覚えておく（差分ファイルは 1 日数千行なので問題ない）。
    全件ファイルは 1 法人 1 行なので、まとめる必要はない。
    """
    seen: set[str] = set()
    current: list[Corporation] = []
    for row in rows:
        if current and current[0].corporate_number != row.corporate_number:
            yield _finish(current)
            current = []
        if not current:
            if row.corporate_number in seen:
                raise HoujinBangouFormatError(
                    f"法人番号 {row.corporate_number} の行が離れた位置に出てきました"
                    f"（一連番号 {row.sequence_number}）。"
                    "同じ法人の行は続けて並んでいる必要があります。"
                )
            seen.add(row.corporate_number)
        current.append(row)
    if current:
        yield _finish(current)


def _finish(rows: list[Corporation]) -> CorporationChange:
    latest = [c for c in rows if c.latest]
    if len(latest) != 1:
        raise HoujinBangouFormatError(
            f"法人番号 {rows[0].corporate_number} の最新情報（latest=1）の行が {len(latest)} 行あります。"
            "1 行である必要があります。"
        )
    return CorporationChange(
        corporate_number=rows[0].corporate_number,
        latest=latest[0],
        history=tuple(c for c in rows if not c.latest),
        rows=tuple(rows),
    )
