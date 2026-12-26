"""一括ファイルのダウンロード（C# 版 BulkFileDownloadTests の移植）。サイトにはアクセスしない。"""

import io
import re
import shutil
from collections.abc import Callable
from datetime import date
from pathlib import Path
from urllib.parse import parse_qs

import httpx
import pytest

from houjin_bangou import BulkFileDownloader, BulkFileDownloadError, BulkFileFormat, BulkFileKind, BulkFileLink
from houjin_bangou.cli import EXIT_ERROR, EXIT_OK, EXIT_USAGE, run
from houjin_bangou.downloader import parse_links
from tests.helpers import DATA

ZIP = (DATA / "bulk" / "signed" / "diff_20261208.zip").read_bytes()
CUT_ZIP = ZIP[: len(ZIP) // 2]
pytestmark = pytest.mark.usefixtures("use_test_key")
D = date
AREAS = {"00": "zenkoku", "01": "hokkaido", "13": "tokyo", "99": "kokugai"}


class FakeSite:
    """ページと、番号に合う名前の zip を返すサイト。zip の中身はどれも同じ（署名は名前に関係なく正しい）。"""

    def __init__(self) -> None:
        self.pages = {k: (DATA / "download" / f"{k}.html").read_text(encoding="utf-8") for k in ("zenken", "sabun")}
        self.log: list[str] = []
        self.forms: list[dict[str, list[str]]] = []
        self.override: Callable[[httpx.Request], httpx.Response | None] = lambda _: None
        self.body = ZIP
        self.names: dict[str, str] = {}
        for kind, key in ((BulkFileKind.ALL, "zenken"), (BulkFileKind.DIFF, "sabun")):
            for f in BulkFileFormat:
                for x in parse_links(self.pages[key], kind, f):
                    part = "" if x.part is None else f"_{x.part:02d}"
                    area = {"00": "zenkoku", "01": "hokkaido", "13": "tokyo", "99": "kokugai"}.get(
                        x.area_code or "", ""
                    )
                    head = "diff" if kind is BulkFileKind.DIFF else f"{x.area_code}_{area}_all"
                    self.names[str(x.file_number)] = f"{head}_{x.date:%Y%m%d}{part}.zip"

    def handler(self, request: httpx.Request) -> httpx.Response:
        key = "zenken" if "/zenken/" in request.url.path else "sabun"
        if (r := self.override(request)) is not None:
            self.log.append("override")
            return r
        if request.method == "GET":
            self.log.append(key)
            return httpx.Response(200, text=self.pages[key])
        form = parse_qs(request.content.decode())
        self.forms.append(form)
        name = self.names[form["selDlFileNo"][0]]
        self.log.append(name)
        return httpx.Response(
            200, content=self.body, headers={"Content-Disposition": f"attachment; filename*=utf-8'jp'{name}"}
        )

    def downloader(self, max_retries: int = 0) -> BulkFileDownloader:
        http = httpx.Client(transport=httpx.MockTransport(self.handler))
        return BulkFileDownloader(http_client=http, max_retries=max_retries, retry_delay=0.0)

    def run(self, *argv: str, max_retries: int = 0) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        code = run(
            ["download", *argv, "--interval", "0"],
            out,
            err,
            getenv=lambda _: None,
            downloader_factory=lambda: self.downloader(max_retries),
        )
        return code, out.getvalue(), err.getvalue()


@pytest.fixture
def site() -> FakeSite:
    return FakeSite()


def put(folder: Path, *names: str) -> None:
    folder.mkdir(exist_ok=True)
    for name in names:
        (folder / name).write_bytes(ZIP)


def names(folder: Path) -> list[str]:
    return sorted(p.name for p in folder.iterdir())


def test_reads_links_of_each_format(site: FakeSite) -> None:
    d = site.downloader()
    links = d.get_links(BulkFileKind.ALL)
    assert [(x.area_code, x.part, x.file_number, x.size) for x in links] == [
        ("00", None, 28565, "257MB"),
        ("01", None, 28568, "11MB"),
        ("13", 1, 28608, "36MB"),
        ("13", 2, 28609, "24MB"),
        ("99", None, 28729, "2MB"),
    ]
    assert {x.date for x in links} == {D(2026, 11, 30)}
    assert d.get_links(BulkFileKind.ALL, BulkFileFormat.XML_UNICODE)[0].file_number == 28566
    diffs = d.get_links(BulkFileKind.DIFF, BulkFileFormat.CSV_SHIFT_JIS)
    assert diffs[0] == BulkFileLink(
        BulkFileKind.DIFF, D(2026, 12, 25), BulkFileFormat.CSV_SHIFT_JIS, None, None, 28785, "118KB"
    )
    assert diffs[-1].date == D(2026, 10, 29)


@pytest.mark.parametrize(
    ("pattern", "replacement"),
    [
        ('id="csv-unicode"', 'id="csv"'),
        ("令和", "新元号"),
        (r"zip 126KB", "126KB"),
        ("CNSFWTokenProcessor", "Token"),
        (r"doDownload\(", "download("),
    ],
)
def test_changed_page_is_an_error(site: FakeSite, pattern: str, replacement: str) -> None:
    site.pages["sabun"] = re.sub(pattern, replacement, site.pages["sabun"])
    with pytest.raises(BulkFileDownloadError, match="作りが変わった"):
        site.downloader().get_links(BulkFileKind.DIFF)


def test_downloads_verified_file_with_form(site: FakeSite, tmp_path: Path) -> None:
    d = site.downloader()
    link = d.get_links(BulkFileKind.DIFF)[0]
    path = d.download(link, tmp_path)
    assert Path(path).name == "diff_20261225.zip"
    assert Path(path).read_bytes() == ZIP
    assert names(tmp_path) == ["diff_20261225.zip"]
    form = site.forms[0]
    assert form["event"] == ["download"]
    assert form["selDlFileNo"] == ["28786"]
    assert ["00000000-0000-0000-0000-000000000000"] in form.values()


@pytest.mark.parametrize("body", [b"", CUT_ZIP, ZIP.replace(b"diff_20261208.csv.asc", b"diff_20261208.csv.txt")])
def test_broken_or_unsigned_file_is_not_saved(site: FakeSite, tmp_path: Path, body: bytes) -> None:
    site.body = body
    d = site.downloader()
    with pytest.raises(BulkFileDownloadError):
        d.download(d.get_links(BulkFileKind.DIFF)[0], tmp_path)
    assert names(tmp_path) == []


@pytest.mark.parametrize(
    "disposition",
    [None, "attachment; filename*=utf-8'jp'diff_20261224.zip", "attachment; filename=../diff_20261225.zip"],
)
def test_unexpected_response_is_not_saved(site: FakeSite, tmp_path: Path, disposition: str | None) -> None:
    d = site.downloader()
    link = d.get_links(BulkFileKind.DIFF)[0]
    headers = {} if disposition is None else {"Content-Disposition": disposition}
    site.override = lambda _: httpx.Response(200, content=ZIP, headers=headers)
    with pytest.raises(BulkFileDownloadError, match="返ってきました"):
        d.download(link, tmp_path)
    assert names(tmp_path) == []


def test_empty_folder_gets_all_and_later_diffs(site: FakeSite, tmp_path: Path) -> None:
    folder = tmp_path / "new"
    code, out, err = site.run(str(folder))
    assert code == EXIT_OK, err
    assert names(folder) == [
        "00_zenkoku_all_20261130.zip",
        "diff_20261201.zip",
        "diff_20261208.zip",
        "diff_20261224.zip",
        "diff_20261225.zip",
    ]
    assert "5 個のファイルをダウンロードしました。" in out

    # もう一度実行しても、一覧を 1 回見るだけ
    site.log.clear()
    code, out, _ = site.run(str(folder))
    assert code == EXIT_OK
    assert site.log == ["sabun"]
    assert "ダウンロードするファイルはありません。" in out


def test_existing_files_are_not_downloaded_again(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261224.zip")
    assert site.run(str(tmp_path))[0] == EXIT_OK
    assert site.log == ["sabun", "diff_20261208.zip", "diff_20261225.zip"]


def test_force_overwrites_existing_files(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "00_zenkoku_all_20261130.zip", "diff_20261127.zip", "diff_20261224.zip")
    (tmp_path / "diff_20261225.zip").write_bytes(CUT_ZIP)  # 壊れたファイル
    assert site.run(str(tmp_path))[0] == EXIT_ERROR
    code, _, err = site.run(str(tmp_path), "--force")
    assert code == EXIT_OK, err
    assert site.log == [
        "sabun",
        "zenken",
        "00_zenkoku_all_20261130.zip",
        "diff_20261201.zip",
        "diff_20261208.zip",
        "diff_20261224.zip",
        "diff_20261225.zip",
    ]
    assert (tmp_path / "diff_20261225.zip").read_bytes() == ZIP

    site.log.clear()
    site.run(str(tmp_path), "--force", "--all-date", "2026-12-24")
    assert site.log == ["sabun", "diff_20261225.zip"]


def test_force_keeps_existing_file_when_download_fails(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "diff_20261225.zip")
    site.body = CUT_ZIP
    code, _, err = site.run(str(tmp_path), "--force", "--all-date", "2026-12-24")
    assert code == EXIT_ERROR
    assert "最初からダウンロードし直します" in err
    assert (tmp_path / "diff_20261225.zip").read_bytes() == ZIP
    assert names(tmp_path) == ["diff_20261225.zip"]


def test_older_all_file_is_kept_while_diffs_continue(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "00_zenkoku_all_20261030.zip")
    code, _, _ = site.run(str(tmp_path), "--dry-run")
    assert code == EXIT_OK
    assert site.log == ["sabun"]


def test_latest_all_is_used_when_diffs_are_gone(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "00_zenkoku_all_20260930.zip")
    code, out, _ = site.run(str(tmp_path))
    assert code == EXIT_OK
    assert "もう提供されていません" in out
    assert "00_zenkoku_all_20261130.zip" in names(tmp_path)


def test_all_date_downloads_only_diffs_and_reports_lost_ones(site: FakeSite, tmp_path: Path) -> None:
    code, _, _ = site.run(str(tmp_path), "--all-date", "2026-12-08")
    assert code == EXIT_OK
    assert names(tmp_path) == ["diff_20261224.zip", "diff_20261225.zip"]
    code, out, _ = site.run(str(tmp_path / "b"), "--all-date", "2026-10-27", "--dry-run")
    assert code == EXIT_ERROR
    assert "2026-10-28 の差分はもう提供されていない" in out
    assert not (tmp_path / "b").exists()


def test_split_all_file_is_completed(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "13_tokyo_all_20261130_01.zip")
    assert site.run(str(tmp_path), "--area", "13", "--no-diff")[0] == EXIT_OK
    assert site.log == ["zenken", "13_tokyo_all_20261130_02.zip"]
    (tmp_path / "13_tokyo_all_20261130_02.zip").unlink()
    site.log.clear()
    site.run(str(tmp_path), "--area", "13")
    assert site.log[:3] == ["sabun", "zenken", "13_tokyo_all_20261130_02.zip"]


def test_other_format_in_folder_is_an_error(site: FakeSite, tmp_path: Path) -> None:
    shutil.copy(DATA / "bulk" / "diff_sjis_excerpt.csv", tmp_path / "diff_20261208.csv")
    code, _, err = site.run(str(tmp_path))
    assert code == EXIT_USAGE
    assert "CSV の Shift_JIS 版 です" in err
    assert site.log == []
    assert site.run(str(tmp_path), "--type", "csv-sjis", "--dry-run")[0] == EXIT_OK


@pytest.mark.parametrize("args", [["--area", "48"], ["--area", "1"], ["--all-date", "2026-11-30", "--no-diff"]])
def test_wrong_options(site: FakeSite, tmp_path: Path, args: list[str]) -> None:
    assert site.run(str(tmp_path), *args)[0] == EXIT_USAGE
    assert site.log == []


def test_retries_server_errors_and_resumes_after_failure(site: FakeSite, tmp_path: Path) -> None:
    put(tmp_path, "00_zenkoku_all_20261130.zip", "diff_20261201.zip", "diff_20261208.zip")
    failures = iter([503, 503])

    def fail(request: httpx.Request) -> httpx.Response | None:
        status = next(failures, None) if request.method == "POST" else None
        return None if status is None else httpx.Response(status)

    site.override = fail
    code, _, err = site.run(str(tmp_path), max_retries=1)
    assert code == EXIT_ERROR
    assert "再試行します（1/1）" in err
    assert "2 個のうち 0 個を保存しました" in err
    assert not list(tmp_path.glob("*.part"))
    assert site.run(str(tmp_path))[0] == EXIT_OK
    assert "diff_20261225.zip" in names(tmp_path)


def test_access_limit_is_not_retried(site: FakeSite, tmp_path: Path) -> None:
    site.override = lambda _: httpx.Response(403)
    code, _, err = site.run(str(tmp_path), max_retries=3)
    assert code == EXIT_ERROR
    assert "アクセスが制限" in err
    assert site.log == ["override"]


def test_connection_failure_is_retried(site: FakeSite) -> None:
    calls = iter([httpx.ConnectError("x"), httpx.ReadTimeout("x")])

    def fail(_: httpx.Request) -> None:
        if (e := next(calls, None)) is not None:
            raise e

    site.override = fail
    assert site.downloader(max_retries=2).get_links(BulkFileKind.DIFF)
