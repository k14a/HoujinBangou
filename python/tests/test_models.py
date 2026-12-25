from datetime import date

from houjin_bangou import Corporation
from houjin_bangou.models import FIELD_NAMES


def test_field_names_match_xml_elements_in_order() -> None:
    names = [x for x, _ in FIELD_NAMES]
    assert len(names) == 30
    assert names[:6] == ["sequenceNumber", "corporateNumber", "process", "correct", "updateDate", "changeDate"]
    assert names[-3:] == ["enAddressOutside", "furigana", "hihyoji"]
    assert "addressOutsideImageId" in names
    assert "successorCorporateNumber" in names


def test_to_dict_uses_camel_case_and_iso_dates() -> None:
    c = Corporation(sequence_number=1, corporate_number="1000012160013", update_date=date(2018, 4, 2), latest=True)
    d = c.to_dict()
    assert d["corporateNumber"] == "1000012160013"
    assert d["updateDate"] == "2018-04-02"
    assert d["changeDate"] is None
    assert d["latest"] is True
