import io
import json
from pathlib import Path

import pytest

from houjin_bangou import HoujinBangouClient, __version__
from houjin_bangou.cli import EXIT_ERROR, EXIT_NO_APP_ID, EXIT_OK, EXIT_USAGE, run
from tests.helpers import DATA, FakeApi


def invoke(args: list[str], api: FakeApi | None = None, app_id: str | None = "TESTAPPID0001") -> tuple[int, str, str]:
    stdout, stderr = io.StringIO(), io.StringIO()

    def factory(key: str, interval: float) -> HoujinBangouClient:
        assert api is not None, "API を呼ばないはずのコマンド"
        return api.client(key, interval)

    code = run(
        args,
        stdout,
        stderr,
        getenv=lambda name: app_id if name == "HOUJIN_BANGOU_APP_ID" else None,
        client_factory=factory,
    )
    return code, stdout.getvalue(), stderr.getvalue()


def corporate_numbers(output: str) -> list[str]:
    return [c["corporateNumber"] for c in json.loads(output)]


def test_no_args_prints_help_and_returns_usage() -> None:
    code, out, _ = invoke([])
    assert code == EXIT_USAGE
    assert "houjin" in out


def test_version() -> None:
    code, out, _ = invoke(["--version"])
    assert code == EXIT_OK
    assert out == f"houjin {__version__}\n"


def test_convert_outputs_json_array() -> None:
    code, out, _ = invoke(["convert", str(DATA / "num_two.xml")], app_id=None)

    assert code == EXIT_OK
    arr = json.loads(out)
    assert len(arr) == 2
    assert arr[0]["corporateNumber"] == "7000012050002"
    assert arr[0]["name"] == "架空商事株式会社"
    assert arr[0]["updateDate"] == "2018-04-02"
    assert arr[0]["latest"] is True
    assert "架空商事株式会社" in out  # 日本語がエスケープされていない


def test_convert_outputs_csv_with_quoting() -> None:
    code, out, _ = invoke(["convert", str(DATA / "num_two.xml"), "--format", "csv"], app_id=None)

    assert code == EXIT_OK
    lines = [x for x in out.split("\r\n") if x]
    assert len(lines) == 3
    assert lines[0].startswith("sequenceNumber,corporateNumber,process,correct,updateDate,")
    assert lines[0].endswith(",furigana,hihyoji")
    assert lines[1].startswith("1,7000012050002,01,0,2018-04-02,2015-10-05,架空商事株式会社,,301,")
    assert '"１－１, ２"' in lines[2]
    assert '"""合併""により解散"' in lines[2]


def test_empty_result_is_empty_json_array() -> None:
    _, out, _ = invoke(["convert", str(DATA / "empty.xml")], app_id=None)
    assert json.loads(out) == []


def test_missing_app_id_returns_exit_code_3() -> None:
    code, _, err = invoke(["num", "7000012050002"], app_id=None)
    assert code == EXIT_NO_APP_ID
    assert "HOUJIN_BANGOU_APP_ID" in err


def test_num_splits_more_than_ten_numbers() -> None:
    api = FakeApi().respond_xml("empty.xml").respond_xml("empty.xml")
    code, _, _ = invoke(["num", *(["7000012050002"] * 12), "--interval", "0"], api)

    assert code == EXIT_OK
    assert len(api.requests) == 2
    assert len(api.query(0)["number"].split(",")) == 10
    assert len(api.query(1)["number"].split(",")) == 2


def test_num_warns_on_bad_check_digit() -> None:
    api = FakeApi().respond_xml("empty.xml")
    code, _, err = invoke(["num", "8000012050002"], api)
    assert code == EXIT_OK
    assert "チェックデジット" in err


def test_diff_without_all_warns_about_remaining_divisions() -> None:
    api = FakeApi().respond_xml("diff_page1.xml")
    code, out, err = invoke(["diff", "--from", "2026-12-01", "--to", "2026-12-01"], api)

    assert code == EXIT_OK
    assert len(json.loads(out)) == 1
    assert "--all" in err


def test_diff_all_fetches_every_division() -> None:
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml")
    code, out, _ = invoke(
        ["diff", "--from", "2026-12-01", "--to", "2026-12-01", "--all", "--interval", "0", "-f", "csv"], api
    )

    assert code == EXIT_OK
    assert len([x for x in out.split("\r\n") if x]) == 3


def test_name_maps_options_to_query() -> None:
    api = FakeApi().respond_xml("empty.xml")
    code, _, _ = invoke(
        ["name", "サンプル", "--mode", "partial", "--target", "exact", "--kind", "03", "--exclude-closed", "--history"],
        api,
    )

    assert code == EXIT_OK
    q = api.query()
    assert q["name"] == "サンプル"
    assert q["mode"] == "2"
    assert q["target"] == "2"
    assert q["kind"] == "03"
    assert q["close"] == "0"
    assert q["change"] == "1"


@pytest.mark.parametrize(
    "args",
    [
        ["num"],
        ["num", "123"],
        ["diff", "--from", "2026-12-01"],
        ["diff", "--from", "2026/12/01", "--to", "2026-12-01"],
        ["name", "a", "--mode", "fuzzy"],
        ["name", "a", "--kind", "05"],
        ["name", "a", "--unknown", "x"],
        ["name", "a", "--all", "--divide", "2"],
        ["bogus"],
    ],
)
def test_usage_errors_return_exit_code_2(args: list[str]) -> None:
    code, _, err = invoke(args, FakeApi())
    assert code == EXIT_USAGE
    assert "エラー" in err


@pytest.mark.parametrize("paging", [[], ["--all"]])
def test_diff_over_50_days_is_usage_error_without_request(paging: list[str]) -> None:
    api = FakeApi()
    code, out, err = invoke(["diff", "--from", "2026-10-01", "--to", "2026-12-01", *paging], api)

    assert code == EXIT_USAGE
    assert out == ""
    assert "50 日以内" in err
    assert "期間を分けて" in err
    assert "全件データ（zip）" in err
    assert api.requests == []


@pytest.mark.parametrize("fmt", ["json", "csv"])
@pytest.mark.parametrize("paging", [[], ["--all"]])
def test_api_error_writes_nothing_and_keeps_existing_file(fmt: str, paging: list[str], tmp_path: Path) -> None:
    body = "013,取得期間開始日は2015-12-01以降を指定してください。\n".encode()
    args = ["diff", "--from", "2015-11-30", "--to", "2015-12-01", "-f", fmt, *paging]
    api = FakeApi().respond(400, body).respond(400, body)

    code, out, err = invoke(args, api)
    assert code == EXIT_ERROR
    assert out == ""
    assert "コード 013" in err

    path = tmp_path / "out"
    path.write_text("前回の結果", encoding="utf-8")
    code, _, _ = invoke([*args, "-o", str(path)], api)
    assert code == EXIT_ERROR
    assert path.read_text(encoding="utf-8") == "前回の結果"


def test_api_error_returns_exit_code_1_without_app_id() -> None:
    api = FakeApi().respond(404, b"")
    code, _, err = invoke(["num", "7000012050002"], api, app_id="SECRETAPPID99")

    assert code == EXIT_ERROR
    assert "HTTP 404" in err
    assert "SECRETAPPID99" not in err


def test_output_file_with_bom(tmp_path: Path) -> None:
    path = tmp_path / "out.csv"
    code, out, _ = invoke(["convert", str(DATA / "empty.xml"), "-f", "csv", "-o", str(path), "--bom"], app_id=None)

    assert code == EXIT_OK
    assert out == ""
    data = path.read_bytes()
    assert data[:3] == b"\xef\xbb\xbf"
    assert data.endswith(b"\r\n")
    assert b"\r\r\n" not in data


def test_file_reads_bulk_csv_without_app_id() -> None:
    code, out, err = invoke(["file", str(DATA / "bulk/saitama_all_utf8_head.csv")], app_id=None)

    assert code == EXIT_OK
    assert err == ""
    assert len(corporate_numbers(out)) == 7


def test_file_filters_by_kind_address_and_name() -> None:
    csv = str(DATA / "bulk/saitama_all_utf8_head.csv")

    assert corporate_numbers(invoke(["file", csv, "--kind", "02"], app_id=None)[1]) == [
        "1000020110001",
        "1000020112071",
    ]
    assert corporate_numbers(invoke(["file", csv, "--address", "11207"], app_id=None)[1]) == [
        "1000013050031",
        "1000020112071",
    ]
    assert corporate_numbers(invoke(["file", csv, "--name", "裁判所", "--kind", "01"], app_id=None)[1]) == [
        "1000013050023",
        "1000013050031",
    ]
    assert corporate_numbers(invoke(["file", csv, "--address", "13"], app_id=None)[1]) == []


def test_file_warns_when_reading_shift_jis() -> None:
    code, out, err = invoke(["file", str(DATA / "bulk/saitama_all_sjis_head.csv"), "-f", "csv"], app_id=None)

    assert code == EXIT_OK
    assert "Shift_JIS" in err
    assert "有限会社泰山工業" in out


def test_file_reads_multiple_files_in_order() -> None:
    xml = str(DATA / "bulk/saitama_all_xml_head.xml")
    csv = str(DATA / "bulk/saitama_all_utf8_head.csv")
    code, out, _ = invoke(["file", xml, csv], app_id=None)

    assert code == EXIT_OK
    assert len(corporate_numbers(out)) == 9


def test_file_latest_only_drops_history_rows_of_diff_file() -> None:
    csv = str(DATA / "bulk/diff_utf8_excerpt.csv")

    _, out_all, _ = invoke(["file", csv], app_id=None)
    assert len(corporate_numbers(out_all)) == 8

    code, out, _ = invoke(["file", csv, "--latest-only"], app_id=None)
    assert code == EXIT_OK
    numbers = corporate_numbers(out)
    assert len(numbers) == 4
    assert len(set(numbers)) == len(numbers)
    assert "2130001071100" in numbers
    assert '"sequenceNumber": 384' in out


@pytest.mark.parametrize(("option", "value"), [("--address", "123"), ("--kind", "05"), ("--encoding", "euc")])
def test_file_rejects_bad_options(option: str, value: str) -> None:
    code, _, _ = invoke(["file", str(DATA / "bulk/saitama_all_utf8_head.csv"), option, value], app_id=None)
    assert code == EXIT_USAGE


def test_file_missing_file_is_usage_error() -> None:
    code, _, err = invoke(["file", "no-such-file.zip"], app_id=None)
    assert code == EXIT_USAGE
    assert "no-such-file.zip" in err
