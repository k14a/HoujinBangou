from pathlib import Path

import pytest

DATA = Path(__file__).parents[2] / "testdata"


@pytest.fixture
def data() -> Path:
    """C# 版と共有するテストデータのディレクトリ。"""
    return DATA
