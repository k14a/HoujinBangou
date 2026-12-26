import os
import re
from dataclasses import replace
from datetime import date
from pathlib import Path

import pytest

from houjin_bangou import (
    BulkFileKind,
    BulkFileName,
    Corporation,
    check_diff_coverage,
    compare_diff_file,
    diff_provided_dates,
    get_holidays,
    is_holiday,
    oldest_available_diff,
    verify_bulk_file,
)

from .helpers import DATA, FakeApi
from .test_cli import invoke

D = date


def write_diff(data: Path, tmp_path: Path, name: str, rows: int = 3) -> Path:
    """差分の抜粋から、先頭の行（一連番号 1〜3）だけの差分ファイルを作る。"""
    lines = (data / "bulk/diff_utf8_excerpt.csv").read_text(encoding="utf-8").splitlines()[:rows]
    path = tmp_path / name
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return path


def parse(path: Path | str) -> BulkFileName:
    name = BulkFileName.parse(path)
    assert name is not None
    return name


def test_holidays_of_2026() -> None:
    holidays = get_holidays(2026)
    assert list(holidays) == [
        D(2026, 1, 1), D(2026, 1, 12), D(2026, 2, 11), D(2026, 2, 23), D(2026, 3, 20), D(2026, 4, 29),
        D(2026, 5, 3), D(2026, 5, 4), D(2026, 5, 5), D(2026, 5, 6), D(2026, 7, 20), D(2026, 8, 11),
        D(2026, 9, 21), D(2026, 9, 22), D(2026, 9, 23), D(2026, 10, 12), D(2026, 11, 3), D(2026, 11, 23),
    ]  # fmt: skip
    assert holidays[D(2026, 5, 6)] == "振替休日"
    assert holidays[D(2026, 9, 22)] == "国民の休日"


@pytest.mark.parametrize(
    ("d", "name"),
    [
        (D(2025, 2, 24), "振替休日"),
        (D(2025, 11, 24), "振替休日"),
        (D(2027, 3, 21), "春分の日"),
        (D(2027, 3, 22), "振替休日"),
        (D(2027, 1, 11), "成人の日"),
        (D(2027, 9, 23), "秋分の日"),
    ],
)
def test_holidays_of_other_years(d: date, name: str) -> None:
    assert get_holidays(d.year)[d] == name


def test_holidays_outside_supported_years_raise() -> None:
    with pytest.raises(ValueError):
        is_holiday(D(2021, 7, 23))
    with pytest.raises(ValueError):
        is_holiday(D(2100, 1, 1))


def test_holidays_match_jpholiday() -> None:
    jpholiday = pytest.importorskip("jpholiday")
    for year in range(2022, 2100):
        assert set(get_holidays(year)) == {d for d, _ in jpholiday.year_holidays(year)}, year


def test_diff_provided_dates_match_the_download_page() -> None:
    # 2026-12-15 に法人番号公表サイトの差分データ一覧に並んでいた日付（11/23 勤労感謝の日・土日は出ない）
    assert list(diff_provided_dates(D(2026, 11, 22), D(2026, 12, 14))) == [
        D(2026, 11, 24), D(2026, 11, 25), D(2026, 11, 26), D(2026, 11, 27), D(2026, 11, 30),
        D(2026, 12, 1), D(2026, 12, 2), D(2026, 12, 3), D(2026, 12, 4), D(2026, 12, 7),
        D(2026, 12, 8), D(2026, 12, 9), D(2026, 12, 10), D(2026, 12, 11), D(2026, 12, 14),
    ]  # fmt: skip


def test_no_diff_from_dec_29_to_jan_3() -> None:
    assert list(diff_provided_dates(D(2026, 12, 27), D(2027, 1, 4))) == [D(2026, 12, 28), D(2027, 1, 4)]


@pytest.mark.parametrize(
    ("path", "kind", "d", "area", "part"),
    [
        ("00_zenkoku_all_20261130.zip", BulkFileKind.ALL, D(2026, 11, 30), "00_zenkoku", None),
        ("/x/11_saitama_all_20261130_02.zip", BulkFileKind.ALL, D(2026, 11, 30), "11_saitama", 2),
        ("00_zenkoku_all_20261130_06.xml", BulkFileKind.ALL, D(2026, 11, 30), "00_zenkoku", 6),
        ("diff_20261208.zip", BulkFileKind.DIFF, D(2026, 12, 8), None, None),
        ("DIFF_20261208.CSV", BulkFileKind.DIFF, D(2026, 12, 8), None, None),
    ],
)
def test_parses_bulk_file_names(path: str, kind: BulkFileKind, d: date, area: str | None, part: int | None) -> None:
    name = parse(path)
    assert (name.kind, name.date, name.area, name.part) == (kind, d, area, part)


@pytest.mark.parametrize("path", ["diff_20261208.zip.asc", "diff_20261332.zip", "saitama.csv"])
def test_other_names_are_not_bulk_files(path: str) -> None:
    assert BulkFileName.parse(path) is None


def test_coverage_reports_missing_expired_unneeded_and_unexpected_dates() -> None:
    have = [D(2026, 11, 27), D(2026, 12, 1), D(2026, 12, 3), D(2026, 12, 5)]
    r = check_diff_coverage(D(2026, 11, 30), have, D(2026, 12, 4), today=D(2027, 2, 3))

    assert not r.is_complete
    assert r.expected_dates == (D(2026, 12, 1), D(2026, 12, 2), D(2026, 12, 3), D(2026, 12, 4))
    assert r.missing_dates == (D(2026, 12, 2), D(2026, 12, 4))
    assert r.expired_dates == (D(2026, 12, 2),)  # 2027-02-03 から数えて 40 個目の提供日は 2026-12-03
    assert r.unneeded_dates == (D(2026, 11, 27),)
    assert r.unexpected_dates == (D(2026, 12, 5),)  # 土曜日


def test_coverage_is_complete_when_all_dates_are_present() -> None:
    r = check_diff_coverage(D(2026, 11, 30), diff_provided_dates(D(2026, 11, 30), D(2026, 12, 14)), D(2026, 12, 14))
    assert r.is_complete
    assert len(r.expected_dates) == 10


def test_verifier_accepts_consistent_diff_file(data: Path, tmp_path: Path) -> None:
    v = verify_bulk_file([parse(write_diff(data, tmp_path, "diff_20261208.csv"))])
    assert v.is_valid
    assert v.row_count == 3


def test_verifier_reports_wrong_update_date_and_sequence_gap(data: Path, tmp_path: Path) -> None:
    wrong_date = verify_bulk_file([parse(write_diff(data, tmp_path, "diff_20261209.csv"))])
    assert wrong_date.problem_count == 3
    assert "2026-12-08" in wrong_date.problems[0]

    path = tmp_path / "diff_20261208.csv"
    path.write_bytes((data / "bulk/diff_utf8_excerpt.csv").read_bytes())
    gap = verify_bulk_file([parse(path)])
    assert gap.problem_count == 1  # 3 の次が 380
    assert "380" in gap.problems[0]


def test_verifier_reads_split_files_as_one_sequence(data: Path, tmp_path: Path) -> None:
    head = (data / "bulk/saitama_all_utf8_head.csv").read_text(encoding="utf-8").splitlines()
    p1 = tmp_path / "11_saitama_all_20261130_01.csv"
    p2 = tmp_path / "11_saitama_all_20261130_02.csv"
    p2.write_text("\n".join(head[3:]) + "\n", encoding="utf-8")  # 一連番号 4〜
    p1.write_text("\n".join(head[:3]) + "\n", encoding="utf-8")

    v = verify_bulk_file([parse(p2), parse(p1)])

    assert [f.path for f in v.files] == [str(p1), str(p2)]
    assert v.problem_count == 2  # 5 の次が 238、238 の次が 842（抜粋のため）


def test_cli_check_reports_complete_set(tmp_path: Path) -> None:
    (tmp_path / "00_zenkoku_all_20261130.zip").write_bytes(b"")
    for d in diff_provided_dates(D(2026, 11, 30), D(2026, 12, 14)):
        (tmp_path / f"diff_{d:%Y%m%d}.zip").write_bytes(b"")
    (tmp_path / "memo.txt").write_bytes(b"")

    code, out, err = invoke(["check", str(tmp_path), "--today", "2026-12-15"], app_id=None)

    assert code == 0
    assert err == ""
    assert "確認した期間: 2026-12-01 〜 2026-12-14（差分の提供日 10 日）" in out
    assert "そろっています" in out


def test_cli_check_reports_missing_dates_with_exit_code_1(data: Path, tmp_path: Path) -> None:
    write_diff(data, tmp_path, "diff_20261201.csv")
    code, out, _ = invoke(
        ["check", str(tmp_path), "--all-date", "2026-11-30", "--until", "2026-12-02", "--today", "2026-12-03"],
        app_id=None,
    )
    assert code == 1
    assert "差分ファイル: 1 日分が足りません: 2026-12-02" in out


def test_cli_check_verify_reads_contents(data: Path, tmp_path: Path) -> None:
    write_diff(data, tmp_path, "diff_20261208.csv")
    write_diff(data, tmp_path, "diff_20261209.csv")
    code, out, _ = invoke(
        [
            "check",
            str(tmp_path),
            "--all-date",
            "2026-12-07",
            "--until",
            "2026-12-09",
            "--today",
            "2026-12-10",
            "--verify",
        ],
        app_id=None,
    )
    assert code == 1
    assert f"  OK  {os.path.join(tmp_path, 'diff_20261208.csv')}（3 行、署名なし）" in out
    assert f"  NG  {os.path.join(tmp_path, 'diff_20261209.csv')}（3 行、問題 3 件）" in out


def test_cli_check_without_all_file_is_usage_error(data: Path, tmp_path: Path) -> None:
    write_diff(data, tmp_path, "diff_20261201.csv")
    code, _, err = invoke(["check", str(tmp_path)], app_id=None)
    assert code == 2
    assert "--all-date" in err


def write_api_diff(path: Path, *numbers: str) -> Path:
    """API の応答（diff_page1.xml・diff_page2.xml の 2 法人）と同じ日付の差分ファイルを作る。"""
    path.parent.mkdir(exist_ok=True)
    path.write_text(
        "".join(
            f'{i},{n},01,0,2026-12-01,,"テスト",,301,,,,,,,,,,,,,,,1,,,,,,0\n' for i, n in enumerate(numbers, start=1)
        ),
        encoding="utf-8",
    )
    return path


def check_api(tmp_path: Path, api: FakeApi, app_id: str | None = "TESTAPPID0001") -> tuple[int, str, str]:
    argv = ["check", str(tmp_path), "--all-date", "2026-11-30", "--until", "2026-12-01", "--today", "2026-12-15"]
    return invoke([*argv, "--api", "--interval", "0"], api, app_id=app_id)


def test_cli_check_api_accepts_file_with_rows_corrected_later(tmp_path: Path) -> None:
    path = write_api_diff(tmp_path / "diff_20261201.csv", "5111101000006", "4111101000007", "7000012050002")
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml")

    code, out, err = check_api(tmp_path, api)

    assert err == ""
    assert code == 0
    assert (
        f"API との突き合わせ:\n  OK  {path}"
        "（ファイル 3 行、API 2 行、ファイルだけにある 1 行はあとから訂正されたとみられます）\n"
    ) in out
    assert [api.query(i)["divide"] for i in range(2)] == ["1", "2"]
    assert all(api.query(i)["to"] == "2026-12-01" for i in range(2))


def test_cli_check_api_reports_rows_missing_from_file_even_if_counts_match(tmp_path: Path) -> None:
    path = write_api_diff(tmp_path / "diff_20261201.csv", "5111101000006", "7000012050002")
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml")

    code, out, _ = check_api(tmp_path, api)

    assert code == 1
    assert f"  NG  {path}（ファイル 2 行、API 2 行、" in out
    assert "      API にある 1 行がファイルにありません:\n" in out
    assert "        法人番号 4111101000007（処理区分 01、変更年月日 なし）\n" in out


def test_cli_check_api_fetches_each_date_once_for_several_files(tmp_path: Path) -> None:
    write_api_diff(tmp_path / "diff_20261201.csv", "5111101000006", "4111101000007")
    write_api_diff(tmp_path / "sub" / "diff_20261201.csv", "5111101000006", "4111101000007")
    api = FakeApi().respond_xml("diff_page1.xml").respond_xml("diff_page2.xml")

    code, out, _ = check_api(tmp_path, api)

    assert code == 0
    assert out.count("  OK  ") == 2
    assert len(api.requests) == 2


def test_cli_check_api_does_not_judge_dates_not_yet_in_the_api(tmp_path: Path) -> None:
    write_api_diff(tmp_path / "diff_20261201.csv", "5111101000006")
    xml = (DATA / "empty.xml").read_text(encoding="utf-8")
    xml = re.sub("<lastUpdateDate>.*?<", "<lastUpdateDate>2026-11-30<", xml)

    code, out, _ = check_api(tmp_path, FakeApi().respond(200, xml.encode()))

    assert code == 1
    assert "（API にはまだ 2026-11-30 の分までしかないため、比べられません）" in out


def test_cli_check_api_needs_app_id(tmp_path: Path) -> None:
    write_api_diff(tmp_path / "diff_20261201.csv", "5111101000006")
    api = FakeApi()
    code, out, _ = check_api(tmp_path, api, app_id=None)
    assert code == 3
    assert out == ""
    assert api.requests == []


def test_comparison_ignores_latest_and_names_but_counts_duplicates() -> None:
    row = Corporation(corporate_number="7000012050002", process="12", update_date=D(2026, 12, 8), latest=True, name="Ⅱ")
    api = replace(row, sequence_number=9, latest=False, name="ＩＩ")

    assert compare_diff_file([row], [api]).is_complete

    twice = compare_diff_file([row], [api, api])
    assert len(twice.missing_from_file) == 1
    assert twice.only_in_file == ()


def test_oldest_available_diff_counts_provided_dates() -> None:
    # 2026-12-26（土）のサイトの一覧は 2026-12-25 から 2026-10-29 までの 40 個だった
    assert oldest_available_diff(D(2026, 12, 26)) == D(2026, 10, 29)
    assert oldest_available_diff(D(2026, 12, 25)) == D(2026, 10, 29)
