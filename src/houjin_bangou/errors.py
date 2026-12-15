"""例外。"""

from __future__ import annotations


class HoujinBangouFormatError(ValueError):
    """応答 XML や一括ファイルの形式が想定と違う（C# 版の FormatException に相当）。"""
