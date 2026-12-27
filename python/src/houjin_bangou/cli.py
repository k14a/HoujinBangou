"""houjin コマンド（C# 版 HoujinBangou.Cli の移植）。

コマンド・オプション名・出力（JSON / CSV の項目と並び）・終了コードは C# 版とそろえる。
"""

from __future__ import annotations

import argparse
import contextlib
import csv
import itertools
import json
import os
import sys
import time
from collections.abc import Callable, Iterable, Iterator, Sequence
from datetime import date
from pathlib import Path
from typing import IO, NoReturn, TextIO
from xml.etree.ElementTree import ParseError

import httpx
from defusedxml.common import DefusedXmlException

from houjin_bangou import __version__, file_content
from houjin_bangou.bulk_file import CsvEncoding, check_file_format, read_file, xml_error
from houjin_bangou.check_command import CheckUsageError, run_check
from houjin_bangou.client import MAX_NUMBERS_PER_REQUEST, HoujinBangouClient, HoujinBangouRetry
from houjin_bangou.codes import CorporationCategory, get_category
from houjin_bangou.constants import APP_ID_ENVIRONMENT_VARIABLE, ATTRIBUTION
from houjin_bangou.corporate_number import is_valid
from houjin_bangou.download_command import DownloadUsageError, run_download
from houjin_bangou.downloader import BulkFileDownloader, BulkFileDownloadError
from houjin_bangou.errors import (
    BulkFileErrorReason,
    BulkFileFormatError,
    HoujinBangouApiError,
    HoujinBangouFormatError,
)
from houjin_bangou.list_file import ListFileUsageError
from houjin_bangou.list_template import TemplateUsageError, write_template
from houjin_bangou.match_command import run_match
from houjin_bangou.models import FIELD_NAMES, Corporation, CorporationsResponse
from houjin_bangou.number_list import NumberList
from houjin_bangou.queries import DiffQuery, NameQuery, NameSearchMode, NameSearchTarget
from houjin_bangou.xml_parser import parse_response

EXIT_OK = 0
EXIT_ERROR = 1
EXIT_USAGE = 2
EXIT_NO_APP_ID = 3

#: 分割ファイルを続けて取得するときの既定の間隔（ミリ秒）。アクセス制限を避けるため控えめにする。
DEFAULT_INTERVAL_MS = 1000

#: num で一度に取得できる法人番号の上限。Web-API は 1 回 10 件までなので 100 回分にあたり、既定の間隔で約 2 分かかる。
#: 規約は短時間の大量アクセスを禁じており、これより多いなら全件ファイルを読むほうが速い。
MAX_NUMBERS = 1000

ClientFactory = Callable[[str, float], HoujinBangouClient]

_EPILOG = f"""\
num:  法人番号は 11 件以上でも 10 件ずつに分けて取得します。一度に取得できるのは 1,000 件までです。
      それより多いときは、国税庁の全件データ（zip）をダウンロードして file --list を使ってください。
--list: 法人番号の一覧ファイル（.csv / .tsv / .json）を読み、まとめて取得します（num と file で使えます）。
      --column は法人番号の列名（JSON ではキー）。省略すると corporateNumber か 法人番号 の列を使います。
      法人番号だけが 1 列に並ぶ CSV / TSV と、法人番号の配列の JSON は、列名なしで読めます。
      雛形は houjin template で作れます（既存のファイルは --force がなければ上書きしません）。
      正しくない値、重複、見つからない法人番号は標準エラーに出力します。
diff/name: 結果は 2,000 件ごとに分割されます。--all で全件を順に取得します。
diff: 期間は --from と --to の日を含めて 50 日以内で指定します。
      それより長い期間の変更は、期間を分けて取得してください。最新の状態だけが必要なときは、
      国税庁の全件データ（zip）をダウンロードして file で読んでください（file に期間の制限はありません）。
--kind: 01 国の機関, 02 地方公共団体, 03 設立登記法人, 04 外国会社等・その他（最大 4 件）
file: zip のまま、または展開した CSV / XML を指定します。分割された XML（_01, _02 …）は並べて指定します。
      読む前に形式を確かめ、一括ファイルでなければ何が違うかを表示して止まります。
      CSV の文字コードは自動判定します。Shift_JIS 版は一部の文字が置き換えられているので、Unicode 版を使ってください。
download: フォルダの中を見て、最新にするのに足りないファイルだけをダウンロードします。繰り返し実行できます。
      全件ファイルがなければ最新の全件と、その後の差分すべて。あれば足りない差分だけです。
      続きの差分がもう提供されていないときは、最新の全件からやり直します。
      形式が違っても名前が同じなので、--type ごとにフォルダを分けてください。
      保存する前に国税庁の PGP 署名を確かめます。差分は提供日の 16 時頃に公開されます。
      差分が足りず最新にできないときは終了コード 1 になります。
check: 全件ファイルのうち最新の日付を基準に、その翌日から --until（既定: 今日より前の最後の提供日）までの
       差分がそろっているかを調べます。差分は土日・祝日・12/29〜1/3 を除く日に提供され、過去 40 日分
       （提供日で数えて）までダウンロードできます。--verify では中身と国税庁の PGP 署名（.asc）も調べます。
       --api を付けると、差分ファイルごとに同じ日の /diff を取得し、API の行がすべてファイルにあるかを調べます
       （1 日分につき 2 回ほど API を呼びます）。あとから訂正された法人の行は API では新しい日付に移るので、
       ファイルのほうが行が多くても問題ありません。
       差分がそろっていない、または中身に問題があると終了コード 1 になります。

通信の失敗と HTTP 5xx のときは、2 秒・4 秒・8 秒と間隔を延ばして 3 回まで再試行します。
アクセス制限（HTTP 403）のときは再試行しません。

アプリケーションIDは環境変数 {APP_ID_ENVIRONMENT_VARIABLE} から読みます。

出典: このツールは国税庁法人番号システム Web-API 機能を利用して情報を取得します。
      取得した情報の内容は国税庁によって保証されたものではありません。
      （{ATTRIBUTION}）
"""

_NOT_BULK_FILE_HINT = """\
国税庁 法人番号公表サイトからダウンロードした全件データか差分データ（zip、または展開した CSV / XML）を指定してください。
Excel などで保存し直したファイルは読めません。
  ダウンロード: houjin download <フォルダ>（または https://www.houjin-bangou.nta.go.jp/download/zenken/ ）
法人番号の一覧ファイルは --list で指定します。
  houjin file <一括ファイル> --list <一覧ファイル>
"""

_CORRUPTED_HINT = "ファイルが途中で切れているか、壊れている可能性があります。ダウンロードし直してください。\n"

_CONVERT_HINT = """\
houjin convert には、Web-API の応答を保存した XML ファイルを指定してください。
一括ファイル（zip / CSV / XML）は houjin file で読みます。
"""


class UsageError(Exception):
    """引数の誤り（終了コード 2）。"""


class MissingAppIdError(Exception):
    """アプリケーションID が未設定（終了コード 3）。"""


class _Parser(argparse.ArgumentParser):
    """エラーを例外にして、日本語のメッセージで終了コード 2 を返せるようにする。"""

    def error(self, message: str) -> NoReturn:
        raise UsageError(message)


# ---- 引数の変換 ----


def _date(text: str) -> date:
    try:
        if len(text) != 10:
            raise ValueError
        return date.fromisoformat(text)
    except ValueError:
        raise argparse.ArgumentTypeError(f"YYYY-MM-DD 形式で指定してください: {text}") from None


def _kinds(text: str) -> list[CorporationCategory]:
    kinds: list[CorporationCategory] = []
    for part in (p.strip() for p in text.split(",")):
        if not part:
            continue
        if not (part.isascii() and part.isdigit()) or not 1 <= int(part) <= 4:
            raise argparse.ArgumentTypeError(f"01〜04 で指定してください: {part}")
        kinds.append(CorporationCategory(int(part)))
    return kinds


def _non_negative(text: str) -> int:
    if not (text.isascii() and text.isdigit()):
        raise argparse.ArgumentTypeError(f"0 以上の整数で指定してください: {text}")
    return int(text)


def _positive(text: str) -> int:
    value = _non_negative(text)
    if value < 1:
        raise argparse.ArgumentTypeError(f"1 以上の整数で指定してください: {text}")
    return value


def _address(text: str) -> str:
    if len(text) not in (2, 5) or not (text.isascii() and text.isdigit()):
        raise argparse.ArgumentTypeError(f"2 桁か 5 桁の数字で指定してください: {text}")
    return text


_ENCODINGS = ["auto", "utf8", "utf-8", "sjis", "shift_jis", "cp932"]

_MATCH_DESCRIPTION = (
    "会社名の一覧の会社ごとに、決定・要確認・該当なしのどれかと、候補の法人を出力します。"
    "住所が市区町村まで書かれていないと「決定」にはなりません。"
    "全件のあとの差分ファイルも並べて指定すると、最新の会社名と所在地で探します。"
)


def _add_output_arguments(p: argparse.ArgumentParser) -> None:
    p.add_argument("-f", "--format", choices=["json", "csv", "tsv"], default="json", help="出力形式（既定: json）")
    p.add_argument("-o", "--output", metavar="PATH", help="ファイルに出力（既定: 標準出力。UTF-8）")
    p.add_argument("--bom", action="store_true", help="UTF-8 の BOM を付ける（Excel で CSV を開く場合など）")


def build_parser() -> argparse.ArgumentParser:
    common = _Parser(add_help=False)
    _add_output_arguments(common)
    common.add_argument(
        "--interval",
        type=_non_negative,
        default=DEFAULT_INTERVAL_MS,
        metavar="MS",
        help="--all で分割ファイルを取得する間隔（既定: 1000）",
    )

    listing = _Parser(add_help=False)
    listing.add_argument("--list", metavar="PATH", help="法人番号の一覧ファイル（.csv / .tsv / .json）")
    listing.add_argument("--column", metavar="列名", help="一覧ファイルの法人番号の列名")

    paging = _Parser(add_help=False)
    group = paging.add_mutually_exclusive_group()
    group.add_argument("--all", action="store_true", help="分割応答をすべて取得する")
    group.add_argument(
        "--divide", type=_positive, default=1, metavar="N", help="分割番号を指定して 1 ファイル分だけ取得"
    )

    parser = _Parser(
        prog="houjin",
        description="国税庁 法人番号システム Web-API (Ver.4) の結果や一括ファイルを JSON / CSV / TSV で出力します。",
        epilog=_EPILOG,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--version", action="version", version=f"houjin {__version__}")
    sub = parser.add_subparsers(dest="command", metavar="<command>", parser_class=_Parser)

    p = sub.add_parser("num", parents=[common, listing], help="法人番号を指定して取得する")
    p.add_argument("numbers", nargs="*", metavar="法人番号")
    p.add_argument("--history", action="store_true", help="変更履歴を含める")

    p = sub.add_parser("template", help="--list に渡す一覧ファイルの雛形を作る（ID 不要）")
    p.add_argument("path", metavar="雛形.csv|.tsv|.json")
    p.add_argument("--names", action="store_true", help="会社名の一覧（match 用）の雛形を作る")
    p.add_argument("--force", action="store_true", help="既存のファイルを上書きする")

    p = sub.add_parser("diff", parents=[common, paging], help="取得期間を指定して取得する")
    p.add_argument("--from", dest="from_date", type=_date, required=True, metavar="YYYY-MM-DD")
    p.add_argument("--to", dest="to_date", type=_date, required=True, metavar="YYYY-MM-DD")
    p.add_argument("--address", metavar="コード")
    p.add_argument("--kind", type=_kinds, metavar="01..04,...")

    p = sub.add_parser("name", parents=[common, paging], help="法人名を指定して検索する")
    p.add_argument("name", metavar="商号又は名称")
    p.add_argument("--mode", choices=["prefix", "partial", "1", "2"])
    p.add_argument("--target", choices=["fuzzy", "exact", "english", "1", "2", "3"])
    p.add_argument("--address", metavar="コード")
    p.add_argument("--kind", type=_kinds, metavar="01..04,...")
    p.add_argument("--history", action="store_true", help="変更履歴を含める")
    closed = p.add_mutually_exclusive_group()
    closed.add_argument("--exclude-closed", action="store_true", help="登記記録の閉鎖等を含めない")
    closed.add_argument("--include-closed", action="store_true", help="登記記録の閉鎖等を含める")
    p.add_argument("--from", dest="from_date", type=_date, metavar="YYYY-MM-DD", help="法人番号指定年月日の開始日")
    p.add_argument("--to", dest="to_date", type=_date, metavar="YYYY-MM-DD", help="法人番号指定年月日の終了日")

    p = sub.add_parser("convert", parents=[common], help="保存した応答 XML を変換する（API を呼ばない）")
    p.add_argument("file", metavar="応答XMLファイル")

    p = sub.add_parser(
        "match",
        help="会社名と住所の一覧から、一括ファイルを使って法人番号を探す（ID 不要）",
        description=_MATCH_DESCRIPTION,
    )
    p.add_argument("files", nargs="+", metavar="一括ファイル")
    p.add_argument("--list", required=True, metavar="PATH", help="会社名の一覧ファイル（.csv / .tsv / .json）")
    p.add_argument(
        "--name-column", metavar="列名", help="会社名の列名（省略すると name・会社名・取引先名 などを自動で使う）"
    )
    p.add_argument(
        "--address-column", metavar="列名", help="住所の列名（省略すると address・住所・所在地 などを自動で使う）"
    )
    p.add_argument(
        "--max-candidates", type=_positive, default=10, metavar="N", help="1 社について出力する候補の上限（既定: 10）"
    )
    p.add_argument("--encoding", choices=_ENCODINGS, default="auto")
    _add_output_arguments(p)

    p = sub.add_parser("download", help="足りない全件・差分ファイルを法人番号公表サイトからダウンロードする（ID 不要）")
    p.add_argument("folder", metavar="フォルダ", help="ダウンロードしたファイルを置くフォルダ")
    p.add_argument(
        "--area",
        default="00",
        metavar="コード",
        help="全件ファイルの地域: 00 全国（既定）, 01〜47 都道府県コード, 99 国外",
    )
    p.add_argument(
        "--type",
        choices=["csv", "csv-sjis", "xml"],
        default="csv",
        help="形式: csv（Unicode 版、既定）, csv-sjis（Shift_JIS 版）, xml",
    )
    p.add_argument(
        "--all-date",
        type=_date,
        metavar="YYYY-MM-DD",
        help="全件ファイルを置いていない場合に、反映済みの全件の日付（差分だけをダウンロードする）",
    )
    p.add_argument("--no-diff", action="store_true", help="最新の全件ファイルだけをダウンロードする")
    p.add_argument(
        "--force",
        action="store_true",
        help="手元にあるファイルもダウンロードし直して上書きする（最新の全件と、その後の差分すべて）",
    )
    p.add_argument("--dry-run", action="store_true", help="何をダウンロードするかの表示だけをする")
    p.add_argument(
        "--interval",
        type=_non_negative,
        default=DEFAULT_INTERVAL_MS,
        metavar="ミリ秒",
        help=f"続けて取得する間隔（既定: {DEFAULT_INTERVAL_MS}）",
    )

    p = sub.add_parser(
        "check", help="全件ファイル以降の差分ファイルがそろっているかを調べる（--api のときだけ ID が必要）"
    )
    p.add_argument("paths", nargs="+", metavar="一括ファイルかフォルダ")
    p.add_argument(
        "--until", type=_date, metavar="YYYY-MM-DD", help="どの日までの差分を調べるか（既定: 今日より前の最後の提供日）"
    )
    p.add_argument(
        "--all-date", type=_date, metavar="YYYY-MM-DD", help="全件ファイルを置いていない場合に、反映済みの全件の日付"
    )
    p.add_argument("--today", type=_date, metavar="YYYY-MM-DD", help="今日の日付（既定: 日本時間の今日）")
    p.add_argument("--verify", action="store_true", help="中身も読み、一連番号の抜け・更新年月日・PGP 署名を調べる")
    p.add_argument(
        "--api", action="store_true", help="同じ日の /diff を取得し、API の行がすべてファイルにあるかを調べる"
    )
    p.add_argument(
        "--interval",
        type=_non_negative,
        default=DEFAULT_INTERVAL_MS,
        metavar="ミリ秒",
        help=f"--api で続けて取得する間隔（既定: {DEFAULT_INTERVAL_MS}）",
    )

    p = sub.add_parser("file", parents=[common, listing], help="法人番号公表サイトの一括ファイルを読む（ID 不要）")
    p.add_argument("files", nargs="+", metavar="一括ファイル")
    p.add_argument("--address", type=_address, metavar="コード", help="都道府県 2 桁 / 都道府県＋市区町村 5 桁")
    p.add_argument("--kind", type=_kinds, metavar="01..04,...")
    p.add_argument("--name", metavar="文字列", help="商号又は名称に含まれる文字列（部分一致）")
    p.add_argument("--exclude-closed", action="store_true", help="登記記録の閉鎖等がある法人を除く")
    p.add_argument("--exclude-hihyoji", action="store_true", help="検索対象除外の法人を除く")
    p.add_argument(
        "--latest-only",
        action="store_true",
        help="過去情報（latest=0）の行を除く。差分ファイルで法人ごとに最新の 1 行だけが欲しいときに使う",
    )
    p.add_argument("--encoding", choices=_ENCODINGS, default="auto")
    return parser


# ---- コマンド ----


def _ensure_output_is_not_list(args: argparse.Namespace) -> None:
    if args.output is not None and os.path.abspath(args.output) == os.path.abspath(args.list):
        raise UsageError("--output に --list と同じファイルは指定できません。")


def _read_list(args: argparse.Namespace, stderr: TextIO) -> NumberList | None:
    if args.list is None:
        if args.column is not None:
            raise UsageError("--column は --list と一緒に指定してください。")
        return None
    _ensure_output_is_not_list(args)
    try:
        numbers = NumberList.read(args.list, args.column)
    except ListFileUsageError as e:
        raise UsageError(str(e)) from None
    numbers.write_notes(stderr)
    if not numbers.numbers:
        raise UsageError(f"取得できる法人番号がありません: {args.list}")
    return numbers


def _too_many_numbers(count: int, history: bool) -> str:
    message = (
        f"法人番号が {count:,} 件あります。Web-API で一度に取得できるのは {MAX_NUMBERS:,} 件までです"
        "（短時間の大量アクセスは利用規約で禁止されています）。\n"
        "件数が多いときは、国税庁 法人番号公表サイトの全件データ（zip、Unicode 版）をダウンロードして使ってください。"
        "アプリケーションIDは不要です。\n"
        "  houjin download <フォルダ> --no-diff\n"
        "  houjin file <ダウンロードしたzip> --list <一覧ファイル>"
    )
    if history:
        message += (
            "\n全件データに変更履歴は入っていません。--history が必要なときは、一覧ファイルを分けて実行してください。"
        )
    return message


def _num(
    args: argparse.Namespace,
    number_list: NumberList | None,
    found: set[str],
    client: Callable[[], HoujinBangouClient],
    warnings: list[str],
) -> Iterator[Corporation]:
    numbers = [n.strip() for arg in args.numbers for n in arg.split(",") if n.strip()]
    if number_list is not None:
        if numbers:
            raise UsageError("法人番号と --list は同時に指定できません。")
        numbers = number_list.numbers
    if not numbers:
        raise UsageError("法人番号を指定してください。")
    for n in numbers:
        if len(n) != 13 or not (n.isascii() and n.isdigit()):
            raise UsageError(f"法人番号は 13 桁の半角数字で指定してください: {n}")
        if not is_valid(n):
            warnings.append(f"{n} はチェックデジットが一致しません（存在しない番号の可能性があります）。")
    if len(numbers) > MAX_NUMBERS:
        raise UsageError(_too_many_numbers(len(numbers), args.history))
    c = client()
    interval = args.interval / 1000

    def fetch() -> Iterator[Corporation]:
        for i in range(0, len(numbers), MAX_NUMBERS_PER_REQUEST):
            if i > 0 and interval > 0:
                time.sleep(interval)
            yield from c.get_by_number(numbers[i : i + MAX_NUMBERS_PER_REQUEST], args.history).corporations

    def collect_in_list_order() -> Iterator[Corporation]:
        """すべて取得してから、一覧ファイルの順に返す。途中のエラーで書きかけのファイルを残さないためでもある。"""
        by_number: dict[str, list[Corporation]] = {}
        for c in fetch():
            by_number.setdefault(c.corporate_number, []).append(c)
        found.update(by_number)
        for n in numbers:
            yield from by_number.get(n, ())

    return fetch() if number_list is None else collect_in_list_order()


def _diff(
    args: argparse.Namespace, client: Callable[[], HoujinBangouClient], warnings: list[str]
) -> Iterator[Corporation]:
    query = DiffQuery(
        from_date=args.from_date, to_date=args.to_date, address=args.address, kinds=args.kind, divide=args.divide
    )
    c = client()
    return c.iter_diff(query) if args.all else _single_page(lambda: c.get_diff(query), warnings)


_MODES = {
    "prefix": NameSearchMode.PREFIX,
    "1": NameSearchMode.PREFIX,
    "partial": NameSearchMode.PARTIAL,
    "2": NameSearchMode.PARTIAL,
}
_TARGETS = {
    "fuzzy": NameSearchTarget.FUZZY,
    "1": NameSearchTarget.FUZZY,
    "exact": NameSearchTarget.EXACT,
    "2": NameSearchTarget.EXACT,
    "english": NameSearchTarget.ENGLISH,
    "3": NameSearchTarget.ENGLISH,
}


def _name(
    args: argparse.Namespace, client: Callable[[], HoujinBangouClient], warnings: list[str]
) -> Iterator[Corporation]:
    query = NameQuery(
        name=args.name,
        mode=_MODES.get(args.mode or ""),
        target=_TARGETS.get(args.target or ""),
        address=args.address,
        kinds=args.kind,
        include_history=True if args.history else None,
        include_closed=False if args.exclude_closed else (True if args.include_closed else None),
        assigned_from=args.from_date,
        assigned_to=args.to_date,
        divide=args.divide,
    )
    c = client()
    return c.iter_name(query) if args.all else _single_page(lambda: c.search_by_name(query), warnings)


def _single_page(fetch: Callable[[], CorporationsResponse], warnings: list[str]) -> Iterator[Corporation]:
    response = fetch()
    if response.has_next_division:
        warnings.append(
            f"結果は全 {response.count} 件で、{response.divide_size} 分割のうち {response.divide_number} 番目だけを"
            "出力しました。全件は --all を指定してください。"
        )
    return iter(response.corporations)


def _convert(args: argparse.Namespace, warnings: list[str]) -> Iterator[Corporation]:
    name = Path(args.file).name
    try:
        with open(args.file, "rb") as f:
            response = parse_response(f)
    except (ParseError, DefusedXmlException) as e:
        raise xml_error(e, name, file_content.describe(file_content.read_head(args.file))) from e
    except HoujinBangouFormatError as e:
        message = str(e)
        space = " " if message[0].isascii() else ""
        raise BulkFileFormatError(f"{name} の{space}{message}", BulkFileErrorReason.NOT_BULK_FILE) from e
    if response.has_next_division:
        warnings.append(
            f"このファイルは分割 {response.divide_number}/{response.divide_size} です（全 {response.count} 件）。"
        )
    return iter(response.corporations)


def _file(
    args: argparse.Namespace, number_list: NumberList | None, found: set[str], stderr: TextIO
) -> Iterator[Corporation]:
    _ensure_files_exist(args.files)
    if args.name == "":
        raise UsageError("--name に空文字は指定できません。")
    address: str | None = args.address
    kinds: list[CorporationCategory] | None = args.kind
    name: str | None = args.name
    wanted = None if number_list is None else frozenset(number_list.numbers)

    def match(c: Corporation) -> bool:
        if wanted is not None:
            if c.corporate_number not in wanted:
                return False
            found.add(c.corporate_number)  # 下の条件で除かれる法人も、ファイルにあれば「見つからない」とはしない
        if address is not None:
            code = c.prefecture_code if len(address) == 2 else (c.prefecture_code or "") + (c.city_code or "")
            if code != address:
                return False
        if kinds is not None and get_category(c.kind) not in kinds:
            return False
        if name is not None and name not in (c.name or ""):
            return False
        if args.exclude_closed and c.close_date is not None:
            return False
        if args.exclude_hihyoji and c.hihyoji:
            return False
        return not (args.latest_only and not c.latest)

    return filter(match, _read_files(args.files, args.encoding, stderr))


def _ensure_files_exist(paths: list[str]) -> None:
    for path in paths:
        if not Path(path).is_file():
            raise UsageError(f"ファイルが見つかりません: {path}")


def _read_files(paths: list[str], encoding: str, stderr: TextIO) -> Iterator[Corporation]:
    csv_encoding = CsvEncoding({"utf-8": "utf8", "shift_jis": "sjis", "cp932": "sjis"}.get(encoding, encoding))

    def on_encoding(file: str, is_sjis: bool) -> None:
        if is_sjis:
            stderr.write(
                f"注意: {file} は Shift_JIS 版として読みます。"
                "JIS 第一・第二水準にない文字は置き換えられています（Unicode 版を推奨）。\n"
            )

    # 取り違えは、大きなファイルを読み終える前に知らせる（それぞれ最初の 1 件だけを読む）
    for path in paths:
        check_file_format(path, csv_encoding=csv_encoding)
    for path in paths:
        yield from read_file(path, csv_encoding=csv_encoding, on_csv_encoding=on_encoding)


# ---- 出力 ----


def _csv_value(value: object) -> str:
    if value is None:
        return ""
    if isinstance(value, bool):
        return "1" if value else "0"
    if isinstance(value, date):
        return value.isoformat()
    return str(value)


def write_csv(items: Iterable[Corporation], out: IO[str], delimiter: str = ",") -> None:
    """CSV（区切り文字を変えれば TSV）で書く。列名は API の XML 要素名と同じ。改行は CRLF（C# 版と同じ）。"""
    writer = csv.writer(out, delimiter=delimiter, lineterminator="\r\n")
    writer.writerow([x for x, _ in FIELD_NAMES])
    for c in items:
        writer.writerow([_csv_value(getattr(c, attr)) for _, attr in FIELD_NAMES])


def write_json(items: Iterable[Corporation], out: IO[str]) -> None:
    """JSON 配列で書く。全件をメモリに溜めずに 1 件ずつ書く。"""
    out.write("[")
    first = True
    for c in items:
        out.write("\n" if first else ",\n")
        first = False
        out.write("  " + json.dumps(c.to_dict(), ensure_ascii=False, indent=2).replace("\n", "\n  "))
    out.write("]\n" if first else "\n]\n")


# ---- 本体 ----


def run(
    argv: Sequence[str],
    stdout: TextIO,
    stderr: TextIO,
    *,
    getenv: Callable[[str], str | None] = os.environ.get,
    client_factory: ClientFactory | None = None,
    downloader_factory: Callable[[], BulkFileDownloader] = BulkFileDownloader,
) -> int:
    """houjin コマンドを実行して終了コードを返す（テスト用に入出力を差し替えられる）。"""
    parser = build_parser()
    output_started = False

    def write_incomplete_note() -> None:
        """書き始めたあとのエラーでは、出力が途中までであることを知らせる。"""
        if output_started:
            stderr.write("注意: 出力は途中までです。使わないでください。\n")

    try:
        if not argv:
            stdout.write(parser.format_help())
            return EXIT_USAGE
        with contextlib.redirect_stdout(stdout):  # --help / --version の出力先
            args = parser.parse_args(list(argv))
        if args.command is None:
            stdout.write(parser.format_help())
            return EXIT_USAGE

        if args.command == "template":
            try:
                write_template(args.path, args.names, args.force, stdout)
            except TemplateUsageError as e:
                raise UsageError(str(e)) from None
            return EXIT_OK

        if args.command == "match":
            _ensure_files_exist(args.files)
            _ensure_output_is_not_list(args)
            try:
                run_match(
                    args, lambda paths: _read_files(paths, args.encoding, stderr), _open_output(args, stdout), stderr
                )
            except ListFileUsageError as e:
                raise UsageError(str(e)) from None
            return EXIT_OK

        warnings: list[str] = []
        clients: list[HoujinBangouClient] = []

        def notify_retry(r: HoujinBangouRetry) -> None:
            stderr.write(
                f"注意: {_error_message(r.error)} {r.delay:g} 秒後に再試行します（{r.attempt}/{r.max_retries}）。\n"
            )
            stderr.flush()

        def create_client() -> HoujinBangouClient:
            app_id = (getenv(APP_ID_ENVIRONMENT_VARIABLE) or "").strip()
            if not app_id:
                raise MissingAppIdError
            interval = args.interval / 1000
            c = (client_factory or _default_client)(app_id, interval)
            c.on_retry = notify_retry
            clients.append(c)
            return c

        def create_downloader() -> BulkFileDownloader:
            d = downloader_factory()
            d.on_retry = notify_retry
            return d

        if args.command == "download":
            try:
                return EXIT_OK if run_download(args, stdout, stderr, create_downloader) else EXIT_ERROR
            except DownloadUsageError as e:
                raise UsageError(str(e)) from None

        if args.command == "check":
            try:
                return EXIT_OK if run_check(args, stdout, stderr, create_client) else EXIT_ERROR
            except CheckUsageError as e:
                raise UsageError(str(e)) from None
            finally:
                for c in clients:
                    c.close()

        number_list = _read_list(args, stderr) if args.command in ("num", "file") else None
        found: set[str] = set()

        try:
            if args.command == "num":
                items = _num(args, number_list, found, create_client, warnings)
            elif args.command == "diff":
                items = _diff(args, create_client, warnings)
            elif args.command == "name":
                items = _name(args, create_client, warnings)
            elif args.command == "convert":
                items = _convert(args, warnings)
            else:
                items = _file(args, number_list, found, stderr)
            # 最初の 1 件を取ってから書き始める。エラーのときに "[" や見出し行だけを出したり、
            # 既存の出力ファイルを空にしたりしない
            fetched = _fetch_first(items)
            output_started = True
            _write(fetched, args, stdout)
        finally:
            for c in clients:
                c.close()

        for w in warnings:
            stderr.write(f"注意: {w}\n")
        if number_list is not None:
            number_list.write_not_found(found, stderr)
        return EXIT_OK
    except SystemExit as e:  # --help / --version
        return int(e.code or 0)
    except UsageError as e:
        stderr.write(f"エラー: {e}\n使い方は houjin --help を参照してください。\n")
        return EXIT_USAGE
    except MissingAppIdError:
        stderr.write(f"エラー: 環境変数 {APP_ID_ENVIRONMENT_VARIABLE} にアプリケーションIDを設定してください。\n")
        return EXIT_NO_APP_ID
    except BulkFileFormatError as e:
        stderr.write(f"エラー: {e}\n")
        if args.command == "convert":
            stderr.write(_CONVERT_HINT)
        else:
            stderr.write(_CORRUPTED_HINT if e.reason is BulkFileErrorReason.CORRUPTED else _NOT_BULK_FILE_HINT)
        write_incomplete_note()
        return EXIT_ERROR
    except OSError as e:
        stderr.write(f"エラー: {e}\n")
        return EXIT_ERROR
    except (
        HoujinBangouApiError,
        BulkFileDownloadError,
        HoujinBangouFormatError,
        httpx.HTTPError,
        ParseError,
        DefusedXmlException,
    ) as e:
        stderr.write(f"エラー: {_error_message(e)}\n")
        write_incomplete_note()
        return EXIT_ERROR
    except ValueError as e:  # ライブラリ側の引数チェック
        stderr.write(f"エラー: {e}\n")
        return EXIT_USAGE
    except KeyboardInterrupt:
        stderr.write("中断しました。\n")
        return EXIT_ERROR


def _error_message(error: Exception) -> str:
    if isinstance(error, httpx.TimeoutException):
        return "法人番号Web-APIから時間内に応答がありませんでした。"
    return str(error)


def _default_client(app_id: str, interval: float) -> HoujinBangouClient:
    return HoujinBangouClient(app_id, division_interval=interval)


def _fetch_first(items: Iterator[Corporation]) -> Iterator[Corporation]:
    """最初の 1 件を先に取得し、続きと合わせて返す。"""
    first = list(itertools.islice(items, 1))
    return itertools.chain(first, items)


def _write(items: Iterator[Corporation], args: argparse.Namespace, stdout: TextIO) -> None:
    def writer(items: Iterator[Corporation], out: IO[str]) -> None:
        if args.format == "json":
            write_json(items, out)
        else:
            write_csv(items, out, "\t" if args.format == "tsv" else ",")

    with _open_output(args, stdout)() as out:
        writer(items, out)


def _open_output(args: argparse.Namespace, stdout: TextIO) -> Callable[[], contextlib.AbstractContextManager[IO[str]]]:
    """出力先を開く関数を返す。書き始めるときに呼ぶ（開いた時点で既存のファイルは空になる）。"""

    @contextlib.contextmanager
    def open_output() -> Iterator[IO[str]]:
        if args.output is not None:
            # newline="" で書き、CSV の CRLF をそのまま残す
            with open(args.output, "w", encoding="utf-8-sig" if args.bom else "utf-8", newline="") as f:
                yield f
            return
        if args.bom:
            stdout.write("\ufeff")
        try:
            yield stdout
        finally:
            stdout.flush()  # 途中で失敗したときも、エラーより先に出力する

    return open_output


def main(argv: Sequence[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", newline="")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8")
    return run(sys.argv[1:] if argv is None else argv, sys.stdout, sys.stderr)


if __name__ == "__main__":  # pragma: no cover
    sys.exit(main())
