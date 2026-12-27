"""会社名の一覧にある会社を、一括ファイルの法人から探す（C# 版 NameMatcher の移植）。

会社名の表記は ja-entity-name でそろえる。
"""

from __future__ import annotations

from collections.abc import Iterator, Sequence
from dataclasses import dataclass

from ja_entity_name import EntityName, EntityNameOptions, normalize

from houjin_bangou.address_index import AddressIndex, city_key, normalize_street
from houjin_bangou.models import Corporation
from houjin_bangou.name_list import NameEntry

MATCHED = "決定"
NEEDS_REVIEW = "要確認"
NOT_FOUND = "該当なし"

NO_ADDRESS = "住所がない"
UNKNOWN_CITY = "住所の市区町村が分からない"
DIFFERENT_ADDRESS = "住所が違う"
DIFFERENT_NAME = "表記か法人格が違う"
CLOSED = "閉鎖した法人"
MULTIPLE = "候補が複数"

#: 候補を広く拾うための設定。ここで拾ったものを、既定の設定の key と法人格で「同じ名前」と「似た名前」に分ける。
_LOOSE_OPTIONS = EntityNameOptions(unify_name_variants=True, hiragana_to_katakana=True)
_ASCII_UPPER = str.maketrans("abcdefghijklmnopqrstuvwxyz", "ABCDEFGHIJKLMNOPQRSTUVWXYZ")

_DELETED = "99"


@dataclass(frozen=True, slots=True)
class NameMatchResult:
    """1 社分の照合の結果。

    ``reason`` は決定できなかった理由（決定なら空文字）。
    ``candidates`` は候補の法人（番地が合うもの、営業中のものから順）で、決定なら 1 件。
    """

    entry: NameEntry
    result: str
    reason: str
    candidates: list[Corporation]


_Candidate = tuple[Corporation, EntityName]


class NameMatcher:
    """一括ファイルを 1 行ずつ :meth:`add` に渡し、読み終えてから :meth:`results` を呼ぶ。"""

    def __init__(self, entries: Sequence[NameEntry]) -> None:
        self._entries = entries
        self._candidates: dict[str, dict[str, _Candidate]] = {
            key: {} for key in (_loose_key(e.name) for e in entries) if key
        }
        self._key_by_number: dict[str, str] = {}
        self._addresses = AddressIndex()

    def add(self, c: Corporation) -> None:
        """一括ファイルの 1 行を渡す。

        同じ法人の行が続けば、あとの行で置き換える（全件のあとに差分を渡せば最新になる）。
        """
        if not c.latest:
            return
        self._addresses.add(c)
        old_key = self._key_by_number.pop(c.corporate_number, None)
        if old_key is not None:
            del self._candidates[old_key][c.corporate_number]
        if not c.name or c.process == _DELETED:
            return
        key = _loose_key(c.name)
        found = self._candidates.get(key)
        if found is not None:
            found[c.corporate_number] = (c, normalize(c.name))
            self._key_by_number[c.corporate_number] = key

    def results(self) -> Iterator[NameMatchResult]:
        return map(self._match, self._entries)

    def _match(self, entry: NameEntry) -> NameMatchResult:
        candidates = list(self._candidates.get(_loose_key(entry.name), {}).values())
        if not candidates:
            return NameMatchResult(entry, NOT_FOUND, "", [])

        name = normalize(entry.name)
        same = [(c, n) for c, n in candidates if n.key == name.key and name.corporate_type in (None, n.corporate_type)]
        by_name = same or candidates

        def review(reason: str, found: list[_Candidate], street: str = "") -> NameMatchResult:
            return NameMatchResult(entry, NEEDS_REVIEW, reason, _sort(found, street))

        if not entry.address:
            return review(NO_ADDRESS, by_name)

        address = self._addresses.find(entry.address)
        if not address.cities:
            in_prefecture = [x for x in by_name if address.prefecture in (None, x[0].prefecture_name)]
            return review(UNKNOWN_CITY, in_prefecture) if in_prefecture else review(DIFFERENT_ADDRESS, by_name)

        in_city = [x for x in same if city_key(x[0]) in address.cities]
        if not in_city:
            similar = [x for x in candidates if city_key(x[0]) in address.cities]
            return review(DIFFERENT_NAME, similar, address.street) if similar else review(DIFFERENT_ADDRESS, by_name)

        # 同じ市区町村に同じ名前の法人が複数あれば、町名・番地で絞る
        narrowed = in_city
        if len(in_city) > 1 and address.street:
            narrowed = [x for x in in_city if normalize_street(x[0].street_number) == address.street]
        if len(narrowed) != 1:
            return review(MULTIPLE, in_city, address.street)
        corporation = narrowed[0][0]
        if corporation.close_date is not None:
            return review(CLOSED, in_city, address.street)
        return NameMatchResult(entry, MATCHED, "", [corporation])


def _sort(candidates: list[_Candidate], street: str) -> list[Corporation]:
    return sorted(
        (c for c, _ in candidates),
        key=lambda c: (
            not (street and normalize_street(c.street_number) == street),
            c.close_date is not None,
            c.corporate_number,
        ),
    )


def _loose_key(name: str) -> str:
    """英字の大文字・小文字、ひらがなとカタカナ、「嶋」と「島」なども同じとみなすキー。"""
    return normalize(name, _LOOSE_OPTIONS).key.translate(_ASCII_UPPER)
