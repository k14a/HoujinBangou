"""一括ファイルの OpenPGP 署名（.asc）を国税庁の公開鍵で確かめる（C# 版 BulkFileSignature.cs の移植）。

外部ライブラリは使わない（標準ライブラリの hashlib と整数演算だけで RSA 署名を確かめる）。
一括ファイルの zip には、中の CSV・XML ごとに分離署名（例: diff_20261208.csv.asc）が入っている。
署名は OpenPGP v4・RSA・SHA-256（2026-12-08 の差分ファイルで確認）。
"""

from __future__ import annotations

import base64
import binascii
import hashlib
import hmac
import os
import zipfile
from collections.abc import Iterator
from dataclasses import dataclass
from datetime import UTC, datetime
from enum import Enum
from functools import lru_cache
from os import PathLike
from typing import IO

from houjin_bangou.bulk_file import is_data_entry

PUBLIC_KEY_FINGERPRINT = "F4109E821F0DE67C4BA1947C4BCD87A24D615230"
"""国税庁の公開鍵のフィンガープリント（法人番号公表サイトの掲載値。鍵ID 4D615230、RSA 2048bit、有効期限なし）。"""

PUBLIC_KEY_ARMORED = """\
-----BEGIN PGP PUBLIC KEY BLOCK-----

xsBNBFVQE0cBCADQVrjUJHr1lpnYlRK/aPT5XODrmTqL5rMvcF0phixyvVrkEjZ5
sa4GqKoQeOpxlJjONFuju+g3PL+xSXpPms9lQMGcOA1S3bZhLnmQz1jGGN0aEmE/
vu0aYWXL/UGxjQxIeAuRk/GMiK+XcQX8CBXjbU73/aPR5U9XK0oUYAprm/idf997
L8BV55VPizcUDOPi1NnmT52QlpuKJ0ni7tWLtXHoyWtymgI1+v+7LP+Ovec9bzFu
Y5ECBUKc2ZD8qHi9FNNuvsuhFruGWFS/G6X8WtXg8uM87WRoCZmXnoGN7geoxw9c
MvKSBSTRJeHwajrGoRe/xU0deXISqpvSEOMvABEBAAHNJE5hdGlvbmFsIFRheCBB
Z2VuY3kgQ29ycG9yYXRlIE51bWJlcsLAeAQTAQIAIgUCVVATRwIbAwYLCQgHAwIG
FQgCCQoLBBYCAwECHgECF4AACgkQS82Hok1hUjCwZAgAiABGDrVclbtW9Z8CySUB
m1BSpFG3oZbLDAfY+xbnyntfJ4scWSBNi5/kYcg/ACd1YoU5AIDL8PvXgRJIOTEH
srbFs5dxRfFeil533jpKpdS1TYmCgOxGetIDjSFYwNw0MH5HRSILLhUCNER6k21f
hjvbCGwRhpnJ34INHEjtg8zuRke5tw7IG69PL3sUXXY1rUxfdyTxvEpHyWDHzfc6
stHPEOTSOANeksUO3SIGnVoN4xD7xdpdF/n4IxExGkD0m8N+l/kEyynZ88dv3ATI
bopVgQ+FM7tgKQExLWxmcNTls9LIVOzYOyxYuOAsY+N0B6gMJZ71+uulH6YaP0VY
7Q==
=GIkq
-----END PGP PUBLIC KEY BLOCK-----
"""
"""国税庁の公開鍵（"National Tax Agency Corporate Number"）。"""


class SignatureStatus(Enum):
    """署名の確認結果。"""

    VALID = "valid"
    """国税庁の鍵による正しい署名。"""
    INVALID = "invalid"
    """署名が合わない（ファイルが壊れているか、書き換えられている）。"""
    MISSING = "missing"
    """署名ファイル（.asc）がない。"""


@dataclass(frozen=True, slots=True)
class SignatureCheck:
    """1 つのデータファイル（CSV / XML）の署名の確認結果。"""

    name: str
    """データファイルの名前（zip の中ならエントリ名）。"""
    status: SignatureStatus
    """結果。"""
    signed_at: datetime | None = None
    """署名した日時（UTC）。署名が読めた場合のみ。"""
    reason: str | None = None
    """INVALID の理由。"""


# hash アルゴリズム番号 → (hashlib の名前, PKCS#1 v1.5 の DigestInfo の先頭)
_HASHES = {
    8: ("sha256", bytes.fromhex("3031300d060960864801650304020105000420")),
    9: ("sha384", bytes.fromhex("3041300d060960864801650304020205000430")),
    10: ("sha512", bytes.fromhex("3051300d060960864801650304020305000440")),
}


def verify_signature(name: str, data: IO[bytes], signature: IO[bytes]) -> SignatureCheck:
    """データと署名（.asc の中身）を受け取り、国税庁の鍵による正しい署名かを確かめる。"""
    try:
        sig = _Signature.parse(_dearmor(signature.read().decode("ascii", errors="replace")))
    except _FormatError as e:
        return SignatureCheck(name, SignatureStatus.INVALID, reason=f"署名ファイルを読めません（{e}）")
    except IndexError:
        return SignatureCheck(name, SignatureStatus.INVALID, reason="署名ファイルを読めません（途中で切れています）")
    if sig.key_algorithm != 1:
        return SignatureCheck(
            name,
            SignatureStatus.INVALID,
            sig.created_at,
            f"対応していない署名方式です（公開鍵アルゴリズム {sig.key_algorithm}）",
        )
    if sig.hash_algorithm not in _HASHES:
        return SignatureCheck(
            name, SignatureStatus.INVALID, sig.created_at, f"対応していないハッシュです（{sig.hash_algorithm}）"
        )

    hash_name, digest_info = _HASHES[sig.hash_algorithm]
    h = hashlib.new(hash_name)
    while chunk := data.read(1 << 16):
        h.update(chunk)
    h.update(sig.hashed_trailer)
    digest = h.digest()

    if digest[:2] != sig.digest_prefix:
        return SignatureCheck(name, SignatureStatus.INVALID, sig.created_at, "データが署名と一致しません")
    key = _public_key()
    k = (key.n.bit_length() + 7) // 8
    s = int.from_bytes(sig.rsa_signature, "big")
    if s >= key.n:
        return SignatureCheck(name, SignatureStatus.INVALID, sig.created_at, "国税庁の鍵による署名ではありません")
    em = pow(s, key.e, key.n).to_bytes(k, "big")
    t = digest_info + digest
    expected = b"\x00\x01" + b"\xff" * (k - len(t) - 3) + b"\x00" + t
    if not hmac.compare_digest(em, expected):
        return SignatureCheck(name, SignatureStatus.INVALID, sig.created_at, "国税庁の鍵による署名ではありません")
    return SignatureCheck(name, SignatureStatus.VALID, sig.created_at)


def verify_file_signatures(path: str | PathLike[str]) -> list[SignatureCheck]:
    """一括ファイルの署名を確かめる。

    zip なら中の CSV・XML ごとに、同じ zip の中の「名前 + .asc」で確かめる。
    展開済みの CSV・XML なら、同じフォルダの「ファイル名 + .asc」で確かめる。
    """
    path = os.fspath(path)
    if path.lower().endswith(".zip"):
        return verify_zip_signatures(path)
    name = os.path.basename(path)
    if not os.path.isfile(path + ".asc"):
        return [SignatureCheck(name, SignatureStatus.MISSING)]
    with open(path, "rb") as data, open(path + ".asc", "rb") as asc:
        return [verify_signature(name, data, asc)]


def verify_zip_signatures(path: str) -> list[SignatureCheck]:
    """zip の中の CSV・XML ごとに署名を確かめる。拡張子は見ない。"""
    results: list[SignatureCheck] = []
    with zipfile.ZipFile(path) as z:
        names = set(z.namelist())
        for entry in sorted(filter(is_data_entry, names)):
            if entry + ".asc" not in names:
                results.append(SignatureCheck(entry, SignatureStatus.MISSING))
                continue
            with z.open(entry) as data, z.open(entry + ".asc") as asc:
                results.append(verify_signature(entry, data, asc))
    return results


# ---- OpenPGP（RFC 4880）の最小限の読み込み ----


class _FormatError(ValueError):
    pass


@dataclass(frozen=True)
class _PublicKey:
    n: int
    e: int


@lru_cache(maxsize=1)
def _public_key() -> _PublicKey:
    """埋め込んだ国税庁の公開鍵。"""
    return _parse_public_key(PUBLIC_KEY_ARMORED, PUBLIC_KEY_FINGERPRINT)


def _parse_public_key(armored: str, expected_fingerprint: str | None = None) -> _PublicKey:
    """公開鍵（v4・RSA）を読む。expected_fingerprint を渡すと、フィンガープリントが違えばエラーにする。"""
    tag, body = next(_read_packets(_dearmor(armored)))
    if tag != 6 or body[0] != 4 or body[5] != 1:
        raise _FormatError("公開鍵は v4 の RSA 鍵である必要があります。")
    pos = 6
    n, pos = _read_mpi(body, pos)
    e, pos = _read_mpi(body, pos)
    # フィンガープリント = SHA-1(0x99 || 2 バイトの長さ || 公開鍵パケットの本体)
    fingerprint = hashlib.sha1(b"\x99" + len(body).to_bytes(2, "big") + body).hexdigest().upper()
    if expected_fingerprint is not None and fingerprint != expected_fingerprint:
        raise RuntimeError(f"埋め込んだ公開鍵のフィンガープリントが掲載値と違います: {fingerprint}")
    return _PublicKey(int.from_bytes(n, "big"), int.from_bytes(e, "big"))


@dataclass(frozen=True)
class _Signature:
    key_algorithm: int
    hash_algorithm: int
    hashed_trailer: bytes
    digest_prefix: bytes
    rsa_signature: bytes
    created_at: datetime | None

    @classmethod
    def parse(cls, packets: bytes) -> _Signature:
        try:
            tag, body = next(_read_packets(packets))
        except StopIteration:
            raise _FormatError("署名パケットがありません") from None
        if tag != 2:
            raise _FormatError("署名パケットがありません")
        if len(body) < 6 or body[0] != 4:
            raise _FormatError("v4 の署名ではありません")
        if body[1] != 0x00:
            raise _FormatError(f"バイナリ文書への署名ではありません（種類 0x{body[1]:02x}）")
        hashed_length = (body[4] << 8) | body[5]
        hashed_end = 6 + hashed_length
        created = _find_creation_time(body[6:hashed_end])
        # ハッシュの対象: データ || 署名パケットの先頭からハッシュ対象サブパケットの終わりまで || 0x04 0xFF || その長さ
        trailer = body[:hashed_end] + b"\x04\xff" + hashed_end.to_bytes(4, "big")
        pos = hashed_end
        unhashed_length = (body[pos] << 8) | body[pos + 1]
        pos += 2 + unhashed_length
        prefix = body[pos : pos + 2]
        pos += 2
        rsa, pos = _read_mpi(body, pos)
        return cls(body[2], body[3], trailer, prefix, rsa, created)


def _find_creation_time(subpackets: bytes) -> datetime | None:
    pos = 0
    while pos < len(subpackets):
        length, pos = _read_subpacket_length(subpackets, pos)
        if length < 1 or pos + length > len(subpackets):
            raise _FormatError("サブパケットが壊れています")
        if subpackets[pos] & 0x7F == 2 and length == 5:
            return datetime.fromtimestamp(int.from_bytes(subpackets[pos + 1 : pos + 5], "big"), tz=UTC)
        pos += length
    return None


def _dearmor(text: str) -> bytes:
    """ASCII armor を外して中身のバイト列を返す。"""
    lines = [line.strip() for line in text.replace("\r", "").split("\n")]
    begin = next((i for i, line in enumerate(lines) if line.startswith("-----BEGIN PGP ")), -1)
    end = next((i for i, line in enumerate(lines) if line.startswith("-----END PGP ")), -1)
    if begin < 0 or end < begin:
        raise _FormatError("ASCII armor ではありません")
    i = begin + 1
    while i < end and lines[i]:  # ヘッダー（Version: など）は空行まで
        i += 1
    body: list[str] = []
    for line in lines[i + 1 : end]:
        if line.startswith("="):
            break  # チェックサム
        body.append(line)
    try:
        return base64.b64decode("".join(body), validate=True)
    except (binascii.Error, ValueError):
        raise _FormatError("Base64 として読めません") from None


def _read_packets(data: bytes) -> Iterator[tuple[int, bytes]]:
    """パケットを順に読む（タグと本体）。"""
    pos = 0
    while pos < len(data):
        header = data[pos]
        pos += 1
        if header & 0x80 == 0:
            raise _FormatError("パケットの先頭が不正です")
        if header & 0x40:
            tag = header & 0x3F
            first = data[pos]
            pos += 1
            if first < 192:
                length = first
            elif first < 224:
                length = ((first - 192) << 8) + data[pos] + 192
                pos += 1
            elif first == 255:
                length = int.from_bytes(data[pos : pos + 4], "big")
                pos += 4
            else:
                raise _FormatError("部分長のパケットには対応していません")
        else:
            tag = (header >> 2) & 0x0F
            kind = header & 0x03
            if kind == 3:
                raise _FormatError("長さ不定のパケットには対応していません")
            size = (1, 2, 4)[kind]
            if pos + size > len(data):
                raise IndexError
            length = int.from_bytes(data[pos : pos + size], "big")
            pos += size
        if pos + length > len(data):
            raise _FormatError("パケットの長さが不正です")
        yield tag, data[pos : pos + length]
        pos += length


def _read_mpi(data: bytes, pos: int) -> tuple[bytes, int]:
    """MPI（2 バイトのビット数 + 値）を読む。"""
    if pos + 2 > len(data):
        raise _FormatError("MPI が途中で切れています")
    bits = (data[pos] << 8) | data[pos + 1]
    size = (bits + 7) // 8
    pos += 2
    if pos + size > len(data):
        raise _FormatError("MPI が途中で切れています")
    return data[pos : pos + size], pos + size


def _read_subpacket_length(data: bytes, pos: int) -> tuple[int, int]:
    first = data[pos]
    pos += 1
    if first < 192:
        return first, pos
    if first < 255:
        return ((first - 192) << 8) + data[pos] + 192, pos + 1
    return int.from_bytes(data[pos : pos + 4], "big"), pos + 4
