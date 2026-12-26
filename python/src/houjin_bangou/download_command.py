"""houjin download: 手元のフォルダを最新にするのに足りない一括ファイルをダウンロードする。

C# 版 BulkFileDownloadCommand.cs の移植。出力の文言は C# 版とそろえる。
"""

from __future__ import annotations

import argparse
import os
import time
from collections.abc import Callable
from datetime import date, timedelta
from typing import TextIO, TypeVar

from houjin_bangou.bulk_file import CsvEncoding, detect_format
from houjin_bangou.bulk_files import BulkFileKind, BulkFileName, diff_provided_dates
from houjin_bangou.downloader import BulkFileDownloader, BulkFileDownloadError, BulkFileFormat, BulkFileLink
from houjin_bangou.errors import BulkFileFormatError

_EXTENSIONS = (".zip", ".csv", ".xml")
_TYPES = {
    "csv": BulkFileFormat.CSV_UNICODE,
    "csv-sjis": BulkFileFormat.CSV_SHIFT_JIS,
    "xml": BulkFileFormat.XML_UNICODE,
}
_FORMAT_NAMES = {
    BulkFileFormat.CSV_UNICODE: "CSV の Unicode 版",
    BulkFileFormat.CSV_SHIFT_JIS: "CSV の Shift_JIS 版",
    BulkFileFormat.XML_UNICODE: "XML 版",
}
_DETECTED = {
    CsvEncoding.UTF8: BulkFileFormat.CSV_UNICODE,
    CsvEncoding.SHIFT_JIS: BulkFileFormat.CSV_SHIFT_JIS,
    None: BulkFileFormat.XML_UNICODE,
}
_T = TypeVar("_T")


class DownloadUsageError(Exception):
    """引数の誤り（終了コード 2）。"""


def run_download(
    args: argparse.Namespace, stdout: TextIO, stderr: TextIO, create_downloader: Callable[[], BulkFileDownloader]
) -> bool:
    """最新にするのに必要なファイルがそろえば True。"""
    folder: str = args.folder
    area: str = args.area
    format = _TYPES[args.type]
    force: bool = args.force
    interval: float = args.interval / 1000
    if not (len(area) == 2 and area.isascii() and area.isdigit() and (area <= "47" or area == "99")):
        raise DownloadUsageError(
            f"--area は 00（全国）、01〜47（都道府県コード）、99（国外）のいずれかを指定してください: {area}"
        )
    if args.all_date is not None and args.no_diff:
        raise DownloadUsageError("--all-date と --no-diff は同時に指定できません。")
    if os.path.isfile(folder):
        raise DownloadUsageError(f"フォルダではなくファイルです: {folder}")

    files = _read_folder(folder, format, skip_broken=force)
    # --force では手元のファイルをないものとして選び直す（もう提供されていない差分の判定にだけは使う）
    all_files = [f for f in files if not force and f.kind is BulkFileKind.ALL and (f.area or "")[:2] == area]
    diff_dates = {f.date for f in files if f.kind is BulkFileKind.DIFF}

    with create_downloader() as downloader:
        requested = False

        def request(action: Callable[[], _T]) -> _T:
            """サイトへのアクセスは、必ず間隔を空けて 1 つずつ行う。"""
            nonlocal requested
            if requested and interval > 0:
                time.sleep(interval)
            requested = True
            return action()

        diff_links: tuple[BulkFileLink, ...] = ()
        if not args.no_diff:
            diff_links = request(lambda: downloader.get_links(BulkFileKind.DIFF, format))

        def lost_dates(all_date: date) -> list[date]:
            oldest = min(x.date for x in diff_links)
            return [d for d in diff_provided_dates(all_date, oldest - timedelta(days=1)) if d not in diff_dates]

        # 基準にする全件ファイルを決める。手元の全件に差分を足していけるなら、大きな全件はダウンロードし直さない
        downloads: list[BulkFileLink] = []
        if args.all_date is not None:
            base_date: date = args.all_date
            stdout.write(f"全件ファイル: {base_date}（--all-date で指定）\n")
        else:
            local = max((f.date for f in all_files), default=None)
            lost = lost_dates(local) if local is not None and not args.no_diff else []
            if lost:
                stdout.write(
                    f"手元の全件ファイル（{local}）に続く差分のうち、{_join(lost)} はもう提供されていません。"
                    "最新の全件ファイルを使います。\n"
                )
            # 分割されたファイルは、前回の途中で止まって一部だけのことがあるので、サイトの一覧と比べる
            split = any(f.date == local and f.part is not None for f in all_files)
            if local is None or args.no_diff or lost or split:
                links = [
                    x for x in request(lambda: downloader.get_links(BulkFileKind.ALL, format)) if x.area_code == area
                ]
                if not links:
                    raise BulkFileDownloadError(f"地域 {area} の全件ファイルが、ダウンロードページにありません。")
                latest = links[0].date
                if local is None or args.no_diff or lost or latest == local:
                    have = {(f.date, f.part) for f in all_files}
                    downloads.extend(x for x in links if (x.date, x.part) not in have)
                    local = latest
            base_date = local
            sizes = "、".join(x.size for x in downloads)
            state = f"{sizes} をダウンロードします" if downloads else "手元にあります"
            stdout.write(f"全件ファイル: {base_date}（{state}）\n")

        complete = True
        if not args.no_diff:
            newer = sorted((x for x in diff_links if x.date > base_date), key=lambda x: x.date)
            missing = [x for x in newer if force or x.date not in diff_dates]
            downloads.extend(missing)
            if not newer:
                stdout.write("差分ファイル: 全件ファイルより新しい差分はまだありません。\n")
            elif not missing:
                stdout.write(f"差分ファイル: {newer[-1].date} の分まで手元にあります。\n")
            else:
                stdout.write(
                    f"差分ファイル: {len(missing)} 日分をダウンロードします: {_join([x.date for x in missing])}\n"
                )
            lost = lost_dates(base_date)
            if lost:
                complete = False
                stdout.write(
                    f"注意: {_join(lost)} の差分はもう提供されていないので、最新の状態にはできません。"
                    "最新の全件ファイルからやり直すか、Web-API で取り直してください。\n"
                )

        if args.dry_run:
            stdout.write(f"--dry-run なのでダウンロードしていません（対象は {len(downloads)} 個）。\n")
            return complete

        os.makedirs(folder, exist_ok=True)
        retry_note = "最初からダウンロードし直します" if force else "残りをダウンロードします"
        done = 0
        for link in downloads:
            stderr.write(f"ダウンロード中 ({done + 1}/{len(downloads)}): {_describe(link)}\n")
            stderr.flush()
            try:
                path = request(lambda link=link: downloader.download(link, folder, overwrite=force))  # type: ignore[misc]
            except (BulkFileDownloadError, KeyboardInterrupt):
                stderr.write(
                    f"注意: {len(downloads)} 個のうち {done} 個を保存しました。"
                    f"もう一度実行すると、{retry_note}。\n"
                )
                raise
            done += 1
            stdout.write(f"  OK  {path}（{(os.path.getsize(path) + 1023) // 1024:,} KB、署名 OK）\n")
            stdout.flush()
    stdout.write(
        f"{done} 個のファイルをダウンロードしました。\n" if done else "ダウンロードするファイルはありません。\n"
    )
    return complete


def _read_folder(folder: str, format: BulkFileFormat, *, skip_broken: bool) -> list[BulkFileName]:
    """フォルダの直下にある一括ファイル。別の形式が混ざっていればエラーにする（名前が同じで見分けられないため）。"""
    if not os.path.isdir(folder):
        return []
    files: list[BulkFileName] = []
    for name in sorted(os.listdir(folder)):
        path = os.path.join(folder, name)
        if os.path.splitext(name)[1].lower() not in _EXTENSIONS or not os.path.isfile(path):
            continue
        file = BulkFileName.parse(path)
        if file is None:
            continue
        try:
            actual = _DETECTED[detect_format(path)]
        except BulkFileFormatError:
            if skip_broken:
                continue  # 壊れたファイルを取り直せるようにする
            raise
        if actual is not format:
            raise DownloadUsageError(
                f"{path} は {_FORMAT_NAMES[actual]} です。形式が違っても名前が同じなので、"
                f"{_FORMAT_NAMES[format]} は別のフォルダに置いてください。"
            )
        files.append(file)
    return files


def _describe(link: BulkFileLink) -> str:
    part = "" if link.part is None else f" 分割{link.part}"
    if link.kind is BulkFileKind.ALL:
        return f"全件 {link.date} 地域 {link.area_code}{part}（{link.size}）"
    return f"差分 {link.date}{part}（{link.size}）"


def _join(dates: list[date]) -> str:
    return ", ".join(d.isoformat() for d in dates)
