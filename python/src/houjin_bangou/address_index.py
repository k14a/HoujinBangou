"""一括ファイルに出てくる市区町村名の一覧を使って、住所がどの市区町村かを調べる（C# 版 AddressIndex の移植）。"""

from __future__ import annotations

import re
import unicodedata
from dataclasses import dataclass

from houjin_bangou.models import Corporation

_PREFECTURES = (
    *("北海道", "青森県", "岩手県", "宮城県", "秋田県", "山形県", "福島県", "茨城県", "栃木県", "群馬県"),
    *("埼玉県", "千葉県", "東京都", "神奈川県", "新潟県", "富山県", "石川県", "福井県", "山梨県", "長野県"),
    *("岐阜県", "静岡県", "愛知県", "三重県", "滋賀県", "京都府", "大阪府", "兵庫県", "奈良県", "和歌山県"),
    *("鳥取県", "島根県", "岡山県", "広島県", "山口県", "徳島県", "香川県", "愛媛県", "高知県", "福岡県"),
    *("佐賀県", "長崎県", "熊本県", "大分県", "宮崎県", "鹿児島県", "沖縄県"),
)

_FOLD = str.maketrans(
    {
        **dict.fromkeys(" \t\r\n"),
        **dict.fromkeys("\u2010\u2011\u2012\u2013\u2014\u2015\u2212", "-"),
        "ヶ": "ケ",
        "ヵ": "カ",
    }
)
_LONG_VOWEL_HYPHEN = re.compile("(?<=[0-9])ー(?=[0-9])")
_POST_CODE = re.compile("〒?[0-9]{3}-?[0-9]{4}(?![0-9])")
_COUNTY = re.compile("(.+?郡)(.+[町村])")
_WARD = re.compile("(.+?市)(.+区)")
_OAZA = re.compile("大字|字")
_KANJI_CHOME = re.compile("([一二三四五六七八九]?十[一二三四五六七八九]?|[一二三四五六七八九])丁目")
# 号の後ろの数字は階や部屋番号なので、つながない
_NUMBER_SEPARATOR = re.compile("(?<=[0-9])(?:丁目|丁|番地の|番地|番|の)(?=[0-9])")
_STREET = re.compile("[^0-9]*[0-9]+(?:-[0-9]+)*")


@dataclass(frozen=True, slots=True)
class AddressMatch:
    """住所から読み取った範囲。

    ``prefecture`` は住所に書かれていなければ None。``cities`` は当てはまる市区町村（:func:`city_key` の値）で、
    分からなければ空、同名の市区町村があると複数。``street`` は市区町村より後ろを比較用にそろえたもの。
    """

    prefecture: str | None
    cities: frozenset[str] | set[str]
    street: str


def fold(s: str) -> str:
    """NFKC にし、空白を除き、「ヶ」「ヵ」とハイフンの種類をそろえる。"""
    return _LONG_VOWEL_HYPHEN.sub("-", unicodedata.normalize("NFKC", s).translate(_FOLD))


def city_key(c: Corporation) -> str:
    """法人の所在地の市区町村を、比べられる形にしたもの。"""
    return fold(c.prefecture_name or "") + fold(c.city_name or "")


def normalize_street(value: str | None) -> str:
    """町名・番地を比べられる形にする。

    「大字」「字」を外し、丁目・番地・号の書き方を「1-2-3」にそろえ、番地より後ろ（建物名など）を捨てる。
    番地がなければ全体を返す。
    """
    s = fold(value or "")
    if m := _OAZA.match(s):
        s = s[m.end() :]
    s = _KANJI_CHOME.sub(lambda m: _kanji_number(m[1]) + "丁目", s)
    s = _NUMBER_SEPARATOR.sub("-", s)
    m = _STREET.match(s)
    return m[0] if m else s


def _kanji_number(s: str) -> str:
    tens, ten, ones = s.rpartition("十")
    digits = "〇一二三四五六七八九"
    if not ten:
        return str(digits.index(ones))
    return str((digits.index(tens) if tens else 1) * 10 + (digits.index(ones) if ones else 0))


class AddressIndex:
    """市区町村名の一覧。都道府県名・郡名の省略と、政令指定都市の区名だけ・市名だけの書き方にも対応する。"""

    def __init__(self) -> None:
        # 都道府県（書かれていない住所のために空文字も）→ 市区町村の書き方 → 当てはまる市区町村
        self._names: dict[str, dict[str, set[str]]] = {}
        self._added: set[tuple[str, str]] = set()
        self._max_length = 0

    def add(self, c: Corporation) -> None:
        if not c.prefecture_name or not c.city_name or (c.prefecture_name, c.city_name) in self._added:
            return
        self._added.add((c.prefecture_name, c.city_name))
        prefecture, city = fold(c.prefecture_name), fold(c.city_name)
        names = [city]
        if m := _COUNTY.fullmatch(city):
            names.append(m[2])
        elif m := _WARD.fullmatch(city):
            names += [m[1], m[2]]
        for name in names:
            self._max_length = max(self._max_length, len(name))
            for p in (prefecture, ""):
                self._names.setdefault(p, {}).setdefault(name, set()).add(prefecture + city)

    def find(self, address: str) -> AddressMatch:
        text = fold(address)
        if m := _POST_CODE.match(text):
            text = text[m.end() :]
        prefecture = next((p for p in _PREFECTURES if text.startswith(p)), None)
        if prefecture is not None:
            text = text[len(prefecture) :]
        names = self._names.get(prefecture or "", {})
        for length in range(min(len(text), self._max_length), 0, -1):
            if cities := names.get(text[:length]):
                return AddressMatch(prefecture, cities, normalize_street(text[length:]))
        return AddressMatch(prefecture, frozenset(), "")
