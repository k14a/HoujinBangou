"""法人番号の一覧ファイル（--list）からの一括取得（C# 版 NumberListCliTests の移植）。"""

import json
from pathlib import Path

import pytest

from houjin_bangou.cli import EXIT_ERROR, EXIT_OK, EXIT_USAGE, MAX_NUMBERS
from houjin_bangou.corporate_number import compute_check_digit
from tests.helpers import DATA, FakeApi
from tests.test_cli import corporate_numbers, invoke

BULK_CSV = str(DATA / "bulk" / "saitama_all_utf8_head.csv")


def write(tmp_path: Path, name: str, text: str, encoding: str = "utf-8") -> str:
    path = tmp_path / name
    path.write_bytes(text.encode(encoding))
    return str(path)


def make_number(i: int) -> str:
    """チェックデジットの合う法人番号を作る。"""
    base = f"{i:012d}"
    return f"{compute_check_digit(base)}{base}"


@pytest.mark.parametrize(
    ("name", "text"),
    [
        ("a.csv", '取引先,法人番号\r\n"架空, 商事",7000012050002\r\nサンプル,1180301018771\r\n'),
        ("a.csv", "7000012050002\n1180301018771\n"),
        ("a.csv", "corporateNumber\n7000012050002\n\n 1180301018771 \n"),
        ("a.tsv", "取引先\t法人番号\n架空, 商事\t7000012050002\nサンプル\t1180301018771\n"),
        ("a.json", '["7000012050002", 1180301018771]'),
        ("a.json", '[{"name": "架空", "corporateNumber": "7000012050002"}, {"corporateNumber": 1180301018771}]'),
    ],
)
def test_num_reads_list(tmp_path: Path, name: str, text: str) -> None:
    api = FakeApi().respond_xml("num_two.xml")
    code, out, err = invoke(["num", "--list", write(tmp_path, name, text)], api)

    assert (code, err) == (EXIT_OK, "")
    assert len(api.requests) == 1
    assert api.query()["number"] == "7000012050002,1180301018771"
    assert corporate_numbers(out) == ["7000012050002", "1180301018771"]


def test_output_follows_list_order_not_response_order(tmp_path: Path) -> None:
    api = FakeApi().respond_xml("num_two.xml")
    _, out, _ = invoke(["num", "--list", write(tmp_path, "a.csv", "1180301018771\n7000012050002\n")], api)
    assert corporate_numbers(out) == ["1180301018771", "7000012050002"]


@pytest.mark.parametrize("encoding", ["utf-8", "utf-8-sig", "utf-16", "cp932"])
def test_list_encoding_is_detected(tmp_path: Path, encoding: str) -> None:
    text = "名称\t番号\n架空商事\t7000012050002\nサンプル\t1180301018771\n"
    path = write(tmp_path, "a.tsv", text, encoding)
    code, _, err = invoke(["num", "--list", path, "--column", "番号"], FakeApi().respond_xml("num_two.xml"))
    assert (code, err) == (EXIT_OK, "")


def test_bad_values_duplicates_and_missing_numbers_are_reported(tmp_path: Path) -> None:
    missing = make_number(1)
    path = write(
        tmp_path,
        "a.csv",
        f'名称,法人番号\na,7000012050002\nb,7.00001E+12\n"c\nc",8000012050002\nd,\ne,7000012050002\nf,{missing}\ng\n',
    )
    api = FakeApi().respond_xml("api/num.xml")
    code, out, err = invoke(["num", "--list", path], api)

    assert code == EXIT_OK
    assert corporate_numbers(out) == ["7000012050002"]
    assert api.query()["number"] == f"7000012050002,{missing}"
    assert err == (
        "注意: 法人番号として正しくない値が 2 件ありました（取得しません）。\n"
        "  3 行目: 7.00001E+12（13 桁の半角数字ではありません）\n"
        "  4 行目: 8000012050002（チェックデジットが一致しません）\n"
        "注意: 法人番号が空欄の行が 2 件ありました。\n"
        "注意: 重複した法人番号が 1 件ありました（1 回だけ取得します）。\n"
        "注意: 見つからない法人番号が 1 件ありました。\n"
        f"  8 行目: {missing}\n"
    )


def test_json_values_that_are_not_numbers_are_reported(tmp_path: Path) -> None:
    path = write(tmp_path, "a.json", '[{"id": "7000012050002"}, {"id": null}, {"x": 1}, {"id": [1]}, true]')
    code, _, err = invoke(["num", "--list", path, "--column", "id"], FakeApi().respond_xml("api/num.xml"))

    assert code == EXIT_OK
    assert "空欄の行が 2 件" in err
    assert "4 件目: 文字列でも数値でもありません" in err
    assert "5 件目: 文字列でも数値でもありません" in err


def test_over_limit_suggests_bulk_file_without_calling_api(tmp_path: Path) -> None:
    path = write(tmp_path, "a.csv", "\n".join(make_number(i) for i in range(1, MAX_NUMBERS + 2)))
    api = FakeApi()
    code, out, err = invoke(["num", "--list", path], api)

    assert (code, out, api.requests) == (EXIT_USAGE, "", [])
    for text in ("1,001 件", "1,000 件まで", "zip", "houjin file"):
        assert text in err
    assert "変更履歴" not in err

    _, _, err = invoke(["num", "--list", path, "--history"], api)
    assert "変更履歴" in err


def test_limit_is_inclusive_and_counts_unique_numbers(tmp_path: Path) -> None:
    numbers = [make_number(i) for i in range(1, MAX_NUMBERS + 1)]
    api = FakeApi()
    for _ in range(MAX_NUMBERS // 10):
        api.respond_xml("empty.xml")
    path = write(tmp_path, "a.csv", "\n".join([*numbers, numbers[0]]))
    code, _, err = invoke(["num", "--list", path, "--interval", "0"], api)

    assert code == EXIT_OK
    assert len(api.requests) == MAX_NUMBERS // 10
    assert "見つからない法人番号が 1000 件" in err


def test_error_in_later_request_keeps_existing_output_file(tmp_path: Path) -> None:
    output = write(tmp_path, "out.csv", "前回の結果")
    path = write(tmp_path, "a.csv", "\n".join(make_number(i) for i in range(1, 12)))
    api = FakeApi().respond_xml("num_two.xml").respond(403, b"")
    code, _, _ = invoke(["num", "--list", path, "--interval", "0", "-f", "csv", "-o", output], api)

    assert code == EXIT_ERROR
    assert Path(output).read_text(encoding="utf-8") == "前回の結果"


def test_file_extracts_listed_numbers_without_app_id(tmp_path: Path) -> None:
    missing = make_number(1)
    path = write(tmp_path, "a.csv", f"1000020112071\n{missing}\n1000013050031\n")
    code, out, err = invoke(["file", BULK_CSV, "--list", path], app_id=None)

    assert code == EXIT_OK
    assert corporate_numbers(out) == ["1000013050031", "1000020112071"]  # 一括ファイルの順
    assert err == f"注意: 見つからない法人番号が 1 件ありました。\n  2 行目: {missing}\n"


def test_file_has_no_limit_and_filtered_rows_are_not_missing(tmp_path: Path) -> None:
    many = [make_number(i) for i in range(1, MAX_NUMBERS + 2)]
    path = write(tmp_path, "a.csv", "\n".join([*many, "1000020112071", "1000013050031"]))
    code, out, err = invoke(["file", BULK_CSV, "--list", path, "--kind", "02"], app_id=None)

    assert code == EXIT_OK
    assert corporate_numbers(out) == ["1000020112071"]
    assert "見つからない法人番号が 1001 件" in err


@pytest.mark.parametrize("fmt", ["csv", "tsv", "json"])
def test_output_of_houjin_can_be_used_as_list(tmp_path: Path, fmt: str) -> None:
    path = str(tmp_path / f"list.{fmt}")
    code, _, _ = invoke(["file", BULK_CSV, "--kind", "02", "-f", fmt, "-o", path, "--bom"], app_id=None)
    assert code == EXIT_OK

    _, out, err = invoke(["file", BULK_CSV, "--list", path], app_id=None)
    assert corporate_numbers(out) == ["1000020110001", "1000020112071"]
    assert err == ""


def test_tsv_output_quotes_only_when_needed() -> None:
    code, out, _ = invoke(["convert", str(DATA / "num_two.xml"), "-f", "tsv"], app_id=None)

    assert code == EXIT_OK
    lines = [x for x in out.split("\r\n") if x]
    assert lines[0].startswith("sequenceNumber\tcorporateNumber\tprocess\t")
    assert "\t１－１, ２\t" in lines[2]
    assert '"""合併""により解散"' in lines[2]
    assert all(len(x.split("\t")) == 30 for x in lines)


@pytest.mark.parametrize(
    ("name", "text", "column", "expected", "message"),
    [
        ("a.csv", "名称,番号\na,7000012050002\n", None, EXIT_USAGE, "--column で列名を指定"),
        ("a.csv", "名称,番号\na,7000012050002\n", "法人", EXIT_USAGE, "列「法人」がありません"),
        ("a.json", json.dumps([{"no": "7000012050002"}]), None, EXIT_USAGE, "ある列: no"),
        ("a.json", "[", None, EXIT_ERROR, "JSON として読めません"),
        ("a.json", "{}", None, EXIT_ERROR, "配列"),
        ("a.csv", "", None, EXIT_USAGE, "取得できる法人番号がありません"),
        ("a.txt", "7000012050002", None, EXIT_USAGE, ".csv / .tsv / .json"),
    ],
)
def test_unreadable_list_is_an_error(
    tmp_path: Path, name: str, text: str, column: str | None, expected: int, message: str
) -> None:
    args = ["num", "--list", write(tmp_path, name, text)]
    code, out, err = invoke(args if column is None else [*args, "--column", column], FakeApi())
    assert (code, out) == (expected, "")
    assert message in err


def test_conflicting_options_are_usage_errors(tmp_path: Path) -> None:
    path = write(tmp_path, "a.csv", "7000012050002\n")
    for args in (
        ["num", "7000012050002", "--list", path],
        ["num", "7000012050002", "--column", "x"],
        ["num", "--list", path, "-o", path],
        ["num", "--list", path + ".none.csv"],
        ["name", "a", "--list", path],
    ):
        assert invoke(args, FakeApi())[0] == EXIT_USAGE
    assert Path(path).read_text() == "7000012050002\n"


@pytest.mark.parametrize(("name", "bom"), [("a.csv", True), ("a.TSV", True), ("a.json", False)])
def test_template_can_be_used_as_list_without_column(tmp_path: Path, name: str, bom: bool) -> None:
    path = str(tmp_path / name)
    code, out, err = invoke(["template", path], app_id=None)

    assert (code, err) == (EXIT_OK, "")
    assert path in out
    assert ("Excel" in out) == bom
    assert Path(path).read_bytes().startswith(b"\xef\xbb\xbf") == bom

    code, out, err = invoke(["num", "--list", path], FakeApi().respond_xml("api/num.xml"))
    assert (code, err) == (EXIT_OK, "")
    assert corporate_numbers(out) == ["7000012050002"]


def test_template_does_not_overwrite_without_force(tmp_path: Path) -> None:
    path = write(tmp_path, "a.csv", "記入済み")
    code, _, err = invoke(["template", path])
    assert code == EXIT_USAGE
    assert "--force" in err
    assert Path(path).read_text(encoding="utf-8") == "記入済み"

    assert invoke(["template", path, "--force"])[0] == EXIT_OK
    assert Path(path).read_bytes().decode("utf-8-sig").startswith("法人番号,取引先名\r\n")


def test_template_usage_errors(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.chdir(tmp_path)
    for args in (["template"], ["template", "a.csv", "b.csv"], ["template", "a.xlsx"], ["template", "a.csv", "--x"]):
        assert invoke(args)[0] == EXIT_USAGE
    assert list(tmp_path.iterdir()) == []
