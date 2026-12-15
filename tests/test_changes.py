from pathlib import Path

import pytest

from houjin_bangou import Corporation, HoujinBangouFormatError, group_changes, read_file


def row(seq: int, number: str, latest: bool) -> Corporation:
    return Corporation(sequence_number=seq, corporate_number=number, latest=latest)


def test_groups_diff_rows_by_corporation(data: Path) -> None:
    rows = list(read_file(data / "bulk/diff_utf8_excerpt.csv"))

    changes = list(group_changes(rows))

    assert len(changes) == 4
    assert [c.corporate_number for c in changes] == list(dict.fromkeys(r.corporate_number for r in rows))

    corrected = next(c for c in changes if c.corporate_number == "2130001071100")
    assert corrected.latest.sequence_number == 384
    assert corrected.latest.prefecture_name == "京都府"
    assert [c.sequence_number for c in corrected.history] == [380, 381, 382, 383]
    assert [c.sequence_number for c in corrected.rows] == [380, 381, 382, 383, 384]

    single = changes[0]
    assert single.history == ()
    assert single.rows == (single.latest,)


def test_empty_input_gives_nothing() -> None:
    assert list(group_changes([])) == []


def test_rows_of_same_corporation_apart_is_an_error() -> None:
    rows = [row(1, "1000000000001", True), row(2, "1000000000002", True), row(3, "1000000000001", True)]
    with pytest.raises(HoujinBangouFormatError, match="1000000000001.*3"):
        list(group_changes(rows))


@pytest.mark.parametrize(("first", "second"), [(False, False), (True, True)])
def test_corporation_without_exactly_one_latest_row_is_an_error(first: bool, second: bool) -> None:
    rows = [row(1, "1000000000001", first), row(2, "1000000000001", second)]
    with pytest.raises(HoujinBangouFormatError, match="latest"):
        list(group_changes(rows))
