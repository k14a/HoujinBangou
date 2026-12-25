"""ファイルの先頭のバイト列から中身の種類を推測する（C# 版 FileContent の移植）。

読めなかったときのメッセージに使う。
"""

from __future__ import annotations

import codecs

EMPTY = "空のファイル"
ZIP = "zip ファイル"
OFFICE = "Excel などの Office ファイル"
XML = "XML ファイル"
JSON = "JSON ファイル"
UTF16 = "UTF-16 のテキスト"

#: 中身の種類を推測するために読むバイト数。
HEAD_BYTES = 64 * 1024


def read_head(path: str) -> bytes:
    """ファイルの先頭を読む。"""
    with open(path, "rb") as f:
        return f.read(HEAD_BYTES)


def describe(head: bytes) -> str | None:
    """中身の種類を返す。CSV などのふつうのテキストか、分からなければ None。"""
    if head.startswith((b"PK\x03\x04", b"PK\x05\x06")):
        return OFFICE if b"[Content_Types].xml" in head else ZIP
    if head.startswith(b"\xd0\xcf\x11\xe0"):
        return OFFICE
    if head.startswith(b"%PDF-"):
        return "PDF ファイル"
    if head.startswith(b"\x1f\x8b"):
        return "gzip ファイル"
    if head.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)):
        return UTF16
    if b"\0" in head:
        return "テキストではないファイル"
    text = head.removeprefix(codecs.BOM_UTF8).lstrip(b" \t\r\n")
    if not text:
        return EMPTY
    if text.startswith(b"<"):
        start = text[:1024].lower()
        return "HTML（Web ページ）" if b"<html" in start or b"<!doctype html" in start else XML
    return JSON if text.startswith((b"{", b"[")) else None


def is_thirteen_digits(value: str | None) -> bool:
    """13 桁の半角数字か（チェックデジットは見ない）。"""
    return value is not None and len(value) == 13 and value.isascii() and value.isdigit()
