import asyncio
from datetime import date

import httpx
import pytest

from houjin_bangou import (
    AsyncHoujinBangouClient,
    CorporationCategory,
    DiffQuery,
    HoujinBangouApiError,
    HoujinBangouClient,
    NameQuery,
    NameSearchMode,
    NameSearchTarget,
    app_id_from_env,
)
from tests.helpers import DATA, FakeApi


def test_num_builds_request_and_parses_response() -> None:
    api = FakeApi().respond_xml("num_two.xml")
    with api.client() as client:
        r = client.get_by_number(["7000012050002", "1180301018771"], include_history=True)

    assert len(r.corporations) == 2
    url = api.requests[0].url
    assert f"{url.scheme}://{url.host}{url.path}" == "https://api.houjin-bangou.nta.go.jp/4/num"
    q = api.query()
    assert q["id"] == "TESTAPPID0001"
    assert q["number"] == "7000012050002,1180301018771"
    assert q["history"] == "1"
    assert q["type"] == "12"
    assert list(q) == ["id", "number", "history", "type"]


def test_num_validates_before_sending() -> None:
    api = FakeApi()
    client = api.client()
    with pytest.raises(ValueError):
        client.get_by_number([])
    with pytest.raises(ValueError):
        client.get_by_number("123")
    with pytest.raises(ValueError):
        client.get_by_number(["7000012050002"] * 11)
    assert api.requests == []


def test_diff_builds_request_with_conditions() -> None:
    api = FakeApi().respond_xml("diff_page1.xml")
    api.client().get_diff(
        DiffQuery(
            from_date=date(2026, 12, 1),
            to_date=date(2026, 12, 14),
            address="13",
            kinds=[CorporationCategory.REGISTERED_CORPORATION, CorporationCategory.OTHER],
            divide=3,
        )
    )

    assert api.requests[0].url.path.endswith("/4/diff")
    q = api.query()
    assert q["from"] == "2026-12-01"
    assert q["to"] == "2026-12-14"
    assert q["address"] == "13"
    assert q["kind"] == "03,04"
    assert q["divide"] == "3"
    assert q["type"] == "12"


def test_diff_validates_dates_and_kinds() -> None:
    client = FakeApi().client()
    with pytest.raises(ValueError):
        client.get_diff(DiffQuery(from_date=date(2026, 12, 2), to_date=date(2026, 12, 1)))
    with pytest.raises(ValueError):
        client.get_diff(DiffQuery(from_date=date(2026, 12, 1), to_date=date(2026, 12, 1), kinds=[1, 2, 3, 4, 1]))  # type: ignore[list-item]
    with pytest.raises(ValueError):
        client.get_diff(DiffQuery(from_date=date(2026, 12, 1), to_date=date(2026, 12, 1), divide=0))


@pytest.mark.parametrize(
    ("start", "last_allowed", "first_rejected"),
    [
        (date(2026, 10, 1), date(2026, 11, 19), date(2026, 11, 20)),
        (date(2026, 2, 1), date(2026, 3, 22), date(2026, 3, 23)),
    ],
)
def test_diff_accepts_50_days_including_both_ends(start: date, last_allowed: date, first_rejected: date) -> None:
    api = FakeApi().respond_xml("empty.xml")
    client = api.client()

    client.get_diff(DiffQuery(start, last_allowed))
    with pytest.raises(ValueError, match=f"指定は 51 日間。.*終了日は {last_allowed} まで"):
        client.get_diff(DiffQuery(start, first_rejected))

    assert len(api.requests) == 1


def test_name_encodes_japanese_and_omits_unset_options() -> None:
    api = FakeApi().respond_xml("empty.xml")
    api.client().search_by_name(NameQuery(name="国税 商事&Co"))

    assert "name=%E5%9B%BD%E7%A8%8E%20%E5%95%86%E4%BA%8B%26Co" in str(api.requests[0].url)
    q = api.query()
    assert q["name"] == "国税 商事&Co"
    for key in ["mode", "target", "address", "kind", "change", "close", "from", "to"]:
        assert key not in q, key
    assert q["divide"] == "1"


def test_name_sends_all_options() -> None:
    api = FakeApi().respond_xml("empty.xml")
    api.client().search_by_name(
        NameQuery(
            name="サンプル",
            mode=NameSearchMode.PARTIAL,
            target=NameSearchTarget.ENGLISH,
            address="13101",
            kinds=[CorporationCategory.NATIONAL_ORGAN],
            include_history=True,
            include_closed=False,
            assigned_from=date(2015, 10, 5),
            assigned_to=date(2020, 1, 1),
        )
    )

    q = api.query()
    assert q["mode"] == "2"
    assert q["target"] == "3"
    assert q["address"] == "13101"
    assert q["kind"] == "01"
    assert q["change"] == "1"
    assert q["close"] == "0"
    assert q["from"] == "2015-10-05"
    assert q["to"] == "2020-01-01"


def test_iter_diff_follows_divisions() -> None:
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml")
    names = [c.name for c in api.client().iter_diff(DiffQuery(from_date=date(2026, 12, 1), to_date=date(2026, 12, 1)))]

    assert names == ["分割テスト1", "分割テスト2"]
    assert [api.query(i)["divide"] for i in range(2)] == ["1", "2"]


def test_error_400_is_parsed_into_code_and_message() -> None:
    api = FakeApi().respond(400, "041,法人番号は10件以内で指定してください。".encode())
    with pytest.raises(HoujinBangouApiError) as e:
        api.client("SECRETAPPID99").get_by_number("7000012050002")

    assert e.value.status_code == 400
    assert e.value.error_code == "041"
    assert e.value.api_message == "法人番号は10件以内で指定してください。"
    assert "SECRETAPPID99" not in repr(e.value) + str(e.value)


def test_error_400_with_multiple_lines_keeps_all_errors() -> None:
    api = FakeApi().respond(400, (DATA / "api/error_400_multiple.csv").read_bytes())
    with pytest.raises(HoujinBangouApiError) as e:
        api.client().get_by_number("7000012050002")

    assert [x.code for x in e.value.errors] == ["013", "051", "063"]
    assert e.value.errors[1].message == "所在地は2桁又は5桁で指定してください。"
    assert e.value.error_code == "013"
    assert e.value.api_message == "取得期間開始日は2015-12-01以降を指定してください。"
    assert str(e.value) == (
        "法人番号Web-APIがエラーを返しました (HTTP 400, 3 件): "
        "013 取得期間開始日は2015-12-01以降を指定してください。 / "
        "051 所在地は2桁又は5桁で指定してください。 / 063 法人種別の項目値が正しくありません。"
    )


def test_html_error_body_has_no_error_code() -> None:
    api = FakeApi().respond(404, b"<html>\r\n<title>404 Not Found</title></html>")
    with pytest.raises(HoujinBangouApiError) as e:
        api.client().get_by_number("7000012050002")
    assert e.value.error_code is None
    assert e.value.errors == ()
    assert "アプリケーションID" in str(e.value)


def test_real_api_responses_are_parsed() -> None:
    api = (
        FakeApi()
        .respond_xml("api/num.xml")
        .respond_xml("api/num_not_found.xml")
        .respond_xml("api/diff_page1_excerpt.xml")
    )
    client = api.client()

    assert [c.name for c in client.get_by_number("7000012050002").corporations] == ["国税庁"]

    not_found = client.get_by_number("1234567890123")
    assert not_found.count == 0
    assert not not_found.corporations

    diff = client.get_diff(DiffQuery(date(2026, 12, 8), date(2026, 12, 8)))
    assert (diff.count, diff.divide_number, diff.divide_size) == (2186, 1, 2)
    assert diff.has_next_division
    assert [c.latest for c in diff.corporations] == [False, False, True]


def test_error_body_in_shift_jis_is_decoded() -> None:
    api = FakeApi().respond(400, "100,商号又は名称が指定されていません。".encode("cp932"))
    with pytest.raises(HoujinBangouApiError) as e:
        api.client().get_by_number("7000012050002")
    assert e.value.error_code == "100"
    assert e.value.api_message == "商号又は名称が指定されていません。"


@pytest.mark.parametrize(("status", "expected"), [(403, "アクセスが制限"), (404, "アプリケーションID"), (500, "障害")])
def test_error_without_body_has_helpful_message(status: int, expected: str) -> None:
    api = FakeApi().respond(status, b"")
    with pytest.raises(HoujinBangouApiError) as e:
        api.client("SECRETAPPID99").get_by_number("7000012050002")
    assert e.value.status_code == status
    assert e.value.error_code is None
    assert expected in str(e.value)
    assert "SECRETAPPID99" not in repr(e.value) + str(e.value)


def test_repr_does_not_show_app_id() -> None:
    assert "SECRETAPPID99" not in repr(FakeApi().client("SECRETAPPID99"))


def test_app_id_from_env(monkeypatch: pytest.MonkeyPatch) -> None:
    name = "HOUJIN_BANGOU_TEST_UNSET_VARIABLE"
    monkeypatch.delenv(name, raising=False)
    with pytest.raises(ValueError):
        app_id_from_env(name)
    monkeypatch.setenv(name, " ABC ")
    assert app_id_from_env(name) == "ABC"
    assert isinstance(HoujinBangouClient.from_env(name), HoujinBangouClient)


def test_empty_app_id_is_rejected() -> None:
    with pytest.raises(ValueError):
        HoujinBangouClient(" ")


def test_async_client_follows_divisions() -> None:
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml").respond_xml("num_two.xml")

    async def run() -> tuple[list[str | None], int]:
        http = httpx.AsyncClient(transport=httpx.MockTransport(api.handler))
        async with AsyncHoujinBangouClient("TESTAPPID0001", http_client=http) as client:
            names = [c.name async for c in client.iter_diff(DiffQuery(date(2026, 12, 1), date(2026, 12, 1)))]
            r = await client.get_by_number("7000012050002")
        await http.aclose()
        return names, len(r.corporations)

    names, count = asyncio.run(run())
    assert names == ["分割テスト1", "分割テスト2"]
    assert count == 2
