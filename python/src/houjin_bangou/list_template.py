"""--list に渡す一覧ファイルの雛形を作る（houjin template。C# 版 ListTemplate の移植）。"""

from __future__ import annotations

from pathlib import Path
from typing import TextIO

# 列名「法人番号」「会社名」「住所」は、列名のオプションを付けなくても使われる
_NUMBERS = ("法人番号", "取引先名", "7000012050002", "国税庁")
_NAMES = ("会社名", "住所", "国税庁", "東京都千代田区霞が関3-1-1")

_JSON = """\
[
  {{
    "{0}": "{2}",
    "{1}": "{3}"
  }}
]
"""


class TemplateUsageError(Exception):
    """雛形の指定の誤り（終了コード 2）。"""


def write_template(path: str, names: bool, force: bool, stdout: TextIO) -> None:
    """雛形を作る。形式は拡張子（.csv / .tsv / .json）で決める。``names`` なら会社名の一覧（match 用）。"""
    a, b, x, y = _NAMES if names else _NUMBERS
    p = Path(path)
    ext = p.suffix.lower()
    if ext not in (".csv", ".tsv", ".json"):
        raise TemplateUsageError(f"雛形のファイル名の拡張子は .csv / .tsv / .json のいずれかにしてください: {path}")
    if not force and p.exists():
        raise TemplateUsageError(f"すでにファイルがあります。上書きするなら --force を付けてください: {path}")
    if ext == ".json":
        p.write_bytes(_JSON.format(a, b, x, y).encode())
    else:
        # Excel が UTF-8 と判断できるよう BOM を付ける
        d = "\t" if ext == ".tsv" else ","
        p.write_bytes(f"{a}{d}{b}\r\n{x}{d}{y}\r\n".encode("utf-8-sig"))

    stdout.write(f"雛形を作りました: {path}\n")
    if names:
        stdout.write(
            "記入例を消して、会社名と住所を 1 社ずつ書いてください。"
            "住所は市区町村まであれば絞り込めます（番地まであるとより確実です）。\n"
        )
        return
    stdout.write("記入例を消して、法人番号を 1 件ずつ書いてください。取引先名は控えで、取得には使いません。\n")
    if ext != ".json":
        stdout.write(
            "Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください"
            "（7.00001E+12 のように保存されるのを防ぐため）。\n"
        )
