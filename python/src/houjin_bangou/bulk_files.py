"""一括ファイルの名前・差分の提供日・そろっているかの確認（C# 版 BulkFiles.cs / JapaneseHolidays.cs に相当）。"""

from __future__ import annotations

import math
import os
import re
from collections.abc import Iterable, Iterator, Mapping
from dataclasses import dataclass
from datetime import date, timedelta
from enum import Enum
from functools import lru_cache
from os import PathLike
from types import MappingProxyType

from houjin_bangou.bulk_file import CsvEncoding, read_file
from houjin_bangou.signature import SignatureCheck, SignatureStatus, verify_file_signatures

# ---- 祝日 ----

HOLIDAY_MIN_YEAR = 2022
"""祝日を計算できる最初の年。"""
HOLIDAY_MAX_YEAR = 2099
"""祝日を計算できる最後の年（春分・秋分の近似式が使える範囲）。"""


def is_holiday(d: date) -> bool:
    """祝日・振替休日・国民の休日なら True。"""
    return d in get_holidays(d.year)


@lru_cache(maxsize=32)
def get_holidays(year: int) -> Mapping[date, str]:
    """指定した年の祝日・振替休日・国民の休日と、その名前（日付順）。

    2022 年以降の現行法で計算する（東京オリンピックで祝日が移動した 2020・2021 年などには対応しない）。
    春分の日・秋分の日は天文計算による近似式で求める（正式には前年 2 月の官報で決まる）。
    """
    if not HOLIDAY_MIN_YEAR <= year <= HOLIDAY_MAX_YEAR:
        raise ValueError(f"祝日は {HOLIDAY_MIN_YEAR}〜{HOLIDAY_MAX_YEAR} 年のみ計算できます: {year}")

    holidays: dict[date, str] = {
        date(year, 1, 1): "元日",
        _nth_monday(year, 1, 2): "成人の日",
        date(year, 2, 11): "建国記念の日",
        date(year, 2, 23): "天皇誕生日",
        date(year, 3, _vernal_equinox_day(year)): "春分の日",
        date(year, 4, 29): "昭和の日",
        date(year, 5, 3): "憲法記念日",
        date(year, 5, 4): "みどりの日",
        date(year, 5, 5): "こどもの日",
        _nth_monday(year, 7, 3): "海の日",
        date(year, 8, 11): "山の日",
        _nth_monday(year, 9, 3): "敬老の日",
        date(year, 9, _autumnal_equinox_day(year)): "秋分の日",
        _nth_monday(year, 10, 2): "スポーツの日",
        date(year, 11, 3): "文化の日",
        date(year, 11, 23): "勤労感謝の日",
    }

    # 国民の休日: 前日と翌日が祝日に挟まれた平日（9 月の敬老の日と秋分の日の間で起きる）
    for d in sorted(holidays):
        nxt = d + timedelta(days=1)
        if d + timedelta(days=2) in holidays and nxt not in holidays and nxt.weekday() != 6:
            holidays[nxt] = "国民の休日"

    # 振替休日: 祝日が日曜日のとき、その後の最初の祝日でない日
    for d in sorted(x for x in holidays if x.weekday() == 6):
        substitute = d + timedelta(days=1)
        while substitute in holidays:
            substitute += timedelta(days=1)
        holidays[substitute] = "振替休日"

    return MappingProxyType(dict(sorted(holidays.items())))


def _nth_monday(year: int, month: int, n: int) -> date:
    first = date(year, month, 1)
    return first + timedelta(days=(0 - first.weekday()) % 7 + 7 * (n - 1))


# 1980〜2099 年に使える近似式
def _vernal_equinox_day(year: int) -> int:
    return math.floor(20.8431 + 0.242194 * (year - 1980) - math.floor((year - 1980) / 4))


def _autumnal_equinox_day(year: int) -> int:
    return math.floor(23.2488 + 0.242194 * (year - 1980) - math.floor((year - 1980) / 4))


# ---- 差分の提供日 ----

DIFF_RETENTION_DAYS = 40
"""差分ファイルが提供される数（提供日で数えて 40 日分）。これより古い差分はダウンロードできない。

暦の 40 日ではない（2026-12-26 のサイトには、58 日前の 2026-10-29 までの 40 個があった）。
"""


def is_diff_provided_on(d: date) -> bool:
    """その日の差分ファイルが提供される日なら True（土日・祝日・12 月 29 日〜1 月 3 日を除く）。"""
    if d.weekday() >= 5:
        return False
    if (d.month == 12 and d.day >= 29) or (d.month == 1 and d.day <= 3):
        return False
    return not is_holiday(d)


def diff_provided_dates(after: date, until: date) -> Iterator[date]:
    """``after`` の翌日から ``until`` までの提供日。"""
    d = after + timedelta(days=1)
    while d <= until:
        if is_diff_provided_on(d):
            yield d
        d += timedelta(days=1)


def oldest_available_diff(today: date) -> date:
    """``today`` の分まで提供されているとき、まだダウンロードできる最も古い差分の日付。"""
    d = today
    count = int(is_diff_provided_on(d))
    while count < DIFF_RETENTION_DAYS:
        d -= timedelta(days=1)
        count += is_diff_provided_on(d)
    return d


# ---- ファイル名 ----


class BulkFileKind(Enum):
    """一括ファイルの種類。"""

    ALL = "all"
    """全件データ（毎月末日時点。例: 00_zenkoku_all_20261130.zip）。"""
    DIFF = "diff"
    """差分データ（例: diff_20261208.zip）。"""


_ALL_PATTERN = re.compile(r"^(?P<area>\d{2}_[a-z]+)_all_(?P<date>\d{8})(?:_(?P<part>\d{2}))?\.(?:zip|csv|xml)$", re.I)
_DIFF_PATTERN = re.compile(r"^diff_(?P<date>\d{8})(?:_(?P<part>\d{2}))?\.(?:zip|csv|xml)$", re.I)


@dataclass(frozen=True, slots=True)
class BulkFileName:
    """一括ファイルの名前から読み取った情報。"""

    path: str
    """ファイルのパス。"""
    kind: BulkFileKind
    """全件か差分か。"""
    date: date
    """ファイル名の日付（全件はその日時点、差分はその日の更新分）。"""
    area: str | None
    """全件ファイルの地域（例: 00_zenkoku, 11_saitama）。差分は None。"""
    part: int | None
    """分割番号（_01 など）。分割されていなければ None。"""

    @classmethod
    def parse(cls, path: str | PathLike[str]) -> BulkFileName | None:
        """ファイル名を読む。一括ファイルの名前でなければ None（署名ファイル .asc なども None）。"""
        path = os.fspath(path)
        name = os.path.basename(path)
        kind = BulkFileKind.ALL
        m = _ALL_PATTERN.match(name)
        if m is None:
            m = _DIFF_PATTERN.match(name)
            kind = BulkFileKind.DIFF
        if m is None:
            return None
        text = m.group("date")
        try:
            d = date(int(text[:4]), int(text[4:6]), int(text[6:]))
        except ValueError:
            return None
        part = m.group("part")
        return cls(
            path=path,
            kind=kind,
            date=d,
            area=m.group("area").lower() if kind is BulkFileKind.ALL else None,
            part=int(part) if part else None,
        )


# ---- そろっているか ----


@dataclass(frozen=True, slots=True)
class DiffCoverageResult:
    """:func:`check_diff_coverage` の結果。"""

    all_date: date
    """基準にした全件ファイルの日付。"""
    until: date
    """確認した最後の日。"""
    expected_dates: tuple[date, ...]
    """全件ファイルの翌日から ``until`` までに提供されるはずの差分の日付。"""
    missing_dates: tuple[date, ...]
    """足りない差分の日付。"""
    expired_dates: tuple[date, ...]
    """足りない差分のうち、提供期間（40 日分）を過ぎてもうダウンロードできないと思われる日付。"""
    unneeded_dates: tuple[date, ...]
    """全件ファイルの日付以前の差分（全件に含まれているので不要）。"""
    unexpected_dates: tuple[date, ...]
    """提供日ではないはずの日の差分（カレンダーの計算が実際と違う可能性がある）。"""

    @property
    def is_complete(self) -> bool:
        """``until`` 時点の最新までそろっていれば True。"""
        return not self.missing_dates


def check_diff_coverage(
    all_date: date, diff_dates: Iterable[date], until: date, today: date | None = None
) -> DiffCoverageResult:
    """全件ファイルの日付と、持っている（または DB に反映した）差分の日付から、抜けている差分を調べる。

    ``all_date`` の全件ファイルにはその日の更新分まで含まれる（2026-11-30 の全件ファイルで確認）。
    ``until`` は通常「最新の差分が提供済みの日」。``today`` は提供期間（40 日分）の判定に使う（省略時は ``until``）。
    """
    have = set(diff_dates)
    expected = tuple(diff_provided_dates(all_date, until))
    missing = tuple(d for d in expected if d not in have)
    oldest = oldest_available_diff(today or until)
    return DiffCoverageResult(
        all_date=all_date,
        until=until,
        expected_dates=expected,
        missing_dates=missing,
        expired_dates=tuple(d for d in missing if d < oldest),
        unneeded_dates=tuple(sorted(d for d in have if d <= all_date)),
        unexpected_dates=tuple(sorted(d for d in have if d > all_date and not is_diff_provided_on(d))),
    )


# ---- 中身の確認 ----

_MAX_PROBLEMS = 5


@dataclass(frozen=True, slots=True)
class BulkFileVerification:
    """:func:`verify_bulk_file` の結果。"""

    files: tuple[BulkFileName, ...]
    """調べたファイル（分割されている場合は分割番号の順）。"""
    row_count: int
    """読んだ行数。"""
    problems: tuple[str, ...]
    """見つかった問題（多い場合は先頭の数件だけ）。空なら問題なし。"""
    problem_count: int
    """問題の総数。"""
    signatures: tuple[SignatureCheck, ...] = ()
    """署名の確認結果（中の CSV・XML ごと）。署名を確かめなかった場合は空。"""

    @property
    def is_valid(self) -> bool:
        """問題がなければ True。署名がないだけ（MISSING）は問題にしない。"""
        return self.problem_count == 0


def verify_bulk_file(
    parts: Iterable[BulkFileName],
    *,
    csv_encoding: CsvEncoding | str = CsvEncoding.AUTO,
    verify_signature: bool = True,
) -> BulkFileVerification:
    """1 つの一括ファイル（分割されている場合は _01, _02 … のすべて）を読み、中身がファイル名と合っているかを調べる。

    - 一連番号が 1 から抜けなく続いているか（分割をまたいで通し番号）
    - 差分ファイル: 全行の更新年月日がファイル名の日付と同じか
    - 全件ファイル: 更新年月日がファイル名の日付より後の行がないか
    - ``verify_signature`` が True なら、署名（.asc）が国税庁の鍵による正しい署名か（:mod:`houjin_bangou.signature`）
    """
    files = tuple(sorted(parts, key=lambda p: p.part or 0))
    if not files:
        raise ValueError("ファイルを 1 つ以上指定してください。")
    if len({(f.kind, f.date, f.area) for f in files}) != 1:
        raise ValueError("同じ一括ファイル（種類・日付・地域が同じ）の分割だけを指定してください。")

    first = files[0]
    problems: list[str] = []
    problem_count = 0

    def report(message: str) -> None:
        nonlocal problem_count
        problem_count += 1
        if len(problems) < _MAX_PROBLEMS:
            problems.append(message)

    count = 0
    for f in files:
        name = os.path.basename(f.path)
        for c in read_file(f.path, csv_encoding=csv_encoding):
            count += 1
            if c.sequence_number != count:
                report(
                    f"{name}: 一連番号が {count} のはずの行が {c.sequence_number} です"
                    f"（法人番号 {c.corporate_number}）。"
                )
                count = c.sequence_number  # 以降は続きから数える
            updated = c.update_date.isoformat() if c.update_date else ""
            if first.kind is BulkFileKind.DIFF and c.update_date != first.date:
                report(f"{name}: 一連番号 {c.sequence_number} の更新年月日 {updated} がファイル名の日付と違います。")
            if first.kind is BulkFileKind.ALL and c.update_date is not None and c.update_date > first.date:
                report(f"{name}: 一連番号 {c.sequence_number} の更新年月日 {updated} がファイル名の日付より後です。")
    if count == 0 and first.kind is BulkFileKind.ALL:
        report(f"{os.path.basename(first.path)}: 行がありません。")

    signatures: list[SignatureCheck] = []
    if verify_signature:
        for f in files:
            for check in verify_file_signatures(f.path):
                signatures.append(check)
                if check.status is SignatureStatus.INVALID:
                    report(f"{check.name}: 署名が正しくありません（{check.reason}）。")

    return BulkFileVerification(
        files=files,
        row_count=count,
        problems=tuple(problems),
        problem_count=problem_count,
        signatures=tuple(signatures),
    )
