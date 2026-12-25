"""--list に渡す一覧ファイルの雛形を作る（houjin template。C# 版 ListTemplate の移植）。"""

from __future__ import annotations

from pathlib import Path
from typing import TextIO

# 列名「法人番号」は、--column を付けなくても法人番号の列とみなされる
_TABLE = "法人番号{0}取引先名\r\n7000012050002{0}国税庁\r\n"
_JSON = """\
[
  {
    "法人番号": "7000012050002",
    "取引先名": "国税庁"
  }
]
"""


class TemplateUsageError(Exception):
    """雛形の指定の誤り（終了コード 2）。"""


def write_template(path: str, force: bool, stdout: TextIO) -> None:
    """雛形を作る。形式は拡張子（.csv / .tsv / .json）で決める。"""
    p = Path(path)
    ext = p.suffix.lower()
    if ext not in (".csv", ".tsv", ".json"):
        raise TemplateUsageError(f"雛形のファイル名の拡張子は .csv / .tsv / .json のいずれかにしてください: {path}")
    if not force and p.exists():
        raise TemplateUsageError(f"すでにファイルがあります。上書きするなら --force を付けてください: {path}")
    if ext == ".json":
        p.write_bytes(_JSON.encode())
    else:
        # Excel が UTF-8 と判断できるよう BOM を付ける
        p.write_bytes(_TABLE.format("\t" if ext == ".tsv" else ",").encode("utf-8-sig"))

    stdout.write(f"雛形を作りました: {path}\n")
    stdout.write("記入例を消して、法人番号を 1 件ずつ書いてください。取引先名は控えで、取得には使いません。\n")
    if ext != ".json":
        stdout.write(
            "Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください"
            "（7.00001E+12 のように保存されるのを防ぐため）。\n"
        )
