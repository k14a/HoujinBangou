#!/usr/bin/env python3
"""両版のバージョンがそろっているかを確かめ、CHANGELOG.md からその版の変更内容を取り出して表示する。

使い方: scripts/release_notes.py [タグ]
  タグ（v0.1.0 など）を渡すと、両版のバージョンと同じかも確かめる。
"""

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def find(path: str, pattern: str) -> str:
    m = re.search(pattern, (ROOT / path).read_text(encoding="utf-8"), re.MULTILINE | re.DOTALL)
    if m is None:
        sys.exit(f"{path} に見つかりません: {pattern}")
    return m.group(1).strip()


dotnet = find("dotnet/Directory.Build.props", r"<Version>([^<]+)</Version>")
python = find("python/src/houjin_bangou/__init__.py", r'^__version__ = "([^"]+)"')
if dotnet != python:
    sys.exit(f"バージョンが違います: C# 版 {dotnet} / Python 版 {python}")
if len(sys.argv) > 1 and sys.argv[1] != f"v{dotnet}":
    sys.exit(f"タグ {sys.argv[1]} とバージョン {dotnet} が違います")

notes = find("CHANGELOG.md", rf"^## {re.escape(dotnet)}$(.*?)(?=^## |\Z)")
if not notes:
    sys.exit(f"CHANGELOG.md の {dotnet} に内容がありません")
print(notes)
