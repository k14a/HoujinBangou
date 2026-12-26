"""入力ファイルの形式の確認（C# 版の CorporationFileTests・NumberListCliTests の該当部分の移植）。"""

import io
import zipfile
from pathlib import Path

import pytest

from houjin_bangou import (
    BulkFileErrorReason,
    BulkFileFormatError,
    CsvEncoding,
    check_file_format,
    read_csv,
    read_file,
    verify_file_signatures,
)
from houjin_bangou.cli import EXIT_ERROR, EXIT_USAGE, run


def invoke(*args: str) -> tuple[int, str]:
    err = io.StringIO()
    return run(args, io.StringIO(), err, getenv=lambda _: None), err.getvalue()


@pytest.fixture
def bulk_csv(data: Path) -> Path:
    return data / "bulk/saitama_all_utf8_head.csv"


@pytest.mark.parametrize(
    ("name", "text", "message"),
    [
        ("a.csv", "法人番号,取引先名\n7000012050002,架空商事\n", "法人番号の一覧ファイル"),
        ("a.csv", "7000012050002\n", "法人番号の一覧ファイル"),
        ("a.csv", "sequenceNumber,corporateNumber\n1,7000012050002\n", "houjin が出力した CSV"),
        ("a.csv", "日付,金額\n2026-12-01,100\n", "1 行目の列数が 2"),
        ("a.csv", "<corporations/>", "XML ファイル"),
        ("a.csv", "PK\x03\x04....", "zip ファイル"),
        ("a.csv", "PK\x03\x04....[Content_Types].xml", "Office"),
        ("a.csv", "%PDF-1.7\n", "PDF"),
        ("a.xml", "<!DOCTYPE html><html></html>", "HTML"),
        ("a.xml", "<rss/>", "ルート要素が corporations ではありません"),
        ("a.xml", "日付,金額\n", "XML ではありません"),
        ("a.xml", "<corporations><corporation><name>架空</name></corporation></corporations>", "corporateNumber"),
        ("a.zip", "<html>404</html>", "HTML"),
    ],
)
def test_other_kinds_of_files_are_reported(tmp_path: Path, name: str, text: str, message: str) -> None:
    path = tmp_path / name
    path.write_text(text, encoding="utf-8")
    with pytest.raises(BulkFileFormatError) as e:
        check_file_format(path)
    assert e.value.reason is BulkFileErrorReason.NOT_BULK_FILE
    assert message in str(e.value)
    assert name in str(e.value)


@pytest.mark.parametrize("name", ["a.csv", "a.xml", "a.zip"])
def test_empty_file_is_an_error(tmp_path: Path, name: str) -> None:
    (tmp_path / name).touch()
    with pytest.raises(BulkFileFormatError, match="空のファイル") as e:
        check_file_format(tmp_path / name)
    assert e.value.reason is BulkFileErrorReason.CORRUPTED


def test_broken_files_are_reported_as_corrupted(data: Path, tmp_path: Path, bulk_csv: Path) -> None:
    csv = bulk_csv.read_bytes()
    archive = (data / "bulk/signed/diff_20261208.zip").read_bytes()
    damaged = bytearray(archive)
    damaged[len(archive) // 2] ^= 0xFF
    files = {
        "row.csv": csv[:-60],
        "quote.csv": csv[: csv.rindex(b'"')],
        "cut.xml": (data / "bulk/saitama_all_xml_head.xml").read_bytes()[:-200],
        "cut.zip": archive[: len(archive) // 2],
        "damaged.zip": bytes(damaged),
    }
    for name, content in files.items():
        (tmp_path / name).write_bytes(content)
        with pytest.raises(BulkFileFormatError) as e:
            list(read_file(tmp_path / name))
        assert e.value.reason is BulkFileErrorReason.CORRUPTED, name


def test_invalid_bytes_are_an_error(bulk_csv: Path) -> None:
    bad = bytearray(bulk_csv.read_bytes() * 2)
    bad[bad.rindex("有限会社".encode())] = 0xFF
    with pytest.raises(BulkFileFormatError, match="UTF-8 として読めない文字"):
        list(read_csv(io.BytesIO(bad), CsvEncoding.UTF8))


def test_utf8_csv_with_bom_is_read(bulk_csv: Path) -> None:
    assert len(list(read_csv(io.BytesIO(b"\xef\xbb\xbf" + bulk_csv.read_bytes())))) == 7


def test_zip_made_by_macos_is_read(tmp_path: Path, bulk_csv: Path) -> None:
    path = tmp_path / "mac.zip"
    with zipfile.ZipFile(path, "w") as zf:
        zf.writestr("__MACOSX/._a.csv", b"\0\5\x16\7")
        zf.write(bulk_csv, "a.csv")
    assert len(list(read_file(path))) == 7
    assert [s.name for s in verify_file_signatures(path)] == ["a.csv"]


def test_zip_containing_zip_is_an_error(data: Path, tmp_path: Path) -> None:
    path = tmp_path / "outer.zip"
    with zipfile.ZipFile(path, "w") as zf:
        zf.write(data / "bulk/signed/diff_20261208.zip", "diff_20261208.zip")
    with pytest.raises(BulkFileFormatError, match="展開して"):
        check_file_format(path)


def test_bulk_file_given_as_list_is_an_error(bulk_csv: Path) -> None:
    code, err = invoke("file", str(bulk_csv), "--list", str(bulk_csv))
    assert code == EXIT_USAGE
    assert "--list に指定したのは国税庁の一括ファイルです" in err


def test_wrong_file_stops_before_output_and_shows_how_to_specify(tmp_path: Path, bulk_csv: Path) -> None:
    numbers = tmp_path / "list.csv"
    numbers.write_text("法人番号\n7000012050002\n", encoding="utf-8")
    output = tmp_path / "out.csv"
    output.write_text("前回の結果", encoding="utf-8")
    code, err = invoke("file", str(bulk_csv), str(numbers), "-f", "csv", "-o", str(output))  # 2 つめが違うファイル
    assert code == EXIT_ERROR
    assert "list.csv は国税庁の一括ファイルではありません" in err
    assert "--list <一覧ファイル>" in err
    assert "途中まで" not in err
    assert output.read_text(encoding="utf-8") == "前回の結果"


def test_truncated_file_tells_that_output_is_incomplete(tmp_path: Path, bulk_csv: Path) -> None:
    path = tmp_path / "cut.csv"
    path.write_bytes(bulk_csv.read_bytes()[:-60])
    code, err = invoke("file", str(path), "-f", "csv")
    assert code == EXIT_ERROR
    assert "ダウンロードし直して" in err
    assert "出力は途中まで" in err


def test_convert_explains_files_that_are_not_responses(tmp_path: Path) -> None:
    path = tmp_path / "a.xml"
    path.write_text("<!DOCTYPE html><html></html>", encoding="utf-8")
    code, err = invoke("convert", str(path))
    assert code == EXIT_ERROR
    assert "HTML" in err
    assert "houjin file で読みます" in err
