import pytest

from houjin_bangou import compute_check_digit, is_valid


@pytest.mark.parametrize(
    "number",
    [
        "7000012050002",
        "1180301018771",
        "5111101000006",  # 機能解説書のリクエスト例
        "4111101000007",
        "1000012160013",  # 一括ファイル（埼玉）の 1 行目
    ],
)
def test_valid_numbers(number: str) -> None:
    assert is_valid(number)


@pytest.mark.parametrize(
    "number",
    [
        None,
        "",
        "700001205000",
        "70000120500021",
        "8000012050002",  # チェックデジット違い
        "700001205000a",
        "７000012050002",  # 全角
    ],
)
def test_invalid_numbers(number: str | None) -> None:
    assert not is_valid(number)


def test_compute_check_digit() -> None:
    assert compute_check_digit("000012050002") == 7


@pytest.mark.parametrize("base", ["00001205000", "0000120500021", "00001205000a", "００００12050002"[:12]])
def test_compute_check_digit_rejects_bad_input(base: str) -> None:
    with pytest.raises(ValueError):
        compute_check_digit(base)
