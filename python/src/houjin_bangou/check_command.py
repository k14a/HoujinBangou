"""houjin check: 全件ファイル以降の差分ファイルがそろっているかを調べる（C# 版 BulkFileCheck.cs の移植）。

出力の文言は C# 版とそろえる。
"""

from __future__ import annotations

import argparse
import os
import zipfile
from collections.abc import Iterable, Iterator
from datetime import date, datetime, timedelta, timezone
from itertools import groupby
from typing import TextIO
from xml.etree.ElementTree import ParseError

from houjin_bangou.bulk_files import (
    DIFF_RETENTION_DAYS,
    BulkFileKind,
    BulkFileName,
    BulkFileVerification,
    check_diff_coverage,
    is_diff_provided_on,
    verify_bulk_file,
)
from houjin_bangou.errors import HoujinBangouFormatError
from houjin_bangou.signature import SignatureCheck, SignatureStatus

_EXTENSIONS = (".zip", ".csv", ".xml")
_JST = timezone(timedelta(hours=9))


class CheckUsageError(Exception):
    """引数の誤り（終了コード 2）。"""


def run_check(args: argparse.Namespace, stdout: TextIO, stderr: TextIO) -> bool:
    """差分がそろっていて中身にも問題がなければ True。"""
    today: date = args.today or datetime.now(_JST).date()
    files: list[BulkFileName] = []
    for path in _collect_paths(args.paths):
        name = BulkFileName.parse(path)
        if name is None:
            stderr.write(f"注意: 一括ファイルの名前ではないので読み飛ばします: {path}\n")
        else:
            files.append(name)

    all_files = [f for f in files if f.kind is BulkFileKind.ALL]
    diff_files = [f for f in files if f.kind is BulkFileKind.DIFF]
    if args.all_date is not None:
        all_date: date = args.all_date
        stdout.write(f"全件ファイル: {all_date}（--all-date で指定）\n")
    elif all_files:
        all_date = max(f.date for f in all_files)
        names = sorted({os.path.basename(f.path) for f in all_files if f.date == all_date})
        stdout.write(f"全件ファイル: {all_date}（{', '.join(names)}）\n")
    else:
        raise CheckUsageError(
            "全件ファイルが見つかりません。全件ファイルも指定するか、--all-date で全件の日付を指定してください。"
        )

    # 既定では、今日より前の最後の提供日まで（今日の分はまだ出ていないことがある）
    until: date = args.until or _last_provided_before(today)
    result = check_diff_coverage(all_date, (f.date for f in diff_files), until, today)

    if not result.expected_dates:
        stdout.write(f"確認した期間: {all_date + timedelta(days=1)} 〜 {until}（差分の提供日はありません）\n")
    else:
        stdout.write(
            f"確認した期間: {result.expected_dates[0]} 〜 {until}（差分の提供日 {len(result.expected_dates)} 日）\n"
        )
    if result.is_complete:
        stdout.write(f"差分ファイル: そろっています（{len(result.expected_dates)} 日分）。\n")
    else:
        stdout.write(f"差分ファイル: {len(result.missing_dates)} 日分が足りません: {_join(result.missing_dates)}\n")
        if result.expired_dates:
            stdout.write(
                f"  うち {_join(result.expired_dates)} は"
                f"提供期間（{DIFF_RETENTION_DAYS} 日）を過ぎている可能性があります。"
                "次の全件ファイルを待つか、Web-API で取り直してください。\n"
            )
    if result.unneeded_dates:
        stdout.write(f"不要な差分（全件ファイルに含まれる）: {_join(result.unneeded_dates)}\n")
    if result.unexpected_dates:
        stdout.write(
            "注意: 提供日ではないはずの日の差分があります（祝日の計算が実際と違う可能性）: "
            f"{_join(result.unexpected_dates)}\n"
        )
    newer = sorted({f.date for f in diff_files if f.date > until})
    if newer:
        stdout.write(f"確認した期間より後の差分: {_join(newer)}\n")

    ok = result.is_complete
    if args.verify:
        stdout.write("中身の確認:\n")
        targets = [
            f for f in files if (all_date < f.date <= until if f.kind is BulkFileKind.DIFF else f.date == all_date)
        ]

        # 同じフォルダにある同じ一括ファイルの分割（_01, _02 …）はまとめて読む
        def key(f: BulkFileName) -> tuple[int, date, str, str]:
            kind_order = 0 if f.kind is BulkFileKind.ALL else 1
            return (kind_order, f.date, os.path.dirname(os.path.abspath(f.path)), f.area or "")

        for _, group_iter in groupby(sorted(targets, key=key), key=key):
            group = sorted(group_iter, key=lambda f: f.part or 0)
            label = ", ".join(f.path for f in group)
            try:
                v: BulkFileVerification = verify_bulk_file(group)
            except (OSError, zipfile.BadZipFile, HoujinBangouFormatError, ParseError) as e:
                ok = False
                stdout.write(f"  NG  {label}（読めません: {e}）\n")
                continue
            if v.is_valid:
                stdout.write(f"  OK  {label}（{v.row_count:,} 行、{_signature_label(v.signatures)}）\n")
            else:
                ok = False
                stdout.write(f"  NG  {label}（{v.row_count:,} 行、問題 {v.problem_count:,} 件）\n")
                for p in v.problems:
                    stdout.write(f"      {p}\n")
    return ok


def _signature_label(signatures: tuple[SignatureCheck, ...]) -> str:
    if signatures and all(s.status is SignatureStatus.VALID for s in signatures):
        return "署名 OK"
    if all(s.status is SignatureStatus.MISSING for s in signatures):
        return "署名なし"
    return "署名なしのファイルあり"


def _last_provided_before(today: date) -> date:
    d = today - timedelta(days=1)
    while not is_diff_provided_on(d):
        d -= timedelta(days=1)
    return d


def _collect_paths(inputs: Iterable[str]) -> Iterator[str]:
    for item in inputs:
        if os.path.isdir(item):
            found: list[str] = []
            for root, _, names in os.walk(item):
                found.extend(os.path.join(root, n) for n in names if os.path.splitext(n)[1].lower() in _EXTENSIONS)
            yield from sorted(found)
        elif os.path.isfile(item):
            yield item
        else:
            raise CheckUsageError(f"ファイルかフォルダが見つかりません: {item}")


def _join(dates: Iterable[date]) -> str:
    return ", ".join(d.isoformat() for d in dates)
