"""一時的な失敗の再試行（C# 版 RetryTests の移植）。"""

import asyncio
import io

import httpx
import pytest

from houjin_bangou import AsyncHoujinBangouClient, HoujinBangouApiError, HoujinBangouClient, HoujinBangouRetry
from houjin_bangou.cli import EXIT_ERROR, run
from tests.helpers import FakeApi

NUMBER = "7000012050002"


def flaky_api() -> FakeApi:
    return (
        FakeApi()
        .fail(httpx.ConnectError("接続できません"))
        .fail(httpx.ReadTimeout("timeout"))
        .respond(503, b"")
        .respond_xml("num_two.xml")
    )


def test_transient_failures_are_retried_with_the_same_request() -> None:
    api = flaky_api()
    retries: list[HoujinBangouRetry] = []
    client = api.client("SECRETAPPID99", max_retries=3)
    client.on_retry = retries.append

    r = client.get_by_number(NUMBER)

    assert len(r.corporations) == 2
    assert len(api.requests) == 4
    assert len({str(q.url) for q in api.requests}) == 1
    assert [x.attempt for x in retries] == [1, 2, 3]
    assert isinstance(retries[0].error, httpx.ConnectError)
    assert "SECRETAPPID99" not in repr(retries)


def test_async_client_retries() -> None:
    api = flaky_api()
    retries: list[HoujinBangouRetry] = []

    async def main() -> int:
        async with httpx.AsyncClient(transport=httpx.MockTransport(api.handler)) as http:
            client = AsyncHoujinBangouClient("X", http_client=http, retry_delay=0.0, on_retry=retries.append)
            return len((await client.get_by_number(NUMBER)).corporations)

    assert asyncio.run(main()) == 2
    assert len(api.requests) == 4
    assert len(retries) == 3


def test_last_error_is_raised_after_max_retries() -> None:
    api = FakeApi().respond(502, b"").respond(502, b"").respond(500, b"")
    with pytest.raises(HoujinBangouApiError) as e:
        api.client(max_retries=2).get_by_number(NUMBER)
    assert e.value.status_code == 500
    assert len(api.requests) == 3


@pytest.mark.parametrize("status", [400, 403, 404, 429])
def test_other_errors_are_not_retried(status: int) -> None:
    api = FakeApi().respond(status, b"")
    with pytest.raises(HoujinBangouApiError):
        api.client(max_retries=3).get_by_number(NUMBER)
    assert len(api.requests) == 1


def test_delay_doubles_and_is_not_shorter_than_the_request_interval() -> None:
    def delays(interval: float) -> list[float | None]:
        with HoujinBangouClient("X", division_interval=interval) as client:
            return [client._before_retry(i, httpx.ConnectError("x")) for i in range(1, 5)]

    assert delays(0) == [2, 4, 8, None]
    assert delays(5) == [5, 5, 8, None]


def test_negative_options_are_rejected() -> None:
    with pytest.raises(ValueError):
        HoujinBangouClient("X", max_retries=-1)
    with pytest.raises(ValueError):
        HoujinBangouClient("X", retry_delay=-1)


def test_cli_reports_each_retry_and_the_timeout() -> None:
    api = FakeApi().respond(503, b"")
    for _ in range(3):
        api.fail(httpx.ReadTimeout("timeout"))
    stdout, stderr = io.StringIO(), io.StringIO()

    code = run(
        ["num", NUMBER],
        stdout,
        stderr,
        getenv=lambda _: "SECRETAPPID99",
        client_factory=lambda app_id, interval: api.client(app_id, max_retries=3),
    )

    assert code == EXIT_ERROR
    assert stdout.getvalue() == ""
    err = stderr.getvalue()
    assert "(HTTP 503)" in err
    assert "0 秒後に再試行します（1/3）。" in err
    assert "注意: 法人番号Web-APIから時間内に応答がありませんでした。 0 秒後に再試行します（3/3）。" in err
    assert "エラー: 法人番号Web-APIから時間内に応答がありませんでした。" in err
    assert "SECRETAPPID99" not in err
