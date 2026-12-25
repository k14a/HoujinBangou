"""国税庁 法人番号システム Web-API (Ver.4) のクライアント（C# 版 HoujinBangouClient の移植）。

応答は XML (type=12) で受け取る。同期版 :class:`HoujinBangouClient` と非同期版 :class:`AsyncHoujinBangouClient` がある。
"""

from __future__ import annotations

import asyncio
import os
import time
from collections.abc import AsyncIterator, Callable, Iterable, Iterator, Sequence
from dataclasses import dataclass, replace
from datetime import date, timedelta
from types import TracebackType
from typing import TypeVar
from urllib.parse import quote

import httpx

from houjin_bangou.codes import CorporationCategory
from houjin_bangou.constants import APP_ID_ENVIRONMENT_VARIABLE
from houjin_bangou.errors import HoujinBangouApiError, HoujinBangouApiErrorDetail
from houjin_bangou.models import Corporation, CorporationsResponse
from houjin_bangou.queries import MAX_DIFF_PERIOD_DAYS, DiffQuery, NameQuery
from houjin_bangou.xml_parser import parse_response

#: Web-API のベース URL。
DEFAULT_BASE_URL = "https://api.houjin-bangou.nta.go.jp/"

#: 一度に指定できる法人番号の最大件数。
MAX_NUMBERS_PER_REQUEST = 10

#: 一度に指定できる法人種別の最大件数。
MAX_KINDS = 4

#: 一時的な失敗のときに再試行する回数の上限（リクエスト 1 回あたり）の既定値。
DEFAULT_MAX_RETRIES = 3

#: 最初の再試行までの待ち時間（秒）の既定値。2 回目からは倍に延ばす。
DEFAULT_RETRY_DELAY = 2.0

_XML_RESPONSE_TYPE = "12"

Query = list[tuple[str, str]]
_Self = TypeVar("_Self", bound="_ClientBase")


def app_id_from_env(variable: str = APP_ID_ENVIRONMENT_VARIABLE) -> str:
    """環境変数からアプリケーションID を読む。未設定または空なら ValueError。"""
    value = os.environ.get(variable, "").strip()
    if not value:
        raise ValueError(f"環境変数 {variable} にアプリケーションIDが設定されていません。")
    return value


@dataclass(frozen=True)
class HoujinBangouRetry:
    """これから行う再試行の内容。"""

    attempt: int
    """何回目の再試行か（1 から）。"""
    max_retries: int
    """再試行の回数の上限。"""
    delay: float
    """再試行までの待ち時間（秒）。"""
    error: Exception
    """再試行の原因になった例外。"""


class _ClientBase:
    """同期版・非同期版で共通の、リクエストの組み立てと応答の解釈。"""

    def __init__(
        self,
        application_id: str,
        *,
        base_url: str = DEFAULT_BASE_URL,
        api_version: int = 4,
        division_interval: float = 0.0,
        max_retries: int = DEFAULT_MAX_RETRIES,
        retry_delay: float = DEFAULT_RETRY_DELAY,
        on_retry: Callable[[HoujinBangouRetry], None] | None = None,
    ) -> None:
        if not application_id or not application_id.strip():
            raise ValueError("アプリケーションIDが空です。")
        if max_retries < 0:
            raise ValueError("再試行の回数は 0 以上を指定してください。")
        if retry_delay < 0:
            raise ValueError("再試行までの待ち時間は 0 以上を指定してください。")
        self._application_id = application_id.strip()
        self._base_url = base_url if base_url.endswith("/") else base_url + "/"
        self._api_version = api_version
        self.division_interval = division_interval
        """分割ファイルを続けて取得するときのリクエスト間隔（秒）。既定は 0。"""
        self.max_retries = max_retries
        """一時的な失敗のときに再試行する回数の上限（リクエスト 1 回あたり）。既定は 3。0 なら再試行しない。

        再試行するのは、接続の失敗・切断・タイムアウトと HTTP 5xx だけ。
        アクセス制限（HTTP 403）や条件の誤り（HTTP 400）などは、繰り返しても直らないので再試行しない。
        """
        self.retry_delay = retry_delay
        """最初の再試行までの待ち時間（秒）。既定は 2。2 回目からは倍に延ばす（2 秒、4 秒、8 秒）。

        ``division_interval`` のほうが長ければ、そちらを使う。
        """
        self.on_retry = on_retry
        """再試行の前（待ち始める前）に呼ばれる。ログや画面への表示に使う。"""

    @classmethod
    def from_env(cls: type[_Self], variable: str = APP_ID_ENVIRONMENT_VARIABLE, **kwargs: object) -> _Self:
        """環境変数からアプリケーションID を読んでクライアントを作る。"""
        return cls(app_id_from_env(variable), **kwargs)  # type: ignore[arg-type]

    def __repr__(self) -> str:
        # アプリケーションID は表示しない
        return f"{type(self).__name__}(base_url={self._base_url!r}, api_version={self._api_version})"

    def build_url(self, endpoint: str, query: Query) -> str:
        """リクエスト URL を組み立てる（値は UTF-8 で URL エンコードし、空白は %20 にする）。"""
        full = [("id", self._application_id), *query, ("type", _XML_RESPONSE_TYPE)]
        qs = "&".join(f"{quote(k, safe='')}={quote(v, safe='')}" for k, v in full)
        return f"{self._base_url}{self._api_version}/{endpoint}?{qs}"

    @staticmethod
    def _num_query(corporate_numbers: str | Iterable[str], include_history: bool) -> Query:
        numbers = [corporate_numbers] if isinstance(corporate_numbers, str) else list(corporate_numbers)
        numbers = [(n or "").strip() for n in numbers]
        if not numbers:
            raise ValueError("法人番号を 1 件以上指定してください。")
        if len(numbers) > MAX_NUMBERS_PER_REQUEST:
            raise ValueError(f"法人番号は {MAX_NUMBERS_PER_REQUEST} 件以内で指定してください。")
        for n in numbers:
            if len(n) != 13 or not (n.isascii() and n.isdigit()):
                raise ValueError(f"法人番号は 13 桁の半角数字で指定してください: {n}")
        return [("number", ",".join(numbers)), ("history", "1" if include_history else "0")]

    @staticmethod
    def _diff_query(query: DiffQuery) -> Query:
        if query.from_date > query.to_date:
            raise ValueError("取得期間開始日は終了日以前を指定してください。")
        days = (query.to_date - query.from_date).days + 1
        if days > MAX_DIFF_PERIOD_DAYS:
            last = query.from_date + timedelta(days=MAX_DIFF_PERIOD_DAYS - 1)
            raise ValueError(
                f"取得期間は開始日と終了日を含めて {MAX_DIFF_PERIOD_DAYS} 日以内で指定してください"
                f"（指定は {days} 日間。"
                f"開始日が {query.from_date.isoformat()} なら終了日は {last.isoformat()} まで）。"
                "変更の内容を調べるときは、期間を分けて取得してください。"
                "最新の状態だけが必要なときは、国税庁の全件データ（zip）を使ってください。"
            )
        _validate_divide(query.divide)
        q: Query = [("from", query.from_date.isoformat()), ("to", query.to_date.isoformat())]
        _add_if(q, "address", query.address)
        _add_if(q, "kind", _format_kinds(query.kinds))
        q.append(("divide", str(query.divide)))
        return q

    @staticmethod
    def _name_query(query: NameQuery) -> Query:
        if not query.name or not query.name.strip():
            raise ValueError("商号又は名称を指定してください。")
        if query.assigned_from and query.assigned_to and query.assigned_from > query.assigned_to:
            raise ValueError("法人番号指定年月日の開始日は終了日以前を指定してください。")
        _validate_divide(query.divide)
        q: Query = [("name", query.name)]
        _add_if(q, "mode", None if query.mode is None else str(int(query.mode)))
        _add_if(q, "target", None if query.target is None else str(int(query.target)))
        _add_if(q, "address", query.address)
        _add_if(q, "kind", _format_kinds(query.kinds))
        _add_if(q, "change", _flag(query.include_history))
        _add_if(q, "close", _flag(query.include_closed))
        _add_if(q, "from", _iso(query.assigned_from))
        _add_if(q, "to", _iso(query.assigned_to))
        q.append(("divide", str(query.divide)))
        return q

    def _before_retry(self, attempt: int, error: Exception) -> float | None:
        """再試行するなら待ち時間（秒）を、しないなら None を返す。"""
        if attempt > self.max_retries or not _is_transient(error):
            return None
        delay = max(self.retry_delay * 2 ** (attempt - 1), self.division_interval)
        if self.on_retry is not None:
            self.on_retry(HoujinBangouRetry(attempt, self.max_retries, delay, error))
        return delay

    @staticmethod
    def _handle(response: httpx.Response) -> CorporationsResponse:
        if not response.is_success:
            raise create_api_error(response.status_code, response.content)
        return parse_response(response.content)


class HoujinBangouClient(_ClientBase):
    """同期版のクライアント。``with`` で使うと内部の HTTP クライアントを閉じる。

    >>> with HoujinBangouClient.from_env() as client:  # doctest: +SKIP
    ...     r = client.get_by_number("7000012050002")
    """

    def __init__(
        self,
        application_id: str,
        *,
        http_client: httpx.Client | None = None,
        base_url: str = DEFAULT_BASE_URL,
        api_version: int = 4,
        division_interval: float = 0.0,
        timeout: float = 30.0,
        max_retries: int = DEFAULT_MAX_RETRIES,
        retry_delay: float = DEFAULT_RETRY_DELAY,
        on_retry: Callable[[HoujinBangouRetry], None] | None = None,
    ) -> None:
        super().__init__(
            application_id,
            base_url=base_url,
            api_version=api_version,
            division_interval=division_interval,
            max_retries=max_retries,
            retry_delay=retry_delay,
            on_retry=on_retry,
        )
        self._owns_http = http_client is None
        self._http = http_client or httpx.Client(timeout=timeout)

    def __enter__(self) -> HoujinBangouClient:
        return self

    def __exit__(
        self, exc_type: type[BaseException] | None, exc: BaseException | None, tb: TracebackType | None
    ) -> None:
        self.close()

    def close(self) -> None:
        """内部で作った HTTP クライアントを閉じる（渡されたものは閉じない）。"""
        if self._owns_http:
            self._http.close()

    def get_by_number(
        self, corporate_numbers: str | Iterable[str], include_history: bool = False
    ) -> CorporationsResponse:
        """法人番号を指定して取得する（/num）。最大 10 件。"""
        return self._send("num", self._num_query(corporate_numbers, include_history))

    def get_diff(self, query: DiffQuery) -> CorporationsResponse:
        """取得期間を指定して取得する（/diff）。分割ファイルのうち ``query.divide`` 番目だけを返す。"""
        return self._send("diff", self._diff_query(query))

    def search_by_name(self, query: NameQuery) -> CorporationsResponse:
        """法人名を指定して検索する（/name）。分割ファイルのうち ``query.divide`` 番目だけを返す。"""
        return self._send("name", self._name_query(query))

    def iter_diff(self, query: DiffQuery) -> Iterator[Corporation]:
        """取得期間指定の結果を、分割ファイルを順に取得しながらすべて返す。"""
        return self._iter_all(query.divide, lambda d: self.get_diff(replace(query, divide=d)))

    def iter_name(self, query: NameQuery) -> Iterator[Corporation]:
        """法人名指定の結果を、分割ファイルを順に取得しながらすべて返す。"""
        return self._iter_all(query.divide, lambda d: self.search_by_name(replace(query, divide=d)))

    def _iter_all(self, start: int, fetch: Callable[[int], CorporationsResponse]) -> Iterator[Corporation]:
        divide = start
        while True:
            response = fetch(divide)
            yield from response.corporations
            if not response.has_next_division:
                return
            divide = response.divide_number + 1
            if self.division_interval > 0:
                time.sleep(self.division_interval)

    def _send(self, endpoint: str, query: Query) -> CorporationsResponse:
        url = self.build_url(endpoint, query)
        attempt = 0
        while True:
            attempt += 1
            try:
                return self._handle(self._http.get(url))
            except (httpx.TransportError, HoujinBangouApiError) as e:
                delay = self._before_retry(attempt, e)
                if delay is None:
                    raise
            time.sleep(delay)


class AsyncHoujinBangouClient(_ClientBase):
    """非同期版のクライアント。``async with`` で使うと内部の HTTP クライアントを閉じる。"""

    def __init__(
        self,
        application_id: str,
        *,
        http_client: httpx.AsyncClient | None = None,
        base_url: str = DEFAULT_BASE_URL,
        api_version: int = 4,
        division_interval: float = 0.0,
        timeout: float = 30.0,
        max_retries: int = DEFAULT_MAX_RETRIES,
        retry_delay: float = DEFAULT_RETRY_DELAY,
        on_retry: Callable[[HoujinBangouRetry], None] | None = None,
    ) -> None:
        super().__init__(
            application_id,
            base_url=base_url,
            api_version=api_version,
            division_interval=division_interval,
            max_retries=max_retries,
            retry_delay=retry_delay,
            on_retry=on_retry,
        )
        self._owns_http = http_client is None
        self._http = http_client or httpx.AsyncClient(timeout=timeout)

    async def __aenter__(self) -> AsyncHoujinBangouClient:
        return self

    async def __aexit__(
        self, exc_type: type[BaseException] | None, exc: BaseException | None, tb: TracebackType | None
    ) -> None:
        await self.aclose()

    async def aclose(self) -> None:
        """内部で作った HTTP クライアントを閉じる（渡されたものは閉じない）。"""
        if self._owns_http:
            await self._http.aclose()

    async def get_by_number(
        self, corporate_numbers: str | Iterable[str], include_history: bool = False
    ) -> CorporationsResponse:
        """法人番号を指定して取得する（/num）。最大 10 件。"""
        return await self._send("num", self._num_query(corporate_numbers, include_history))

    async def get_diff(self, query: DiffQuery) -> CorporationsResponse:
        """取得期間を指定して取得する（/diff）。"""
        return await self._send("diff", self._diff_query(query))

    async def search_by_name(self, query: NameQuery) -> CorporationsResponse:
        """法人名を指定して検索する（/name）。"""
        return await self._send("name", self._name_query(query))

    async def iter_diff(self, query: DiffQuery) -> AsyncIterator[Corporation]:
        """取得期間指定の結果を、分割ファイルを順に取得しながらすべて返す。"""
        divide = query.divide
        while True:
            response = await self.get_diff(replace(query, divide=divide))
            for c in response.corporations:
                yield c
            if not response.has_next_division:
                return
            divide = response.divide_number + 1
            if self.division_interval > 0:
                await asyncio.sleep(self.division_interval)

    async def iter_name(self, query: NameQuery) -> AsyncIterator[Corporation]:
        """法人名指定の結果を、分割ファイルを順に取得しながらすべて返す。"""
        divide = query.divide
        while True:
            response = await self.search_by_name(replace(query, divide=divide))
            for c in response.corporations:
                yield c
            if not response.has_next_division:
                return
            divide = response.divide_number + 1
            if self.division_interval > 0:
                await asyncio.sleep(self.division_interval)

    async def _send(self, endpoint: str, query: Query) -> CorporationsResponse:
        url = self.build_url(endpoint, query)
        attempt = 0
        while True:
            attempt += 1
            try:
                return self._handle(await self._http.get(url))
            except (httpx.TransportError, HoujinBangouApiError) as e:
                delay = self._before_retry(attempt, e)
                if delay is None:
                    raise
            await asyncio.sleep(delay)


def _is_transient(error: Exception) -> bool:
    """時間をおけば直る可能性がある失敗か。

    HTTP 403 は短時間の大量アクセスによる制限なので、再試行で悪化させないように除く。
    """
    if isinstance(error, HoujinBangouApiError):
        return error.status_code >= 500
    return isinstance(error, httpx.TransportError) and not isinstance(
        error, (httpx.UnsupportedProtocol, httpx.LocalProtocolError)
    )


def create_api_error(status_code: int, body: bytes) -> HoujinBangouApiError:
    """エラー応答を例外にする。

    HTTP 400 の本文は「コード,メッセージ」の行が 1 つ以上並ぶ CSV
    （ヘッダー行なし・引用符なし・UTF-8・改行は LF。2026-12-25 に実際の API で確認）。
    404 などの本文は HTML なので、CSV として読めなければ本文をそのままメッセージにする。
    不正な UTF-8 なら念のため Shift_JIS（cp932）とみなす。
    """
    text = _decode_error_body(body).strip()
    errors = parse_error_body(text)
    if errors:
        return HoujinBangouApiError(status_code, errors[0].code, errors[0].message, errors)
    # HTML のエラーページ等は長すぎるので切り詰める
    message = (text[:200] + "…" if len(text) > 200 else text) or None
    return HoujinBangouApiError(status_code, None, message)


def parse_error_body(body: str) -> list[HoujinBangouApiErrorDetail]:
    """「コード,メッセージ」の行を読む。1 行目がその形でなければ空を返す。"""
    errors: list[HoujinBangouApiErrorDetail] = []
    for line in body.split("\n"):
        line = line.strip()
        if not line:
            continue
        code, comma, message = line.partition(",")
        code = code.strip().strip('"')
        if comma and 3 <= len(code) <= 4 and code.isascii() and code.isdigit():
            errors.append(HoujinBangouApiErrorDetail(code, message.strip().strip('"')))
        elif not errors:
            return []
    return errors


def _decode_error_body(body: bytes) -> str:
    try:
        return body.decode("utf-8")
    except UnicodeDecodeError:
        return body.decode("cp932", errors="replace")


def _validate_divide(divide: int) -> None:
    if divide < 1:
        raise ValueError("分割番号は 1 以上を指定してください。")


def _format_kinds(kinds: Sequence[CorporationCategory] | None) -> str | None:
    if not kinds:
        return None
    if len(kinds) > MAX_KINDS:
        raise ValueError(f"法人種別は {MAX_KINDS} 件以内で指定してください。")
    return ",".join(CorporationCategory(k).code for k in kinds)


def _add_if(q: Query, key: str, value: str | None) -> None:
    if value:
        q.append((key, value))


def _flag(value: bool | None) -> str | None:
    return None if value is None else ("1" if value else "0")


def _iso(value: date | None) -> str | None:
    return None if value is None else value.isoformat()
