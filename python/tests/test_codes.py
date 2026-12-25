import pytest

from houjin_bangou import CLOSE_CAUSE, KIND, PROCESS, CorporationCategory, get_category


@pytest.mark.parametrize(
    ("kind", "expected"),
    [
        ("101", CorporationCategory.NATIONAL_ORGAN),
        ("201", CorporationCategory.LOCAL_GOVERNMENT),
        ("305", CorporationCategory.REGISTERED_CORPORATION),
        ("499", CorporationCategory.OTHER),
    ],
)
def test_get_category(kind: str, expected: CorporationCategory) -> None:
    assert get_category(kind) is expected


@pytest.mark.parametrize("kind", [None, "", "999", "30"])
def test_get_category_unknown(kind: str | None) -> None:
    assert get_category(kind) is None


def test_category_code() -> None:
    assert CorporationCategory.REGISTERED_CORPORATION.code == "03"


def test_tables_are_read_only() -> None:
    assert KIND["301"] == "株式会社"
    assert PROCESS["01"] == "新規"
    assert CLOSE_CAUSE["11"] == "合併による解散等"
    with pytest.raises(TypeError):
        KIND["999"] = "x"  # type: ignore[index]
