"""テスト用の、署名付きの差分ファイル（testdata/bulk/signed/）を作り直す。

内容はすべて架空の法人で、その場で作ったテスト専用の鍵で署名する。国税庁の鍵による署名ではない。
秘密鍵は一時フォルダに作って捨てるので、作り直すたびに鍵も変わる。gpg が必要。

使い方: python scripts/make_signed_testdata.py
"""

import subprocess
import tempfile
import zipfile
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "testdata" / "bulk" / "signed"
NAME = "diff_20261208.csv"
CORPORATIONS = 299  # 最後の法人だけ履歴を 2 行にするので、行数は 300
UID = "HoujinBangou test key (not NTA) <test@example.invalid>"
SIGNED_AT = "20261208T071100"


def corporate_number(n: int) -> str:
    """チェックデジットの正しい 13 桁。実在の番号と重なりにくいように 9999 から始める。"""
    body = f"9999{n:08d}"
    total = sum(int(c) * (1 + i % 2) for i, c in enumerate(reversed(body)))
    return str(9 - total % 9) + body


def row(seq: int, n: int, process: str, changed: str, latest: int) -> str:
    wide = str(n).translate(str.maketrans("0123456789", "０１２３４５６７８９"))
    return (
        f'{seq},{corporate_number(n)},{process},0,2026-12-08,{changed},"株式会社架空サンプル{wide}",,301,'
        f'"東京都","千代田区","架空町１丁目２番{wide}号",,13,101,1000000,,,,,,,2026-12-01,{latest},,,,,'
        f'"カクウサンプル{wide}",0\n'
    )


def main() -> None:
    rows = [row(n, n, "01", "2026-12-01", 1) for n in range(1, CORPORATIONS)]
    rows.append(row(CORPORATIONS, CORPORATIONS, "01", "2026-12-01", 0))
    rows.append(row(CORPORATIONS + 1, CORPORATIONS, "12", "2026-12-03", 1))
    data = "".join(rows).encode()

    with tempfile.TemporaryDirectory() as home:
        gpg = ["gpg", "--homedir", home, "--batch", "--quiet", "--faked-system-time", SIGNED_AT]
        gpg += ["--pinentry-mode", "loopback", "--passphrase", ""]
        subprocess.run([*gpg, "--quick-gen-key", UID, "rsa2048", "sign", "never"], check=True)
        sign = [*gpg, "--digest-algo", "SHA256", "--armor", "--detach-sign", "--output", "-"]
        signature = subprocess.run(sign, input=data, check=True, capture_output=True).stdout
        key = subprocess.run([*gpg, "--armor", "--export"], check=True, capture_output=True).stdout

    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "test_key.asc").write_bytes(key)
    with zipfile.ZipFile(OUT / "diff_20261208.zip", "w", zipfile.ZIP_DEFLATED) as z:
        for name, content in ((NAME, data), (NAME + ".asc", signature)):
            z.writestr(zipfile.ZipInfo(name, (2026, 12, 8, 16, 11, 0)), content, zipfile.ZIP_DEFLATED)


if __name__ == "__main__":
    main()
