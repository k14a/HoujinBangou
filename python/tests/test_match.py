"""会社名の一覧から法人番号を探す houjin match（C# 版 MatchCliTests の移植）。testdata/match/ の法人はすべて架空。"""

import json
from pathlib import Path
from typing import Any

import pytest

from houjin_bangou.address_index import normalize_street
from houjin_bangou.cli import EXIT_OK, EXIT_USAGE
from tests.helpers import DATA
from tests.test_cli import invoke

ALL_FILE = str(DATA / "match" / "00_zenkoku_all_20261130.csv")
DIFF_FILE = str(DATA / "match" / "diff_20261201.csv")


def write(tmp_path: Path, name: str, text: str) -> str:
    path = tmp_path / name
    path.write_text(text, encoding="utf-8", newline="")
    return str(path)


def match_one(tmp_path: Path, name: str, address: str) -> Any:
    path = write(tmp_path, "one.json", json.dumps([{"name": name, "address": address}]))
    code, out, _ = invoke(["match", ALL_FILE, "--list", path])
    assert code == EXIT_OK
    return json.loads(out)[0]


def test_shared_cases() -> None:
    # 差分を先に指定しても、日付の順に読む
    code, out, err = invoke(["match", DIFF_FILE, ALL_FILE, "--list", str(DATA / "match" / "list.csv"), "-f", "csv"])
    assert code == EXIT_OK
    assert out == (DATA / "match" / "expected.csv").read_bytes().decode()
    assert "会社名が空欄の行が 1 件" in err
    assert "21 件のうち、決定 10 件、要確認 9 件、該当なし 2 件" in err


@pytest.mark.parametrize(
    ("address", "expected"),
    [
        ("東京都千代田区架空町1-2-3", "8999900000001"),
        ("東京都千代田区架空町１丁目２番３号", "8999900000001"),
        ("東京都千代田区架空町一丁目2－3 別のビル2F", "8999900000001"),
        ("1000000 千代田区 架空町 1ー2ー4", "7999900000002"),
        ("大阪府北区架空西1-1-1", "6999900000003"),
    ],
)
def test_address_notations(tmp_path: Path, address: str, expected: str) -> None:
    result = match_one(tmp_path, "株式会社架空商事", address)
    assert result["result"] == "決定"
    assert result["candidates"][0]["corporateNumber"] == expected


@pytest.mark.parametrize(
    ("value", "expected"),
    [
        ("二十三丁目4番地の5", "23-4-5"),
        ("大字見本十丁目6", "見本10-6"),
        ("例町20番1号2階", "例町20-1"),
        ("例町3番65号1008号室", "例町3-65"),
        ("例町", "例町"),
        (None, ""),
    ],
)
def test_street_is_normalized(value: str | None, expected: str) -> None:
    assert normalize_street(value) == expected


def test_candidates_are_limited(tmp_path: Path) -> None:
    path = write(tmp_path, "a.csv", "株式会社架空商事\n")
    _, out, _ = invoke(["match", ALL_FILE, "--list", path, "--max-candidates", "2"])
    item = json.loads(out)[0]
    assert (item["row"], item["candidateCount"], len(item["candidates"])) == (1, 3, 2)


@pytest.mark.parametrize(
    ("name", "text"),
    [
        ("a.csv", "取引先,場所\n架空商事(有),千代田区\n"),
        ("a.tsv", "取引先\t場所\n架空商事(有)\t千代田区\n"),
        ("a.json", '[{"取引先": "架空商事(有)", "場所": "千代田区"}]'),
    ],
)
def test_columns_can_be_specified(tmp_path: Path, name: str, text: str) -> None:
    columns = ["--name-column", "取引先", "--address-column", "場所"]
    code, out, _ = invoke(["match", ALL_FILE, "--list", write(tmp_path, name, text), *columns, "-f", "tsv"])
    assert code == EXIT_OK
    assert "\t決定\t\t1\t5999900000004\t" in out


@pytest.mark.parametrize(
    ("text", "options", "expected"),
    [
        ("a,b\nx,y\n", [], "会社名の列が分かりません。--name-column で列名を指定してください"),
        ("会社名,b\nx,y\n", ["--name-column=c"], "列「c」がありません"),
        ("会社名,b\nx,y\n", ["--address-column=c"], "列「c」がありません"),
        ("会社名,住所\n,y\n", [], "探す会社名がありません"),
    ],
)
def test_list_errors(tmp_path: Path, text: str, options: list[str], expected: str) -> None:
    code, out, err = invoke(["match", ALL_FILE, "--list", write(tmp_path, "a.csv", text), *options])
    assert (code, out) == (EXIT_USAGE, "")
    assert expected in err


def test_list_is_required() -> None:
    code, _, err = invoke(["match", ALL_FILE])
    assert code == EXIT_USAGE
    assert "--list" in err


@pytest.mark.parametrize("ext", ["csv", "tsv", "json"])
def test_template_can_be_read(tmp_path: Path, ext: str) -> None:
    path = str(tmp_path / f"names.{ext}")
    assert invoke(["template", path, "--names"])[0] == EXIT_OK
    code, out, _ = invoke(["match", ALL_FILE, "--list", path])
    assert code == EXIT_OK
    item = json.loads(out)[0]
    assert (item["inputName"], item["inputAddress"]) == ("国税庁", "東京都千代田区霞が関3-1-1")
