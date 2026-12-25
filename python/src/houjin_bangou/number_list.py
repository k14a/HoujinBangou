"""法人番号の一覧ファイル（CSV / TSV / JSON）を読む（CLI の --list 用。C# 版 NumberList の移植）。"""

from __future__ import annotations

import codecs
import csv
import io
import json
from collections.abc import Container
from pathlib import Path
from typing import TextIO

from houjin_bangou import file_content
from houjin_bangou.bulk_file import CSV_COLUMN_COUNT, looks_like_utf8
from houjin_bangou.corporate_number import is_valid
from houjin_bangou.errors import HoujinBangouFormatError

#: --column を省略したときに法人番号の列とみなす列名（先に書いたものを優先）。
_DEFAULT_COLUMNS = ("corporateNumber", "法人番号")

_BULK_FILE_HINT = (
    "国税庁の一括ファイルから取り出すときは、houjin file <一括ファイル> --list <一覧ファイル> の形で指定してください。"
)


class NumberListUsageError(Exception):
    """一覧ファイルの指定の誤り（終了コード 2）。"""


class NumberList:
    """一覧ファイルを読んだ結果。``numbers`` は重複を除いた法人番号（ファイルに出てきた順）。"""

    def __init__(self) -> None:
        self.numbers: list[str] = []
        self._locations: dict[str, str] = {}
        self._invalid: list[str] = []
        self._duplicates = 0
        self._blanks = 0

    @classmethod
    def read(cls, path: str, column: str | None) -> NumberList:
        """ファイルを読む。形式は拡張子（.csv / .tsv / .json）で決める。"""
        p = Path(path)
        if not p.is_file():
            raise NumberListUsageError(f"ファイルが見つかりません: {path}")
        ext = p.suffix.lower()
        if ext not in (".csv", ".tsv", ".json"):
            message = f"--list には .csv / .tsv / .json のファイルを指定してください: {path}"
            raise NumberListUsageError(f"{message}\n{_BULK_FILE_HINT}" if ext in (".zip", ".xml") else message)
        _check_content(file_content.read_head(path), ext, path)
        text = _decode(p.read_bytes())
        result = cls()
        if ext == ".json":
            result._read_json(text, path, column)
        else:
            result._read_delimited(text, "\t" if ext == ".tsv" else ",", path, column)
        return result

    def write_notes(self, stderr: TextIO) -> None:
        """形式の誤り・空欄・重複を知らせる。"""
        if self._invalid:
            stderr.write(f"注意: 法人番号として正しくない値が {len(self._invalid)} 件ありました（取得しません）。\n")
            for x in self._invalid:
                stderr.write(f"  {x}\n")
        if self._blanks:
            stderr.write(f"注意: 法人番号が空欄の行が {self._blanks} 件ありました。\n")
        if self._duplicates:
            stderr.write(f"注意: 重複した法人番号が {self._duplicates} 件ありました（1 回だけ取得します）。\n")

    def write_not_found(self, found: Container[str], stderr: TextIO) -> None:
        """見つからなかった法人番号を知らせる。"""
        missing = [n for n in self.numbers if n not in found]
        if missing:
            stderr.write(f"注意: 見つからない法人番号が {len(missing)} 件ありました。\n")
            for n in missing:
                stderr.write(f"  {self._locations[n]}: {n}\n")

    def _add(self, value: str | None, location: str) -> None:
        value = (value or "").strip()
        if not value:
            self._blanks += 1
        elif len(value) != 13 or not (value.isascii() and value.isdigit()):
            self._invalid.append(f"{location}: {value}（13 桁の半角数字ではありません）")
        elif not is_valid(value):
            self._invalid.append(f"{location}: {value}（チェックデジットが一致しません）")
        elif value in self._locations:
            self._duplicates += 1
        else:
            self._locations[value] = location
            self.numbers.append(value)

    def _read_delimited(self, text: str, delimiter: str, path: str, column: str | None) -> None:
        reader = csv.reader(io.StringIO(text, newline=""), delimiter=delimiter, strict=True)
        index: int | None = None
        line = 1
        try:
            for row in reader:
                start, line = line, reader.line_num + 1
                if not any(f.strip() for f in row):
                    continue  # 空行
                if index is None:
                    header = [f.strip() for f in row]
                    name = _find_column(header, column)
                    if name is not None:
                        index = header.index(name)
                        continue
                    # 列名の行がなく、法人番号だけが並ぶファイル
                    if column is not None or len(row) > 1:
                        raise _column_not_found(path, column, header)
                    index = 0
                self._add(row[index] if index < len(row) else None, f"{start} 行目")
        except csv.Error as e:
            raise HoujinBangouFormatError(
                f"{path} の {line} 行目を読めません（ダブルクォートの対応が正しくありません）。"
            ) from e

    def _read_json(self, text: str, path: str, column: str | None) -> None:
        try:
            items = json.loads(text, parse_int=str, parse_float=str)
        except (ValueError, RecursionError):
            raise HoujinBangouFormatError(f"JSON として読めません: {path}") from None
        if not isinstance(items, list):
            raise HoujinBangouFormatError(
                f"JSON は、法人番号の配列か、法人番号を含むオブジェクトの配列にしてください: {path}"
            )
        has_object = any(isinstance(x, dict) for x in items)
        keys = list(dict.fromkeys(k for x in items if isinstance(x, dict) for k in x))
        name = _find_column(keys, column)
        if name is None and (column is not None or has_object):
            raise _column_not_found(path, column, keys)
        for i, item in enumerate(items, 1):
            value = item.get(name) if isinstance(item, dict) else item
            if value is None or isinstance(value, str):
                self._add(value, f"{i} 件目")
            else:
                self._invalid.append(f"{i} 件目: 文字列でも数値でもありません")


def _check_content(head: bytes, ext: str, path: str) -> None:
    """先頭だけを見て、一覧ファイルではないものを止める（一括ファイルは 1 GB を超えるので、全体を読む前に調べる）。"""
    content = file_content.describe(head)
    if content == file_content.EMPTY:
        raise NumberListUsageError(f"一覧ファイルが空です: {path}")
    if content is None and _is_bulk_csv(head):
        raise NumberListUsageError(f"--list に指定したのは国税庁の一括ファイルです: {path}\n{_BULK_FILE_HINT}")
    if content in (None, file_content.UTF16) or (content == file_content.JSON and ext == ".json"):
        return
    raise NumberListUsageError(
        f"一覧ファイルが {ext[1:].upper()} ではありません。中身は「{content}」のようです: {path}"
    )


def _is_bulk_csv(head: bytes) -> bool:
    try:
        row = next(csv.reader([_decode(head.split(b"\n", 1)[0])], strict=True), [])
    except csv.Error:
        return False
    return len(row) == CSV_COLUMN_COUNT and file_content.is_thirteen_digits(row[1])


def _find_column(names: list[str], column: str | None) -> str | None:
    candidates = _DEFAULT_COLUMNS if column is None else (column,)
    return next((c for c in candidates if c in names), None)


def _column_not_found(path: str, column: str | None, names: list[str]) -> NumberListUsageError:
    what = (
        "法人番号の列が分かりません。--column で列名を指定してください"
        if column is None
        else f"列「{column}」がありません"
    )
    return NumberListUsageError(f"{what}: {path}（ある列: {', '.join(names)}）")


def _decode(data: bytes) -> str:
    """BOM があればそれに従い、なければ UTF-8、だめなら Shift_JIS とみなす（Excel の CSV に多い）。"""
    if data.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)):
        return data.decode("utf-16", errors="replace")
    if looks_like_utf8(data, end_of_stream=True):
        return data.decode("utf-8-sig")
    return data.decode("cp932", errors="replace")
