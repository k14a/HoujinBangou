"""法人番号公表サイトの一括ファイル（全件データ・差分データ）を読む（C# 版 CorporationFile の移植）。

zip のまま、または展開済みの CSV / XML を 1 件ずつ :class:`~houjin_bangou.models.Corporation` として返す。
項目と並びは Web-API Ver.4 と同じ（CSV はヘッダー行なしの 30 列、XML はヘッダー要素なし）。
"""

from __future__ import annotations

import csv
import io
import zipfile
import zlib
from collections.abc import Callable, Iterator
from enum import StrEnum
from os import PathLike
from pathlib import Path
from typing import IO
from xml.etree.ElementTree import ParseError

import defusedxml.ElementTree as SafeET
from defusedxml.common import DefusedXmlException

from houjin_bangou import file_content
from houjin_bangou.errors import BulkFileErrorReason, BulkFileFormatError, HoujinBangouFormatError
from houjin_bangou.models import FIELD_NAMES, Corporation
from houjin_bangou.xml_parser import _local, build_corporation, parse_corporation

#: CSV 1 行の列数。
CSV_COLUMN_COUNT = 30

_NOT_BULK = BulkFileErrorReason.NOT_BULK_FILE
_CORRUPTED = BulkFileErrorReason.CORRUPTED

#: zip の中のデータが壊れているときなどに zipfile が投げる例外（RuntimeError は暗号化された zip）。
ZIP_ERRORS = (zipfile.BadZipFile, zlib.error, EOFError, NotImplementedError, RuntimeError)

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
    for source in _read_sources(Path(path), CsvEncoding(csv_encoding), on_csv_encoding):
        yield from source


def check_file_format(path: str | PathLike[str], *, csv_encoding: CsvEncoding | str = CsvEncoding.AUTO) -> None:
    """一括ファイルとして読める形式かを調べ、違えば :class:`BulkFileFormatError` を投げる。

    中の CSV・XML ごとに最初の 1 件だけを読むので、大きなファイルでもすぐに終わる
    （途中の壊れは :func:`read_file` で読むときに分かる）。
    """
    for source in _read_sources(Path(path), CsvEncoding(csv_encoding), None):
        next(source, None)


def detect_format(path: str | PathLike[str]) -> CsvEncoding | None:
    """一括ファイルの形式を、先頭だけを読んで調べる（同じ名前で 3 つの形式があり、名前では分からない）。

    CSV なら文字コード（UTF8 か SHIFT_JIS）、XML なら None。
    """
    p = Path(path)
    if p.suffix.lower() == ".zip":
        with _open_zip(p) as zf:
            name = _data_entries(zf, p)[0]
            if _kind(name) == ".xml":
                return None
            try:
                with zf.open(name) as f:
                    head = f.read(file_content.HEAD_BYTES)
            except ZIP_ERRORS as e:
                raise _broken_entry(f"{p.name} の中の {name}") from e
    elif _kind(p.name) == ".xml":
        return None
    else:
        head = file_content.read_head(str(p))
    is_utf8 = looks_like_utf8(head, end_of_stream=len(head) < file_content.HEAD_BYTES)
    return CsvEncoding.UTF8 if is_utf8 else CsvEncoding.SHIFT_JIS


def _read_sources(
    p: Path, encoding: CsvEncoding, on_csv_encoding: EncodingCallback | None
) -> Iterator[Iterator[Corporation]]:
    """ファイル（zip なら中の CSV・XML ごと）を読むイテレーターを順に返す。"""
    if p.suffix.lower() == ".zip":
        with _open_zip(p) as zf:
            for name in _data_entries(zf, p):
                label = f"{p.name} の中の {name}"
                try:
                    stream = zf.open(name)
                except ZIP_ERRORS as e:
                    raise _broken_entry(label) from e
                with stream:
                    yield _read_stream(stream, name, label, encoding, on_csv_encoding)
    elif _kind(p.name) is not None:
        with p.open("rb") as f:
            yield _read_stream(f, p.name, p.name, encoding, on_csv_encoding)
    else:
        raise BulkFileFormatError(
            f"対応していないファイルです（.zip / .csv / .xml を指定してください）: {p}", _NOT_BULK
        )


def _open_zip(p: Path) -> zipfile.ZipFile:
    try:
        return zipfile.ZipFile(p)
    except zipfile.BadZipFile as e:
        content = file_content.describe(file_content.read_head(str(p)))
        if content == file_content.EMPTY:
            raise BulkFileFormatError(f"{p.name} は空のファイルです。", _CORRUPTED) from e
        if content in (file_content.ZIP, file_content.OFFICE):
            raise BulkFileFormatError(f"{p.name} は zip として読めません（途中で切れています）。", _CORRUPTED) from e
        detail = "" if content is None else f"中身は「{content}」のようです。"
        raise BulkFileFormatError(f"{p.name} は zip ではありません。{detail}", _NOT_BULK) from e


def _data_entries(zf: zipfile.ZipFile, p: Path) -> list[str]:
    names = zf.namelist()
    if "[Content_Types].xml" in names:
        raise BulkFileFormatError(f"{p.name} の中身は「{file_content.OFFICE}」のようです。", _NOT_BULK)
    entries = sorted(n for n in names if is_data_entry(n))
    if entries:
        return entries
    if any(n.lower().endswith(".zip") for n in names):
        raise BulkFileFormatError(
            f"{p.name} の中に zip が入っています。展開して、中の zip を指定してください。", _NOT_BULK
        )
    raise BulkFileFormatError(f"zip の中に CSV / XML ファイルがありません: {p}", _NOT_BULK)


def _broken_entry(label: str) -> BulkFileFormatError:
    return BulkFileFormatError(
        f"{label} を取り出せません（zip が壊れているか、対応していない圧縮方式です）。", _CORRUPTED
    )


def read_csv(
    stream: IO[bytes],
    encoding: CsvEncoding | str = CsvEncoding.AUTO,
    *,
    name: str = "(stream)",
    on_csv_encoding: EncodingCallback | None = None,
) -> Iterator[Corporation]:
    """CSV（ヘッダー行なし・30 列）をバイナリストリームから読む。"""
    return _read_csv(stream, name, name, CsvEncoding(encoding), on_csv_encoding)


def _read_csv(
    stream: IO[bytes], name: str, label: str, enc: CsvEncoding, on_csv_encoding: EncodingCallback | None
) -> Iterator[Corporation]:
    try:
        head = stream.read(file_content.HEAD_BYTES)
    except ZIP_ERRORS as e:
        raise _broken_entry(label) from e
    if enc is CsvEncoding.AUTO:
        is_sjis = not looks_like_utf8(head, end_of_stream=len(head) < file_content.HEAD_BYTES)
    else:
        is_sjis = enc is CsvEncoding.SHIFT_JIS

    raw = _PrefixedStream(head, stream)
    text = io.TextIOWrapper(io.BufferedReader(raw, 1 << 16), encoding="cp932" if is_sjis else "utf-8-sig", newline="")
    reader = csv.reader(text, strict=True)
    first = True
    line = 0  # 読み終えた最後の行

    def not_csv() -> BulkFileFormatError | None:
        """最初の行から読めないときは、別のファイルを指定したとみて、中身が何かを伝える。"""
        content = file_content.describe(head) if first else None
        if content is None:
            return None
        return BulkFileFormatError(f"{label} は CSV ではありません。中身は「{content}」のようです。", _NOT_BULK)

    try:
        for row in reader:
            line = reader.line_num
            if not row or row == [""]:
                continue  # 空行
            try:
                c = _from_row(row, label, line)
            except HoujinBangouFormatError as e:
                if first:
                    if error := not_csv():
                        raise error from None
                    if kind := _describe_csv(row):
                        raise BulkFileFormatError(
                            f"{label} は国税庁の一括ファイルではありません。{kind}のようです。", _NOT_BULK
                        ) from None
                raise BulkFileFormatError(str(e), _NOT_BULK if first else _CORRUPTED) from None
            if first:
                if on_csv_encoding is not None:
                    on_csv_encoding(name, is_sjis)
                first = False
            yield c
    except csv.Error as e:
        raise not_csv() or BulkFileFormatError(
            f"{label} の {line + 1} 行目を CSV として読めません（ダブルクォートの対応が正しくありません）。",
            _NOT_BULK if first else _CORRUPTED,
        ) from e
    except UnicodeDecodeError as e:
        encoding_name = "Shift_JIS" if is_sjis else "UTF-8"
        note = "" if enc is CsvEncoding.AUTO else "（文字コードの指定が違う可能性があります）"
        raise not_csv() or BulkFileFormatError(
            f"{label} に {encoding_name} として読めない文字があります{note}。", _CORRUPTED
        ) from e
    except ZIP_ERRORS as e:
        raise _broken_entry(label) from e
    finally:
        text.detach()
    if first:
        raise BulkFileFormatError(f"{label} は空のファイルです。", _CORRUPTED)


def _from_row(row: list[str], label: str, line: int) -> Corporation:
    if len(row) != CSV_COLUMN_COUNT:
        raise HoujinBangouFormatError(
            f"{label} の {line} 行目の列数が {len(row)} です（{CSV_COLUMN_COUNT} 列のはず）。"
        )
    if not file_content.is_thirteen_digits(row[1]):
        raise HoujinBangouFormatError(f"{label} の {line} 行目 2 列目が 13 桁の法人番号ではありません: {row[1]}")
    return build_corporation(dict(zip(_XML_NAMES, row, strict=True)).get, _CsvLocation(label, line))


def _describe_csv(row: list[str]) -> str | None:
    """一括ファイルではない CSV の最初の行から、よくある取り違えを見つける。"""
    if row[0] == "sequenceNumber":
        return "houjin が出力した CSV"
    if any(f.strip() in ("法人番号", "corporateNumber") for f in row) or (
        len(row) == 1 and file_content.is_thirteen_digits(row[0].strip())
    ):
        return "法人番号の一覧ファイル"
    return None


def read_xml(stream: IO[bytes], *, name: str = "(stream)") -> Iterator[Corporation]:
    """XML（ルート corporations の直下に corporation が並ぶ形式）をストリームから 1 件ずつ読む。

    Web-API 応答のヘッダー要素（lastUpdateDate など）は読み飛ばす。DTD・外部実体は拒否する。
    """
    head = b""
    root = None
    depth = 0
    first = True
    try:
        head = stream.read(file_content.HEAD_BYTES)
        source = io.BufferedReader(_PrefixedStream(head, stream), 1 << 16)
        for event, elem in SafeET.iterparse(source, events=("start", "end"), forbid_dtd=True):
            if event == "start":
                depth += 1
                if root is None:
                    root = elem
                    if _local(elem.tag) != "corporations":
                        raise BulkFileFormatError(
                            f"{name} のルート要素が corporations ではありません: {_local(elem.tag)}", _NOT_BULK
                        )
                continue
            depth -= 1
            if depth == 1 and root is not None:
                if _local(elem.tag) == "corporation":
                    reason = _NOT_BULK if first else _CORRUPTED
                    try:
                        c = parse_corporation(elem)
                    except HoujinBangouFormatError as e:
                        raise BulkFileFormatError(f"{name} の {e}", reason) from e
                    if not file_content.is_thirteen_digits(c.corporate_number):
                        raise BulkFileFormatError(
                            f"{name} の corporateNumber が 13 桁の法人番号ではありません: {c.corporate_number}", reason
                        )
                    yield c
                    first = False
                root.clear()  # 読み終えた要素を捨ててメモリを抑える
    except (ParseError, DefusedXmlException) as e:
        raise xml_error(e, name, file_content.describe(head) if first else file_content.XML) from e
    except ZIP_ERRORS as e:
        raise _broken_entry(name) from e


def xml_error(error: Exception, label: str, content: str | None) -> BulkFileFormatError:
    """XML として読めなかったときの例外を作る。``content`` は :func:`file_content.describe` の結果。"""
    if content == file_content.XML:
        line = error.position[0] if isinstance(error, ParseError) else 1
        return BulkFileFormatError(f"{label} の {line} 行目付近を XML として読めません。", _CORRUPTED)
    if content == file_content.EMPTY:
        return BulkFileFormatError(f"{label} は空のファイルです。", _CORRUPTED)
    detail = "" if content is None else f"中身は「{content}」のようです。"
    return BulkFileFormatError(f"{label} は XML ではありません。{detail}", _NOT_BULK)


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


def is_data_entry(name: str) -> bool:
    """zip の中のデータファイルか。macOS が zip に入れる付属ファイル（__MACOSX/、._ で始まる名前）は除く。"""
    return _kind(name) is not None and not name.startswith("__MACOSX/") and not Path(name).name.startswith("._")


def _read_stream(
    stream: IO[bytes], name: str, label: str, encoding: CsvEncoding, on_csv_encoding: EncodingCallback | None
) -> Iterator[Corporation]:
    if _kind(name) == ".csv":
        return _read_csv(stream, name, label, encoding, on_csv_encoding)
    return read_xml(stream, name=label)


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
