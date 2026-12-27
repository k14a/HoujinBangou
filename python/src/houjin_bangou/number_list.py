"""法人番号の一覧ファイル（CSV / TSV / JSON）を読む（CLI の --list 用。C# 版 NumberList の移植）。"""

from __future__ import annotations

from collections.abc import Container
from typing import TextIO

from houjin_bangou import list_file
from houjin_bangou.corporate_number import is_valid

#: --column を省略したときに法人番号の列とみなす列名（先に書いたものを優先）。
_DEFAULT_COLUMNS = ("corporateNumber", "法人番号")

_BULK_FILE_HINT = (
    "国税庁の一括ファイルから取り出すときは、houjin file <一括ファイル> --list <一覧ファイル> の形で指定してください。"
)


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
        ext, text = list_file.load(path, _BULK_FILE_HINT)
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
        index: int | None = None
        for line, row in list_file.read_records(text, delimiter, path):
            if index is None:
                header = [f.strip() for f in row]
                name = list_file.find_column(header, column, _DEFAULT_COLUMNS)
                if name is not None:
                    index = header.index(name)
                    continue
                # 列名の行がなく、法人番号だけが並ぶファイル
                if column is not None or len(row) > 1:
                    raise _column_not_found(path, column, header)
                index = 0
            self._add(row[index] if index < len(row) else None, f"{line} 行目")

    def _read_json(self, text: str, path: str, column: str | None) -> None:
        items = list_file.parse_json_array(text, path, "法人番号")
        has_object = any(isinstance(x, dict) for x in items)
        keys = list_file.json_keys(items)
        name = list_file.find_column(keys, column, _DEFAULT_COLUMNS)
        if name is None and (column is not None or has_object):
            raise _column_not_found(path, column, keys)
        for i, item in enumerate(items, 1):
            value = item.get(name) if isinstance(item, dict) else item
            if value is None or isinstance(value, str):
                self._add(value, f"{i} 件目")
            else:
                self._invalid.append(f"{i} 件目: 文字列でも数値でもありません")


def _column_not_found(path: str, column: str | None, names: list[str]) -> list_file.ListFileUsageError:
    return list_file.column_not_found(path, column, names, "法人番号", "--column")
