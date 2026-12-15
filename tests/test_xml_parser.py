from datetime import date
from pathlib import Path

import pytest
from defusedxml import DTDForbidden, EntitiesForbidden

from houjin_bangou import HoujinBangouFormatError, parse_response


def test_parses_header_and_all_fields(data: Path) -> None:
    r = parse_response((data / "num_two.xml").read_bytes())

    assert r.last_update_date == date(2026, 12, 14)
    assert r.count == 2
    assert r.divide_number == 1
    assert r.divide_size == 1
    assert not r.has_next_division
    assert len(r.corporations) == 2

    a = r.corporations[0]
    assert a.sequence_number == 1
    assert a.corporate_number == "7000012050002"
    assert a.process == "01"
    assert not a.correct
    assert a.update_date == date(2018, 4, 2)
    assert a.name == "架空商事株式会社"
    assert a.name_image_id is None
    assert a.kind == "301"
    assert a.prefecture_code == "13"
    assert a.city_code == "101"
    assert a.post_code == "1000000"
    assert a.close_date is None
    assert a.close_cause is None
    assert a.latest
    assert a.en_name == "Kakuu Shoji Co., Ltd."
    assert a.furigana == "カクウショウジ"
    assert not a.hihyoji


def test_parses_closed_corporation_and_escaped_text(data: Path) -> None:
    b = parse_response((data / "num_two.xml").read_text(encoding="utf-8")).corporations[1]

    assert b.name == "合同会社サンプル & パートナーズ"
    assert b.process == "21"
    assert b.correct
    assert b.close_date == date(2024, 6, 1)
    assert b.close_cause == "11"
    assert b.successor_corporate_number == "7000012050002"
    assert not b.latest
    assert b.hihyoji


def test_parses_empty_result(data: Path) -> None:
    r = parse_response((data / "empty.xml").read_bytes())
    assert r.count == 0
    assert r.corporations == ()


def test_parses_from_stream(data: Path) -> None:
    with (data / "diff_page1.xml").open("rb") as f:
        r = parse_response(f)
    assert r.has_next_division
    (only,) = r.corporations
    assert only.name == "分割テスト1"


def test_rejects_unexpected_root() -> None:
    with pytest.raises(HoujinBangouFormatError):
        parse_response("<foo/>")


def test_rejects_dtd() -> None:
    xml = '<?xml version="1.0"?><!DOCTYPE corporations [<!ENTITY x "y">]><corporations/>'
    with pytest.raises((DTDForbidden, EntitiesForbidden)):
        parse_response(xml.encode())


def test_rejects_dtd_without_entities() -> None:
    with pytest.raises(DTDForbidden):
        parse_response('<!DOCTYPE corporations SYSTEM "x.dtd"><corporations/>')


def test_rejects_bad_date() -> None:
    xml = "<corporations><corporation><updateDate>2018/04/02</updateDate></corporation></corporations>"
    with pytest.raises(HoujinBangouFormatError, match="updateDate"):
        parse_response(xml)
