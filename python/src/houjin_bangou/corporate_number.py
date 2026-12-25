"""法人番号（13 桁）の形式・チェックデジットの検証。"""

from __future__ import annotations

_DIGITS = frozenset("0123456789")


def _is_ascii_digits(s: str) -> bool:
    return all(c in _DIGITS for c in s)


def compute_check_digit(base_number: str) -> int:
    """基礎番号（12 桁）からチェックデジットを計算する。

    計算式: 9 − (Σ Pn × Qn mod 9)。Pn は基礎番号の下から n 桁目、Qn は n が奇数なら 1、偶数なら 2。
    """
    if len(base_number) != 12:
        raise ValueError("基礎番号は 12 桁で指定してください。")
    if not _is_ascii_digits(base_number):
        raise ValueError("基礎番号は半角数字で指定してください。")
    total = 0
    for n in range(1, 13):
        digit = int(base_number[12 - n])
        total += digit * (1 if n % 2 == 1 else 2)
    return 9 - total % 9


def is_valid(number: str | None) -> bool:
    """13 桁の半角数字で、先頭 1 桁のチェックデジットが正しいかどうかを返す。"""
    if number is None or len(number) != 13 or not _is_ascii_digits(number):
        return False
    return int(number[0]) == compute_check_digit(number[1:])
