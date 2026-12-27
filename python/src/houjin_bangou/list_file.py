"""--list に渡す一覧ファイル（CSV / TSV / JSON）の読み込みのうち、法人番号の一覧と会社名の一覧に共通の部分
（C# 版 ListFile の移植）。"""

from __future__ import annotations

import codecs
import csv
import io
import json
from collections.abc import Iterator, Sequence
from pathlib import Path
from typing import Any

from houjin_bangou import file_content
from houjin_bangou.bulk_file import CSV_COLUMN_COUNT, looks_like_utf8
from houjin_bangou.errors import HoujinBangouFormatError


class ListFileUsageError(Exception):
    """一覧ファイルの指定の誤り（終了コード 2）。"""


def load(path: str, bulk_file_hint: str) -> tuple[str, str]:
    """形式を拡張子（.csv / .tsv / .json）と中身の先頭で確かめ、拡張子と全体の文字列を返す。"""
    p = Path(path)
    if not p.is_file():
        raise ListFileUsageError(f"ファイルが見つかりません: {path}")
    ext = p.suffix.lower()
    if ext not in (".csv", ".tsv", ".json"):
        message = f"--list には .csv / .tsv / .json のファイルを指定してください: {path}"
        raise ListFileUsageError(f"{message}\n{bulk_file_hint}" if ext in (".zip", ".xml") else message)
    _check_content(file_content.read_head(path), ext, path, bulk_file_hint)
    return ext, _decode(p.read_bytes())


def read_records(text: str, delimiter: str, path: str) -> Iterator[tuple[int, list[str]]]:
    """CSV / TSV を、レコードの最初の行番号と一緒に 1 件ずつ返す（空行は除く）。"""
    reader = csv.reader(io.StringIO(text, newline=""), delimiter=delimiter, strict=True)
    line = 1
    try:
        for row in reader:
            start, line = line, reader.line_num + 1
            if any(f.strip() for f in row):
                yield start, row
    except csv.Error as e:
        raise HoujinBangouFormatError(
            f"{path} の {line} 行目を読めません（ダブルクォートの対応が正しくありません）。"
        ) from e


def parse_json_array(text: str, path: str, what: str) -> list[Any]:
    """JSON の配列を読む。数値は書かれているとおりの文字列にする。"""
    try:
        items = json.loads(text, parse_int=str, parse_float=str)
    except (ValueError, RecursionError):
        raise HoujinBangouFormatError(f"JSON として読めません: {path}") from None
    if not isinstance(items, list):
        raise HoujinBangouFormatError(f"JSON は、{what}の配列か、{what}を含むオブジェクトの配列にしてください: {path}")
    return items


def json_keys(items: list[Any]) -> list[str]:
    """配列の中のオブジェクトのキー（出てきた順、重複なし）。"""
    return list(dict.fromkeys(k for x in items if isinstance(x, dict) for k in x))


def find_column(names: list[str], column: str | None, defaults: Sequence[str]) -> str | None:
    candidates = defaults if column is None else (column,)
    return next((c for c in candidates if c in names), None)


def column_not_found(path: str, column: str | None, names: list[str], what: str, option: str) -> ListFileUsageError:
    message = (
        f"{what}の列が分かりません。{option} で列名を指定してください"
        if column is None
        else f"列「{column}」がありません"
    )
    return ListFileUsageError(f"{message}: {path}（ある列: {', '.join(names)}）")


def _check_content(head: bytes, ext: str, path: str, bulk_file_hint: str) -> None:
    """先頭だけを見て、一覧ファイルではないものを止める（一括ファイルは 1 GB を超えるので、全体を読む前に調べる）。"""
    content = file_content.describe(head)
    if content == file_content.EMPTY:
        raise ListFileUsageError(f"一覧ファイルが空です: {path}")
    if content is None and _is_bulk_csv(head):
        raise ListFileUsageError(f"--list に指定したのは国税庁の一括ファイルです: {path}\n{bulk_file_hint}")
    if content in (None, file_content.UTF16) or (content == file_content.JSON and ext == ".json"):
        return
    raise ListFileUsageError(f"一覧ファイルが {ext[1:].upper()} ではありません。中身は「{content}」のようです: {path}")


def _is_bulk_csv(head: bytes) -> bool:
    try:
        row = next(csv.reader([_decode(head.split(b"\n", 1)[0])], strict=True), [])
    except csv.Error:
        return False
    return len(row) == CSV_COLUMN_COUNT and file_content.is_thirteen_digits(row[1])


def _decode(data: bytes) -> str:
    """BOM があればそれに従い、なければ UTF-8、だめなら Shift_JIS とみなす（Excel の CSV に多い）。"""
    if data.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)):
        return data.decode("utf-16", errors="replace")
    if looks_like_utf8(data, end_of_stream=True):
        return data.decode("utf-8-sig")
    return data.decode("cp932", errors="replace")
