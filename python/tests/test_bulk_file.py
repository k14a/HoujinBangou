import io
import zipfile
from datetime import date
from pathlib import Path

import pytest

from houjin_bangou import Corporation, CsvEncoding, HoujinBangouFormatError, read_csv, read_file
from houjin_bangou.bulk_file import CSV_COLUMN_COUNT, looks_like_utf8


def make_zip(path: Path, *entries: tuple[str, Path]) -> Path:
    with zipfile.ZipFile(path, "w") as zf:
        for entry, source in entries:
            zf.write(source, entry)
        # 一括ファイルには PGP 署名が同梱される
        zf.writestr(entries[0][0] + ".asc", "-----BEGIN PGP SIGNATURE-----\n...\n-----END PGP SIGNATURE-----\n")
    return path


def test_reads_utf8_csv_with_all_30_columns(data: Path) -> None:
    items = list(read_file(data / "bulk/saitama_all_utf8_head.csv"))

    assert len(items) == 7
    first = items[0]
    assert first.sequence_number == 1
    assert first.corporate_number == "1000012160013"
    assert first.process == "01"
    assert first.correct
    assert first.update_date == date(2018, 4, 2)
    assert first.name == "さいたま第一検察審査会"
    assert first.name_image_id is None
    assert first.kind == "101"
    assert first.prefecture_code == "11"
    assert first.city_code == "107"
    assert first.post_code == "3300063"
    assert first.close_date is None
    assert first.assignment_date == date(2015, 10, 5)
    assert first.latest
    assert first.en_city_name == "3-16-45, Takasago, Urawa ku, Saitama shi"  # カンマを含む項目
    assert first.furigana == "サイタマダイイチケンサツシンサカイ"
    assert not first.hihyoji

    assert items[-1].name == "有限会社𣳾山工業"  # JIS 第一・第二水準外の文字
    assert items[-1].name_image_id == "00018158"
    assert "シティハイム谷沖Ⅱ" in (items[-2].street_number or "")


def test_detects_shift_jis_csv_and_reports_it(data: Path) -> None:
    resolved: list[tuple[str, bool]] = []
    items = list(
        read_file(data / "bulk/saitama_all_sjis_head.csv", on_csv_encoding=lambda f, s: resolved.append((f, s)))
    )

    assert resolved == [("saitama_all_sjis_head.csv", True)]
    assert items[0].name == "さいたま第一検察審査会"
    assert items[0].furigana == "サイタマダイイチケンサツシンサカイ"  # CRLF の CR が残らない
    assert not items[0].hihyoji
    assert items[-1].name == "有限会社泰山工業"


def test_detects_utf8_csv(data: Path) -> None:
    resolved: list[bool] = []
    list(read_file(data / "bulk/saitama_all_utf8_head.csv", on_csv_encoding=lambda _, s: resolved.append(s)))
    assert resolved == [False]


@pytest.mark.parametrize("offset", range(4))
def test_utf8_detection_survives_multibyte_char_cut_at_boundary(data: Path, offset: int) -> None:
    # 判定に使う先頭 64KB の境界で 4 バイト文字が切れても UTF-8 と判定する
    line = (data / "bulk/saitama_all_utf8_head.csv").read_text(encoding="utf-8").splitlines()[-1]
    body = b""
    while len(body) < 200_000:
        body += (line + "\n").encode()
    items = list(read_csv(io.BytesIO(b"\n" * offset + body)))
    assert items
    assert all(c.name == "有限会社𣳾山工業" for c in items)


def test_looks_like_utf8(data: Path) -> None:
    assert not looks_like_utf8((data / "bulk/saitama_all_sjis_head.csv").read_bytes(), end_of_stream=True)
    kabu = "株式会社".encode()
    assert looks_like_utf8(kabu, end_of_stream=True)
    assert looks_like_utf8(kabu[:-1], end_of_stream=False)
    assert not looks_like_utf8(kabu[:-1], end_of_stream=True)


def test_reads_xml_without_header_elements(data: Path) -> None:
    items = list(read_file(data / "bulk/saitama_all_xml_head.xml"))
    assert [c.sequence_number for c in items] == [1, 2]
    assert items[0].name == "さいたま第一検察審査会"
    assert items[0].name_image_id is None
    assert items[0].latest


def test_xml_and_csv_give_same_records(data: Path) -> None:
    csv_items = list(read_file(data / "bulk/saitama_all_utf8_head.csv"))
    xml_items = list(read_file(data / "bulk/saitama_all_xml_head.xml"))
    assert csv_items[:2] == xml_items


def test_reads_api_response_xml_skipping_header_elements(data: Path) -> None:
    items = list(read_file(data / "num_two.xml"))
    assert [c.corporate_number for c in items][:1] == ["7000012050002"]
    assert len(items) == 2


def test_reads_zip_skipping_signature_and_in_entry_name_order(data: Path, tmp_path: Path) -> None:
    # _02 には sequenceNumber を 3〜4 に書き換えた XML を入れ、_02 を先に格納する
    xml01 = data / "bulk/saitama_all_xml_head.xml"
    xml02 = tmp_path / "part2.xml"
    xml02.write_text(
        xml01.read_text(encoding="utf-8")
        .replace("<sequenceNumber>2<", "<sequenceNumber>4<")
        .replace("<sequenceNumber>1<", "<sequenceNumber>3<"),
        encoding="utf-8",
    )
    zip_path = make_zip(
        tmp_path / "11_saitama_all_20261130.zip",
        ("11_saitama_all_20261130_02.xml", xml02),
        ("11_saitama_all_20261130_01.xml", xml01),
    )

    assert [c.sequence_number for c in read_file(zip_path)] == [1, 2, 3, 4]


def test_reads_diff_file_with_history_rows(data: Path) -> None:
    # 差分ファイル diff_20261208 の抜粋。2130001071100 は訂正があったため履歴 5 行がまとめて入る
    csv = list(read_file(data / "bulk/diff_utf8_excerpt.csv"))
    xml = list(read_file(data / "bulk/diff_xml_excerpt.xml"))
    sjis = list(read_file(data / "bulk/diff_sjis_excerpt.csv"))

    assert len(csv) == 8
    assert csv == xml
    assert [c.corporate_number for c in sjis] == [c.corporate_number for c in csv]
    assert all(c.update_date == date(2026, 12, 8) for c in csv)

    history = [c for c in csv if c.corporate_number == "2130001071100"]
    assert [c.sequence_number for c in history] == [380, 381, 382, 383, 384]
    assert [c.latest for c in history] == [False, False, False, False, True]
    change_dates = [c.change_date for c in history]
    assert change_dates == sorted(change_dates)  # type: ignore[type-var]
    assert [c.correct for c in history] == [True, True, True, True, False]


def test_reads_csv_inside_zip(data: Path, tmp_path: Path) -> None:
    zip_path = make_zip(
        tmp_path / "11_saitama_all_20261130.zip",
        ("11_saitama_all_20261130.csv", data / "bulk/saitama_all_sjis_head.csv"),
    )
    items = list(read_file(zip_path))
    assert len(items) == 6
    assert items[-1].name == "有限会社泰山工業"


def test_zip_without_data_files_is_an_error(tmp_path: Path) -> None:
    path = tmp_path / "empty.zip"
    with zipfile.ZipFile(path, "w") as zf:
        zf.writestr("readme.txt", "")
    with pytest.raises(HoujinBangouFormatError):
        list(read_file(path))


def test_wrong_column_count_reports_line_number() -> None:
    with pytest.raises(HoujinBangouFormatError, match="1 行目.*3"):
        list(read_csv(io.BytesIO(b"1,1000012160013,01\n"), CsvEncoding.UTF8))


def test_bad_date_reports_line_and_column() -> None:
    fields = [""] * CSV_COLUMN_COUNT
    fields[0], fields[1], fields[2], fields[4] = "1", "1234567890123", "01", "2018/04/02"
    with pytest.raises(HoujinBangouFormatError, match="2 行目 5 列目"):
        list(read_csv(io.BytesIO(("\n" + ",".join(fields) + "\n").encode())))


def test_csv_quoted_fields_with_escaped_quotes_and_newlines() -> None:
    fields = [""] * CSV_COLUMN_COUNT
    fields[0] = "9"
    fields[1] = "1234567890123"
    fields[2] = "01"
    fields[6] = '"""架空""商事, 株式会社"'
    fields[21] = '"一行目\n二行目"'
    csv = ",".join(fields) + "\r\n"

    (c,) = list(read_csv(io.BytesIO(csv.encode())))

    assert c == Corporation(
        sequence_number=9,
        corporate_number="1234567890123",
        process="01",
        name='"架空"商事, 株式会社',
        change_cause="一行目\n二行目",
    )


def test_unsupported_extension_is_an_error(tmp_path: Path) -> None:
    path = tmp_path / "data.txt"
    path.write_text("")
    with pytest.raises(HoujinBangouFormatError):
        list(read_file(path))
