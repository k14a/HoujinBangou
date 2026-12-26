"""法人番号公表サイトから一括ファイルをダウンロードする（C# 版 BulkFileDownloader.cs の移植）。

サイトには一括ファイル用の API がないので、ページのフォームを送信して受け取る（2026-12-26 に実際のページで確認）。
ページの作りが変わると使えなくなる。そのときは :class:`BulkFileDownloadError` になる。
"""

from __future__ import annotations

import html as html_lib
import os
import re
import time
import uuid
from collections.abc import Callable
from contextlib import suppress
from dataclasses import dataclass
from datetime import date
from enum import Enum
from os import PathLike
from types import TracebackType
from typing import TypeVar

import httpx

from houjin_bangou.bulk_file import ZIP_ERRORS
from houjin_bangou.bulk_files import BulkFileKind, BulkFileName
from houjin_bangou.client import DEFAULT_MAX_RETRIES, DEFAULT_RETRY_DELAY, HoujinBangouRetry
from houjin_bangou.signature import SignatureStatus, verify_zip_signatures

#: 法人番号公表サイトの URL。
DEFAULT_SITE_URL = "https://www.houjin-bangou.nta.go.jp/"

_TOKEN_NAME = "jp.go.nta.houjin_bangou.framework.web.common.CNSFWTokenProcessor.request.token"
# fmt: off
_PREFECTURES = [
    "全国",
    "北海道",
    "青森県",
    "岩手県",
    "宮城県",
    "秋田県",
    "山形県",
    "福島県",
    "茨城県",
    "栃木県",
    "群馬県",
    "埼玉県",
    "千葉県",
    "東京都",
    "神奈川県",
    "新潟県",
    "富山県",
    "石川県",
    "福井県",
    "山梨県",
    "長野県",
    "岐阜県",
    "静岡県",
    "愛知県",
    "三重県",
    "滋賀県",
    "京都府",
    "大阪府",
    "兵庫県",
    "奈良県",
    "和歌山県",
    "鳥取県",
    "島根県",
    "岡山県",
    "広島県",
    "山口県",
    "徳島県",
    "香川県",
    "愛媛県",
    "高知県",
    "福岡県",
    "佐賀県",
    "長崎県",
    "熊本県",
    "大分県",
    "宮崎県",
    "鹿児島県",
    "沖縄県",
]
# fmt: on
_AREA_CODES = {name: f"{i:02d}" for i, name in enumerate(_PREFECTURES)} | {"国外": "99"}

_FILE_NAME = re.compile(r"filename\*?=(?:utf-8'[^']*')?\"?(?P<name>[^\";]+)\"?", re.I)
_TOKEN = re.compile(rf'name="{re.escape(_TOKEN_NAME)}"\s+value="([^"]+)"')
_ITEM = re.compile(
    r"令和(?P<year>[0-9]{1,2}|元)年(?P<month>[0-9]{1,2})月(?P<day>[0-9]{1,2})日"
    r"|<dt[^>]*>\s*(?P<area>[^<\s]+)\s*</dt>"
    r"|doDownload\((?P<no>[0-9]{1,9})\);?\">\s*(?:分割(?P<part>[0-9]{1,2})\s*)?zip\s*(?P<size>[^<\s]+)\s*</a>"
)
_T = TypeVar("_T")


class BulkFileFormat(Enum):
    """ダウンロードする一括ファイルの形式。値はページの見出しの id。"""

    CSV_UNICODE = "csv-unicode"
    """CSV 形式・Unicode（UTF-8）。"""
    CSV_SHIFT_JIS = "csv-sjis"
    """CSV 形式・Shift_JIS（JIS 第一・第二水準にない文字は置き換えられている）。"""
    XML_UNICODE = "xml-unicode"
    """XML 形式・Unicode（UTF-8）。"""


@dataclass(frozen=True, slots=True)
class BulkFileLink:
    """法人番号公表サイトのダウンロードページに載っているファイル 1 つ。"""

    kind: BulkFileKind
    """全件か差分か。"""
    date: date
    """ページに載っている日付（全件は更新日、差分は作成日）。ファイル名の日付と同じ。"""
    format: BulkFileFormat
    """形式。"""
    area_code: str | None
    """全件ファイルの地域（00 全国、01〜47 都道府県、99 国外）。差分は None。"""
    part: int | None
    """分割番号。分割されていなければ None。"""
    file_number: int
    """サイトがファイルに付けている番号。"""
    size: str
    """ページに載っている大きさ（例: 257MB）。"""


class BulkFileDownloadError(Exception):
    """法人番号公表サイトからダウンロードできなかったときの例外（C# 版 BulkFileDownloadException に相当）。"""

    def __init__(self, message: str, status_code: int | None = None, *, transient: bool = False) -> None:
        super().__init__(message)
        self.status_code = status_code
        """HTTP ステータスコード。応答がエラーだったときだけ設定される。"""
        self._transient = transient


class BulkFileDownloader:
    """ダウンロードページから全件・差分ファイルの一覧を読み、ファイルをダウンロードする。アプリケーションID は使わない。

    続けてダウンロードするときの間隔は、呼び出し側で空けること。

    >>> with BulkFileDownloader() as d:  # doctest: +SKIP
    ...     links = d.get_links(BulkFileKind.DIFF)
    ...     d.download(links[0], "diffs")
    """

    def __init__(
        self,
        *,
        http_client: httpx.Client | None = None,
        base_url: str = DEFAULT_SITE_URL,
        timeout: float = 100.0,
        max_retries: int = DEFAULT_MAX_RETRIES,
        retry_delay: float = DEFAULT_RETRY_DELAY,
        on_retry: Callable[[HoujinBangouRetry], None] | None = None,
    ) -> None:
        if max_retries < 0:
            raise ValueError("再試行の回数は 0 以上を指定してください。")
        if retry_delay < 0:
            raise ValueError("再試行までの待ち時間は 0 以上を指定してください。")
        self._base_url = base_url if base_url.endswith("/") else base_url + "/"
        self.max_retries = max_retries
        """一時的な失敗（接続の失敗・切断・タイムアウト・HTTP 5xx）のときに再試行する回数の上限。"""
        self.retry_delay = retry_delay
        """最初の再試行までの待ち時間（秒）。2 回目からは倍に延ばす。"""
        self.on_retry = on_retry
        """再試行の前（待ち始める前）に呼ばれる。"""
        self._tokens: dict[BulkFileKind, str] = {}
        self._owns_http = http_client is None
        # timeout は受信が止まってからの時間。大きなファイルでも、受信が続いているあいだは止めない
        self._http = http_client or httpx.Client(timeout=timeout, follow_redirects=True)

    def __enter__(self) -> BulkFileDownloader:
        return self

    def __exit__(
        self, exc_type: type[BaseException] | None, exc: BaseException | None, tb: TracebackType | None
    ) -> None:
        self.close()

    def close(self) -> None:
        """内部で作った HTTP クライアントを閉じる（渡されたものは閉じない）。"""
        if self._owns_http:
            self._http.close()

    def get_links(
        self, kind: BulkFileKind, format: BulkFileFormat = BulkFileFormat.CSV_UNICODE
    ) -> tuple[BulkFileLink, ...]:
        """いまダウンロードできるファイルの一覧を取得する。"""

        def fetch() -> str:
            response = self._http.get(self._page_url(kind))
            _raise_for_status(response)
            return response.content.decode("utf-8", errors="replace")

        page = self._with_retry(fetch)
        self._tokens[kind] = parse_token(page)
        return parse_links(page, kind, format)

    def download(self, link: BulkFileLink, directory: str | PathLike[str], *, overwrite: bool = False) -> str:
        """ファイルを 1 つダウンロードし、国税庁の署名を確かめてから ``directory`` に置いて、そのパスを返す。

        名前はサイトが付けたもの。途中で失敗したときや署名が正しくないときは、ファイルを残さない。
        同じ名前のファイルがあれば FileExistsError（``overwrite`` が True なら、署名を確かめたあとで置き換える）。
        """
        if link.kind not in self._tokens:
            self.get_links(link.kind, link.format)
        directory = os.fspath(directory)
        # 拡張子を .part にして、途中のファイルが一括ファイルとして読まれないようにする
        temp = os.path.join(directory, f"houjin-download-{uuid.uuid4().hex}.part")
        try:
            name = self._with_retry(lambda: self._save(link, temp))
            _verify_signature(temp, name)
            path = os.path.join(directory, name)
            if not overwrite and os.path.exists(path):
                raise FileExistsError(f"すでにファイルがあります: {path}")
            os.replace(temp, path)
            return path
        finally:
            with suppress(FileNotFoundError):
                os.remove(temp)

    def _page_url(self, kind: BulkFileKind) -> str:
        return f"{self._base_url}download/{'zenken' if kind is BulkFileKind.ALL else 'sabun'}/index.html"

    def _save(self, link: BulkFileLink, path: str) -> str:
        form = {
            _TOKEN_NAME: self._tokens[link.kind],
            "event": "download",
            "selDlFileNo": str(link.file_number),
        }
        with self._http.stream("POST", self._page_url(link.kind), data=form) as response:
            _raise_for_status(response)
            # 中身を受け取る前に、頼んだファイルかを名前で確かめる
            name = _file_name(response, link)
            with open(path, "wb") as f:
                for chunk in response.iter_bytes(1 << 16):
                    f.write(chunk)
        return name

    def _with_retry(self, action: Callable[[], _T]) -> _T:
        attempt = 0
        while True:
            attempt += 1
            try:
                try:
                    return action()
                except httpx.TimeoutException as e:
                    message = "法人番号公表サイトから時間内に応答がありませんでした。"
                    raise BulkFileDownloadError(message, transient=True) from e
                except httpx.HTTPError as e:
                    message = f"法人番号公表サイトとの通信に失敗しました（{e}）。"
                    raise BulkFileDownloadError(message, transient=True) from e
            except BulkFileDownloadError as e:
                if not e._transient or attempt > self.max_retries:
                    raise
                delay = self.retry_delay * 2 ** (attempt - 1)
                if self.on_retry is not None:
                    self.on_retry(HoujinBangouRetry(attempt, self.max_retries, delay, e))
            time.sleep(delay)


def _raise_for_status(response: httpx.Response) -> None:
    status = response.status_code
    if response.is_success:
        return
    if status in (403, 429):
        detail = "アクセスが制限されている可能性があります。時間をおいてからやり直してください。"
    elif status >= 500:
        detail = "サイト側で障害が発生しているか、メンテナンス中の可能性があります。"
    else:
        detail = "ダウンロードページの場所が変わった可能性があります。"
    raise BulkFileDownloadError(
        f"法人番号公表サイトがエラーを返しました (HTTP {status}): {detail}", status, transient=status >= 500
    )


def _file_name(response: httpx.Response, link: BulkFileLink) -> str:
    # 実際の値は「attachment; filename*=utf-8'jp'diff_20261225.zip」
    m = _FILE_NAME.search(response.headers.get("Content-Disposition", ""))
    if m is None:
        raise _page_changed("ファイルの代わりに別の内容が返ってきました")
    name = m["name"]
    # 名前は一括ファイルの形（英数字と _）だけを受け付けるので、フォルダの外を指すことはない
    parsed = BulkFileName.parse(name)
    if (
        parsed is None
        or name != os.path.basename(name)
        or not name.lower().endswith(".zip")
        or (parsed.kind, parsed.date, parsed.part) != (link.kind, link.date, link.part)
        or (parsed.area[:2] if parsed.area else None) != link.area_code
    ):
        raise _page_changed(f"頼んだものと違うファイルが返ってきました: {name}")
    return name


def _verify_signature(path: str, name: str) -> None:
    try:
        checks = verify_zip_signatures(path)
    except ZIP_ERRORS as e:
        raise BulkFileDownloadError(
            f"ダウンロードした {name} は zip として読めません。もう一度実行してください。"
        ) from e
    if not checks or any(c.status is not SignatureStatus.VALID for c in checks):
        raise BulkFileDownloadError(f"ダウンロードした {name} の署名を確かめられなかったので、保存しませんでした。")


# ---- ページの読み取り ----


def _page_changed(what: str) -> BulkFileDownloadError:
    return BulkFileDownloadError(f"{what}。ダウンロードページの作りが変わった可能性があります。")


def parse_token(page: str) -> str:
    """フォームの送信に必要な値を読む。"""
    m = _TOKEN.search(page)
    if m is None:
        raise _page_changed("ダウンロード用のフォームが見つかりません")
    return html_lib.unescape(m[1])


def parse_links(page: str, kind: BulkFileKind, format: BulkFileFormat) -> tuple[BulkFileLink, ...]:
    """ページから、指定した形式のファイルの一覧を読む。

    読めないリンクが 1 つでもあれば例外にする（抜けに気付けるように）。
    """
    start = page.find(f'id="{format.value}"')
    if start < 0:
        raise _page_changed("ファイルの一覧が見つかりません")
    end = page.find("<h2", start)
    section = page[start:] if end < 0 else page[start:end]

    # 日付・地域・リンクを前から順に読み、リンクには直前の日付と地域を付ける
    links: list[BulkFileLink] = []
    current: date | None = None
    area: str | None = None
    for m in _ITEM.finditer(section):
        if m["year"]:
            try:
                current = date(2018 + (1 if m["year"] == "元" else int(m["year"])), int(m["month"]), int(m["day"]))
            except ValueError:
                raise _page_changed(f"ファイルの日付が読めません: {m[0]}") from None
        elif m["area"]:
            area = _AREA_CODES.get(m["area"])
            if area is None:
                raise _page_changed(f"知らない地域があります: {m['area']}")
        else:
            if current is None:
                raise _page_changed("ファイルの日付が読めません")
            if kind is BulkFileKind.ALL and area is None:
                raise _page_changed("ファイルの地域が読めません")
            links.append(
                BulkFileLink(
                    kind=kind,
                    date=current,
                    format=format,
                    area_code=area if kind is BulkFileKind.ALL else None,
                    part=int(m["part"]) if m["part"] else None,
                    file_number=int(m["no"]),
                    size=m["size"],
                )
            )
    if not links or len(links) != section.count("doDownload("):
        raise _page_changed("ファイルの一覧を読み取れません")
    return tuple(links)
