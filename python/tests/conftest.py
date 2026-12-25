from pathlib import Path

import pytest

DATA = Path(__file__).parent / "data"


@pytest.fixture
def data() -> Path:
    """C# 版の TestData を写したディレクトリ。"""
    return DATA
