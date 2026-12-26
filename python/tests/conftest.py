from pathlib import Path

import pytest

from houjin_bangou import signature

DATA = Path(__file__).parents[2] / "testdata"


@pytest.fixture
def data() -> Path:
    """C# 版と共有するテストデータのディレクトリ。"""
    return DATA


@pytest.fixture
def use_test_key(monkeypatch: pytest.MonkeyPatch) -> None:
    """testdata/bulk/signed/ を正しい署名とみなすように、国税庁の鍵の代わりにテスト専用の鍵を使う。"""
    key = signature._parse_public_key((DATA / "bulk/signed/test_key.asc").read_text(encoding="ascii"))
    monkeypatch.setattr(signature, "_public_key", lambda: key)
