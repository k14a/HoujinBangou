"""法人番号公表サイトの一括ファイル（全件データ・差分データ）を読む（C# 版 CorporationFile の移植）。

zip のまま、または展開済みの CSV / XML を 1 件ずつ :class:`~houjin_bangou.models.Corporation` として返す。
項目と並びは Web-API Ver.4 と同じ（CSV はヘッダー行なしの 30 列、XML はヘッダー要素なし）。
"""

from __future__ import annotations

import csv
import io
import zipfile
from collections.abc import Callable, Iterator
from enum import StrEnum
from os import PathLike
from pathlib import Path
from typing import IO

import defusedxml.ElementTree as SafeET

from houjin_bangou.errors import HoujinBangouFormatError
from houjin_bangou.models import FIELD_NAMES, Corporation
from houjin_bangou.xml_parser import _local, build_corporation, parse_corporation

#: CSV 1 行の列数。
CSV_COLUMN_COUNT = 30

_DETECT_BYTES = 64 * 1024
_XML_NAMES = [x for x, _ in FIELD_NAMES]
_COLUMN = {x: i + 1 for i, x in enumerate(_XML_NAMES)}


class CsvEncoding(StrEnum):
    """CSV の文字コードの指定方法。"""

    AUTO = "auto"
    """先頭を読んで UTF-8 か Shift_JIS かを判定する（既定）。"""
    UTF8 = "utf8"
    """UTF-8（Unicode 版。BOM の有無は問わない）。"""
    SHIFT_JIS = "sjis"
    """Shift_JIS（JIS 第一・第二水準版。cp932 として読む）。"""


#: CSV の文字コードが決まったときに呼ばれる関数（ファイル名, Shift_JIS なら True）。
EncodingCallback = Callable[[str, bool], None]


def read_file(
    path: str | PathLike[str],
    *,
    csv_encoding: CsvEncoding | str = CsvEncoding.AUTO,
    on_csv_encoding: EncodingCallback | None = None,
) -> Iterator[Corporation]:
    """ファイルを読む。拡張子で形式を判断する（.zip / .csv / .xml）。

    zip の中の CSV・XML はエントリ名の順に読み、署名ファイル（.asc）などは読み飛ばす。
    Shift_JIS 版は JIS 第一・第二水準にない文字が置き換えられているため、``on_csv_encoding`` で警告を出す用途を想定。
    """
    p = Path(path)
    encoding = CsvEncoding(csv_encoding)
    ext = p.suffix.lower()
    if ext == ".zip":
        with zipfile.ZipFile(p) as zf:
            names = sorted(n for n in zf.namelist() if _kind(n) is not None)
            if not names:
                raise HoujinBangouFormatError(f"zip の中に CSV / XML ファイルがありません: {p}")
            for name in names:
                with zf.open(name) as stream:
                    yield from _read_stream(stream, name, encoding, on_csv_encoding)
    elif ext in (".csv", ".xml"):
        with p.open("rb") as stream:
            yield from _read_stream(stream, p.name, encoding, on_csv_encoding)
    else:
        raise HoujinBangouFormatError(f"対応していないファイルです（.zip / .csv / .xml を指定してください）: {p}")


def read_csv(
    stream: IO[bytes],
    encoding: CsvEncoding | str = CsvEncoding.AUTO,
    *,
    name: str = "(stream)",
    on_csv_encoding: EncodingCallback | None = None,
) -> Iterator[Corporation]:
    """CSV（ヘッダー行なし・30 列）をバイナリストリームから読む。"""
    enc = CsvEncoding(encoding)
    head = stream.read(_DETECT_BYTES)
    if enc is CsvEncoding.AUTO:
        is_sjis = not looks_like_utf8(head, end_of_stream=len(head) < _DETECT_BYTES)
    else:
        is_sjis = enc is CsvEncoding.SHIFT_JIS
    if on_csv_encoding is not None:
        on_csv_encoding(name, is_sjis)

    raw = _PrefixedStream(head, stream)
    text = io.TextIOWrapper(io.BufferedReader(raw, 1 << 16), encoding="cp932" if is_sjis else "utf-8-sig", newline="")
    reader = csv.reader(text, strict=True)
    try:
        for row in reader:
            if not row or row == [""]:
                continue  # 空行
            if len(row) != CSV_COLUMN_COUNT:
                raise HoujinBangouFormatError(
                    f"{name} の {reader.line_num} 行目の列数が {len(row)} です（{CSV_COLUMN_COUNT} 列のはず）。"
                )
            values = dict(zip(_XML_NAMES, row, strict=True))
            yield build_corporation(values.get, _CsvLocation(name, reader.line_num))
    except csv.Error as e:
        raise HoujinBangouFormatError(f"{name} の {reader.line_num} 行目を CSV として読めません: {e}") from e
    finally:
        text.detach()


def read_xml(stream: IO[bytes]) -> Iterator[Corporation]:
    """XML（ルート corporations の直下に corporation が並ぶ形式）をストリームから 1 件ずつ読む。

    Web-API 応答のヘッダー要素（lastUpdateDate など）は読み飛ばす。DTD・外部実体は拒否する。
    """
    events = SafeET.iterparse(stream, events=("start", "end"), forbid_dtd=True)
    root = None
    depth = 0
    for event, elem in events:
        if event == "start":
            depth += 1
            if root is None:
                root = elem
                if _local(elem.tag) != "corporations":
                    raise HoujinBangouFormatError(f"ルート要素が corporations ではありません: {_local(elem.tag)}")
            continue
        depth -= 1
        if depth == 1 and root is not None:
            if _local(elem.tag) == "corporation":
                yield parse_corporation(elem)
            root.clear()  # 読み終えた要素を捨ててメモリを抑える


def looks_like_utf8(data: bytes, *, end_of_stream: bool) -> bool:
    """UTF-8 として正しく読めるか。途中で切れた末尾の 1 文字は判定から外す。"""
    if not end_of_stream:
        cut = len(data)
        for i in range(1, min(3, len(data)) + 1):
            b = data[-i]
            if b & 0xC0 == 0x80:
                continue  # 継続バイト
            if b & 0x80:
                cut = len(data) - i  # 先頭バイト: ここから後ろを捨てる
            break
        data = data[:cut]
    try:
        data.decode("utf-8")
    except UnicodeDecodeError:
        return False
    return True


def _kind(name: str) -> str | None:
    ext = Path(name).suffix.lower()
    return ext if ext in (".csv", ".xml") else None


def _read_stream(
    stream: IO[bytes], name: str, encoding: CsvEncoding, on_csv_encoding: EncodingCallback | None
) -> Iterator[Corporation]:
    if _kind(name) == ".csv":
        return read_csv(stream, encoding, name=name, on_csv_encoding=on_csv_encoding)
    return read_xml(stream)


class _CsvLocation:
    """エラーメッセージ用に「ファイル名の N 行目 M 列目」を返す。"""

    def __init__(self, name: str, line: int) -> None:
        self._name = name
        self._line = line

    def __call__(self, xml_name: str) -> str:
        return f"{self._name} の {self._line} 行目 {_COLUMN[xml_name]} 列目"


class _PrefixedStream(io.RawIOBase):
    """先に読んだバイト列のあとに、元のストリームの続きを返すストリーム。"""

    def __init__(self, prefix: bytes, inner: IO[bytes]) -> None:
        self._prefix = memoryview(prefix)
        self._inner = inner

    def readable(self) -> bool:
        return True

    def readinto(self, buffer: memoryview) -> int:  # type: ignore[override]
        if self._prefix:
            n = min(len(buffer), len(self._prefix))
            buffer[:n] = self._prefix[:n]
            self._prefix = self._prefix[n:]
            return n
        data = self._inner.read(len(buffer))
        buffer[: len(data)] = data
        return len(data)
