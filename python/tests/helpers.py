"""テスト用の HTTP 応答の差し替え（C# 版 FakeHandler 相当）。"""

from __future__ import annotations

from collections.abc import Callable
from pathlib import Path
from urllib.parse import parse_qsl, urlsplit

import httpx

from houjin_bangou import HoujinBangouClient

DATA = Path(__file__).parents[2] / "testdata"


class FakeApi:
    """リクエストを記録し、用意した応答を順に返す。"""

    def __init__(self) -> None:
        self._responses: list[Callable[[httpx.Request], httpx.Response]] = []
        self.requests: list[httpx.Request] = []

    def respond_xml(self, name: str) -> FakeApi:
        body = (DATA / name).read_bytes()
        self._responses.append(lambda _: httpx.Response(200, content=body, headers={"Content-Type": "application/xml"}))
        return self

    def respond(self, status: int, body: bytes) -> FakeApi:
        self._responses.append(lambda _: httpx.Response(status, content=body))
        return self

    def fail(self, error: Exception) -> FakeApi:
        def respond(_: httpx.Request) -> httpx.Response:
            raise error

        self._responses.append(respond)
        return self

    def handler(self, request: httpx.Request) -> httpx.Response:
        self.requests.append(request)
        if not self._responses:
            raise AssertionError(f"想定外のリクエスト: {request.url}")
        return self._responses.pop(0)(request)

    def client(self, app_id: str = "TESTAPPID0001", interval: float = 0.0, max_retries: int = 0) -> HoujinBangouClient:
        http = httpx.Client(transport=httpx.MockTransport(self.handler))
        return HoujinBangouClient(
            app_id, http_client=http, division_interval=interval, max_retries=max_retries, retry_delay=0.0
        )

    def query(self, index: int = -1) -> dict[str, str]:
        return dict(parse_qsl(urlsplit(str(self.requests[index].url)).query, keep_blank_values=True))
