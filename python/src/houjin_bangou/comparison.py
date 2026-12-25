"""差分ファイルの行と、同じ日の /diff の行の突き合わせ（C# 版 DiffFileComparison.cs の移植）。"""

from __future__ import annotations

from collections import Counter
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from datetime import date

from houjin_bangou.models import Corporation


@dataclass(frozen=True, slots=True)
class DiffFileComparisonResult:
    """:func:`compare_diff_file` の結果。"""

    file_row_count: int
    """差分ファイルの行数。"""
    api_row_count: int
    """API（/diff）の行数。"""
    missing_from_file: tuple[Corporation, ...]
    """API にあって差分ファイルにない行。1 行でもあれば、差分ファイルに抜けがある。"""
    only_in_file: tuple[Corporation, ...]
    """差分ファイルだけにある行。

    ファイルができたあとに訂正が入ると、その法人の履歴はすべて新しい更新年月日に変わり、元の日付の /diff からは消える。
    そのため、過去の日付ではあっても問題ない。
    """

    @property
    def is_complete(self) -> bool:
        """API の行がすべて差分ファイルにあれば True。"""
        return not self.missing_from_file


def compare_diff_file(file_rows: Iterable[Corporation], api_rows: Iterable[Corporation]) -> DiffFileComparisonResult:
    """1 日分の差分ファイルの行と、その日を開始日・終了日に指定した /diff の全行を比べる。

    件数だけでは判定できない。API は現在の状態を返すので、あとから訂正が入った分だけ、ファイルより行が少なくなる
    （2026-12-25 に実際の API で確認。2026-12-08 の分は API 2,186 行、ファイル 2,202 行）。

    同じ行かどうかは、法人番号・処理区分・訂正区分・更新年月日・変更年月日で見る。latest は新しい変更が入ると
    API だけ 0 に変わり、名称などは Shift_JIS 版のファイルで文字が置き換わるため、比べない。
    """
    file = list(file_rows)
    api = list(api_rows)
    return DiffFileComparisonResult(
        file_row_count=len(file),
        api_row_count=len(api),
        missing_from_file=_except(api, file),
        only_in_file=_except(file, api),
    )


def _except(rows: Sequence[Corporation], others: Sequence[Corporation]) -> tuple[Corporation, ...]:
    """rows から others と同じ行を除く。同じキーの行が複数あれば、数も合わせる。"""
    counts = Counter(_key(c) for c in others)
    rest: list[Corporation] = []
    for row in rows:
        key = _key(row)
        if counts[key] > 0:
            counts[key] -= 1
        else:
            rest.append(row)
    return tuple(rest)


def _key(c: Corporation) -> tuple[str, str, bool, date | None, date | None]:
    return (c.corporate_number, c.process, c.correct, c.update_date, c.change_date)
