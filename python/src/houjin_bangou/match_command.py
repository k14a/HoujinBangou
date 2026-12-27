"""会社名の一覧から法人番号を探す（houjin match。C# 版 MatchCommand の移植）。"""

from __future__ import annotations

import argparse
import csv
import json
from collections import Counter
from collections.abc import Callable, Iterable
from contextlib import AbstractContextManager
from typing import IO, TextIO

from houjin_bangou.bulk_files import BulkFileName
from houjin_bangou.list_file import ListFileUsageError
from houjin_bangou.models import Corporation
from houjin_bangou.name_list import NameList
from houjin_bangou.name_matcher import MATCHED, NEEDS_REVIEW, NOT_FOUND, NameMatcher, NameMatchResult

#: 候補の法人について出力する項目（名前は file などの出力と同じ）。
_CANDIDATE_COLUMNS = (
    "corporateNumber",
    "name",
    "kind",
    "prefectureName",
    "cityName",
    "streetNumber",
    "postCode",
    "closeDate",
    "closeCause",
    "successorCorporateNumber",
)


def run_match(
    args: argparse.Namespace,
    read_files: Callable[[list[str]], Iterable[Corporation]],
    open_output: Callable[[], AbstractContextManager[IO[str]]],
    stderr: TextIO,
) -> None:
    names = NameList.read(args.list, args.name_column, args.address_column)
    if names.blanks:
        stderr.write(f"注意: 会社名が空欄の行が {names.blanks} 件ありました（探しません）。\n")
    if not names.entries:
        raise ListFileUsageError(f"探す会社名がありません: {args.list}")

    matcher = NameMatcher(names.entries)
    for c in read_files(_sort_by_date(args.files)):
        matcher.add(c)
    results = list(matcher.results())

    with open_output() as out:
        if args.format == "json":
            _write_json(results, args.max_candidates, out)
        else:
            _write_delimited(results, args.max_candidates, "\t" if args.format == "tsv" else ",", out)

    counts = Counter(r.result for r in results)
    summary = "、".join(f"{x} {counts[x]} 件" for x in (MATCHED, NEEDS_REVIEW, NOT_FOUND))
    stderr.write(f"{len(results)} 件のうち、{summary}\n")


def _sort_by_date(paths: list[str]) -> list[str]:
    """すべてのファイル名から日付が分かれば、古い順に並べる（全件のあとに差分を反映するため）。"""
    dated = [(name.date, path) for path in paths if (name := BulkFileName.parse(path)) is not None]
    return paths if len(dated) < len(paths) else [path for _, path in sorted(dated, key=lambda x: x[0])]


def _candidate(c: Corporation) -> dict[str, str | None]:
    values = c.to_dict()
    return {column: values[column] for column in _CANDIDATE_COLUMNS}


def _write_delimited(results: list[NameMatchResult], limit: int, delimiter: str, out: IO[str]) -> None:
    writer = csv.writer(out, delimiter=delimiter, lineterminator="\r\n")
    writer.writerow(["row", "inputName", "inputAddress", "result", "reason", "candidateCount", *_CANDIDATE_COLUMNS])
    for r in results:
        head = [r.entry.row, r.entry.name, r.entry.address, r.result, r.reason, len(r.candidates)]
        rows = [list(_candidate(c).values()) for c in r.candidates[:limit]] or [[None] * len(_CANDIDATE_COLUMNS)]
        writer.writerows([*head, *row] for row in rows)


def _write_json(results: list[NameMatchResult], limit: int, out: IO[str]) -> None:
    items = [
        {
            "row": r.entry.row,
            "inputName": r.entry.name,
            "inputAddress": r.entry.address,
            "result": r.result,
            "reason": r.reason,
            "candidateCount": len(r.candidates),
            "candidates": [_candidate(c) for c in r.candidates[:limit]],
        }
        for r in results
    ]
    json.dump(items, out, ensure_ascii=False, indent=2)
    out.write("\n")
