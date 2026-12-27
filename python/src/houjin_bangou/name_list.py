"""会社名の一覧ファイル（CSV / TSV / JSON）を読む（houjin match 用。C# 版 NameList の移植）。"""

from __future__ import annotations

from dataclasses import dataclass

from houjin_bangou import list_file

#: 列名のオプションを省略したときに使う列名（先に書いたものを優先）。
_NAME_COLUMNS = ("name", "会社名", "商号又は名称", "商号", "名称", "法人名", "企業名", "取引先名")
_ADDRESS_COLUMNS = ("address", "住所", "所在地", "本社所在地")

_BULK_FILE_HINT = (
    "会社名の一覧から法人番号を探すときは、houjin match <一括ファイル> --list <一覧ファイル> の形で指定してください。"
)


@dataclass(frozen=True, slots=True)
class NameEntry:
    """一覧ファイルの 1 社分。``row`` は CSV / TSV では行番号、JSON では何件目か（1 始まり）。住所がなければ空文字。"""

    row: int
    name: str
    address: str


class NameList:
    """一覧ファイルを読んだ結果。``blanks`` は会社名が空欄で、探さない行の数。"""

    def __init__(self) -> None:
        self.entries: list[NameEntry] = []
        self.blanks = 0

    @classmethod
    def read(cls, path: str, name_column: str | None, address_column: str | None) -> NameList:
        ext, text = list_file.load(path, _BULK_FILE_HINT)
        result = cls()
        if ext == ".json":
            result._read_json(text, path, name_column, address_column)
        else:
            result._read_delimited(text, "\t" if ext == ".tsv" else ",", path, name_column, address_column)
        return result

    def _add(self, row: int, name: object, address: object) -> None:
        name = name.strip() if isinstance(name, str) else ""
        if name:
            self.entries.append(NameEntry(row, name, address.strip() if isinstance(address, str) else ""))
        else:
            self.blanks += 1

    def _read_delimited(
        self, text: str, delimiter: str, path: str, name_column: str | None, address_column: str | None
    ) -> None:
        name_index: int | None = None
        address_index: int | None = None
        for line, row in list_file.read_records(text, delimiter, path):
            if name_index is None:
                header = [f.strip() for f in row]
                name, address = _find_columns(header, name_column, address_column, path, required=len(row) > 1)
                if name is not None:
                    name_index = header.index(name)
                    address_index = None if address is None else header.index(address)
                    continue
                name_index = 0  # 列名の行がなく、会社名だけが並ぶファイル
            self._add(line, _field(row, name_index), _field(row, address_index))

    def _read_json(self, text: str, path: str, name_column: str | None, address_column: str | None) -> None:
        items = list_file.parse_json_array(text, path, "会社名")
        keys = list_file.json_keys(items)
        name, address = _find_columns(keys, name_column, address_column, path, required=bool(keys))
        for i, item in enumerate(items, 1):
            if isinstance(item, dict):
                self._add(i, item.get(name), item.get(address))
            else:
                self._add(i, item, None)


def _field(row: list[str], index: int | None) -> str | None:
    return row[index] if index is not None and index < len(row) else None


def _find_columns(
    names: list[str], name_column: str | None, address_column: str | None, path: str, *, required: bool
) -> tuple[str | None, str | None]:
    name = list_file.find_column(names, name_column, _NAME_COLUMNS)
    if name is None and (required or name_column is not None):
        raise list_file.column_not_found(path, name_column, names, "会社名", "--name-column")
    address = list_file.find_column(names, address_column, _ADDRESS_COLUMNS)
    if address is None and address_column is not None:
        raise list_file.column_not_found(path, address_column, names, "住所", "--address-column")
    return name, address
