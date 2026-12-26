import io
import zipfile
from datetime import UTC
from pathlib import Path

import pytest

from houjin_bangou import (
    BulkFileName,
    SignatureStatus,
    verify_bulk_file,
    verify_file_signatures,
    verify_signature,
)

from .test_cli import invoke


@pytest.fixture
def signed_zip(data: Path) -> Path:
    """架空の法人を、テスト専用の鍵で署名した差分ファイル（Unicode 版 CSV と .asc）。"""
    return data / "bulk/signed/diff_20261208.zip"


def extract(signed_zip: Path, tmp_path: Path) -> tuple[Path, Path]:
    with zipfile.ZipFile(signed_zip) as z:
        z.extractall(tmp_path)
    return tmp_path / "diff_20261208.csv", tmp_path / "diff_20261208.csv.asc"


@pytest.mark.usefixtures("use_test_key")
def test_signed_zip_is_valid(signed_zip: Path) -> None:
    (check,) = verify_file_signatures(signed_zip)
    assert check.name == "diff_20261208.csv"
    assert check.status is SignatureStatus.VALID
    assert check.signed_at is not None
    assert check.signed_at.astimezone(UTC).date().isoformat() == "2026-12-08"


def test_signature_by_other_key_is_invalid_with_nta_key(signed_zip: Path) -> None:
    (check,) = verify_file_signatures(signed_zip)
    assert check.status is SignatureStatus.INVALID
    assert check.reason == "国税庁の鍵による署名ではありません"


@pytest.mark.usefixtures("use_test_key")
def test_extracted_csv_with_asc_is_valid_and_without_asc_is_missing(signed_zip: Path, tmp_path: Path) -> None:
    csv, asc = extract(signed_zip, tmp_path)
    assert verify_file_signatures(csv)[0].status is SignatureStatus.VALID
    asc.unlink()
    assert verify_file_signatures(csv)[0].status is SignatureStatus.MISSING


@pytest.mark.usefixtures("use_test_key")
def test_modified_data_is_invalid(signed_zip: Path, tmp_path: Path) -> None:
    csv, _ = extract(signed_zip, tmp_path)
    data = bytearray(csv.read_bytes())
    data[100] ^= 0x01  # 1 ビットだけ変える
    csv.write_bytes(bytes(data))

    (check,) = verify_file_signatures(csv)

    assert check.status is SignatureStatus.INVALID
    assert check.reason


@pytest.mark.usefixtures("use_test_key")
def test_modified_data_inside_zip_is_invalid(signed_zip: Path, tmp_path: Path) -> None:
    csv, asc = extract(signed_zip, tmp_path)
    with csv.open("a", encoding="utf-8") as f:
        f.write("301,9999999999999\n")
    out = tmp_path / "tampered" / "diff_20261208.zip"
    out.parent.mkdir()
    with zipfile.ZipFile(out, "w") as z:
        z.write(csv, "diff_20261208.csv")
        z.write(asc, "diff_20261208.csv.asc")

    assert verify_file_signatures(out)[0].status is SignatureStatus.INVALID


@pytest.mark.parametrize(
    "asc",
    [
        "",
        "-----BEGIN PGP SIGNATURE-----\n\nAAAA\n-----END PGP SIGNATURE-----\n",
        "-----BEGIN PGP SIGNATURE-----\n\niQEzBAABCAAd\n-----END PGP SIGNATURE-----\n",
    ],
)
def test_broken_signature_file_is_invalid(asc: str) -> None:
    check = verify_signature("x.csv", io.BytesIO(b"\x01\x02\x03"), io.BytesIO(asc.encode("ascii")))
    assert check.status is SignatureStatus.INVALID
    assert check.reason is not None
    assert "署名ファイルを読めません" in check.reason


@pytest.mark.usefixtures("use_test_key")
def test_verifier_reports_invalid_signature_as_problem(signed_zip: Path, tmp_path: Path) -> None:
    csv, _ = extract(signed_zip, tmp_path)
    with csv.open("a", encoding="utf-8") as f:
        f.write("\n")
    name = BulkFileName.parse(csv)
    assert name is not None

    v = verify_bulk_file([name])

    assert not v.is_valid
    assert any("署名が正しくありません" in p for p in v.problems)


@pytest.mark.usefixtures("use_test_key")
def test_cli_check_verify_shows_signature_ok(signed_zip: Path) -> None:
    code, out, _ = invoke(
        [
            "check",
            str(signed_zip),
            "--all-date",
            "2026-12-07",
            "--until",
            "2026-12-08",
            "--today",
            "2026-12-09",
            "--verify",
        ],
        app_id=None,
    )
    assert code == 0
    assert "（300 行、署名 OK）" in out
