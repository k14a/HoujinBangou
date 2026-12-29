# houjin-bangou（Python 版）

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルを扱う Python ライブラリと CLI です。
Python client library and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のライブラリです。国税庁とは関係ありません。

CLI のオプションと出力は C# 版と同じです。CLI `houjin` の使い方、アプリケーションID、一括ファイルの説明は[リポジトリの README](https://github.com/k14a/HoujinBangou/blob/develop/README.md) にあります。

対象: Python 3.11 以降

## Web-API クライアント

```python
from datetime import date

from houjin_bangou import CorporationCategory, DiffQuery, HoujinBangouClient, NameQuery, NameSearchMode

with HoujinBangouClient.from_env() as client:  # 環境変数 HOUJIN_BANGOU_APP_ID を読む
    # 法人番号で取得（最大 10 件）
    r = client.get_by_number(["7000012050002"])
    for c in r.corporations:
        print(c.corporate_number, c.name, c.prefecture_name, c.city_name, c.street_number)

    # 取得期間を指定して、分割された結果をすべて取得
    query = DiffQuery(
        date(2026, 12, 1), date(2026, 12, 14), address="13", kinds=[CorporationCategory.REGISTERED_CORPORATION]
    )
    for c in client.iter_diff(query):
        print(c.name)

    # 法人名で検索（部分一致）
    found = client.search_by_name(NameQuery("サンプル", mode=NameSearchMode.PARTIAL, include_closed=False))
```

非同期版の `AsyncHoujinBangouClient` もあります（`async with` / `async for` で使う）。
API のエラーは `HoujinBangouApiError`（`status_code`・`error_code`・`api_message`・`errors`）になります。1 回の応答に複数のエラーが入ることがあり、すべては `errors` で取れます（`error_code`・`api_message` は最初のもの）。メッセージにアプリケーションID は含めません。

接続の失敗・切断・タイムアウトと HTTP 5xx のときは、2 秒・4 秒・8 秒と間隔を延ばして 3 回まで再試行します。`max_retries`（0 で再試行しない）と `retry_delay` で変えられ、`on_retry` で再試行のたびに通知を受け取れます。HTTP 403（アクセス制限）などの 4xx は再試行しません。

## インストール

PyPI には公開していません。[Releases](https://github.com/k14a/HoujinBangou/releases) から `.whl` をダウンロードして入れます（ライブラリと CLI の両方が入ります）。
[GitHub CLI](https://cli.github.com/) を使う場合は、次のようにします。

```sh
gh release download v0.2.0 -R k14a/HoujinBangou -p '*.whl'
pip install houjin_bangou-0.2.0-py3-none-any.whl
```

依存する [ja-entity-name](https://github.com/k14a/JaEntityName) も PyPI に公開していないため、インストール時に GitHub Releases から取得します。

## その他の機能

```python
from houjin_bangou import is_valid, get_category, KIND

is_valid("7000012050002")  # True（チェックデジットの検証）
KIND["301"]  # "株式会社"
get_category("301")  # CorporationCategory.REGISTERED_CORPORATION（検索条件の 03）
```

### 一括ファイル（全件・差分データ）を読む

法人番号公表サイトからダウンロードできる都道府県ごとの zip を、アプリケーションID なしで読めます。
zip のまま、または展開した CSV / XML を指定します。CSV は **Unicode 版**を使ってください（Shift_JIS 版は JIS 第一・第二水準にない文字が置き換えられています）。

```python
from houjin_bangou import CorporationCategory, get_category, read_file

for c in read_file("11_saitama_all_20261130.zip"):
    if get_category(c.kind) is CorporationCategory.REGISTERED_CORPORATION and c.close_date is None:
        print(c.corporate_number, c.name)
```

- 1 件ずつ読むので、全件ファイルでもメモリに全部は載せません。CSV の文字コードは自動判定します（`csv_encoding="utf8"` / `"sjis"` で指定も可）。
- 一括ファイルとして読めないときは `BulkFileFormatError` を投げます。`reason` で「一括ファイルではない」（`NOT_BULK_FILE`）と「切れている・壊れている」（`CORRUPTED`）を見分けられます。読む前に形式だけを確かめるときは `check_file_format` を使います（先頭の 1 件だけを読むので、すぐに終わります）。
- 差分ファイルから法人ごとに最新の 1 行だけを取るときは、`c.latest` が True の行だけを使います。`group_changes` は、差分の行を法人ごとに「最新の 1 行」と「過去情報の行」にまとめます。データベースへの入れ方は [docs/database.md](https://github.com/k14a/HoujinBangou/blob/develop/docs/database.md) を参照してください。
- ダウンロードには `BulkFileDownloader` を使います。`get_links` でいまダウンロードできるファイルの一覧を取得し、`download` で 1 つずつ保存します（署名を確かめてから保存）。続けて呼ぶときは間隔を空けてください。失敗すると `BulkFileDownloadError` を投げます。
- 差分がそろっているかの確認には `diff_provided_dates`・`check_diff_coverage`・`verify_bulk_file` が使えます。PGP 署名の確認は `verify_file_signatures` です。差分ファイルの行と `/diff` の行の突き合わせは `compare_diff_file` です。

### 保存した Web-API の応答 XML を読む

```python
from houjin_bangou import parse_response

r = parse_response(open("response.xml", "rb"))
r.count, r.divide_number, r.divide_size, r.has_next_division
for c in r.corporations:
    print(c.name)
```

## 開発

変更はまず C# 版で行い、そのあと Python 版へ移植します。コマンドは `python/` フォルダで実行します。

```sh
python -m venv .venv
. .venv/bin/activate
pip install -e ".[dev]"
pytest
ruff check . && ruff format --check .
mypy
```

テストデータはリポジトリ直下の `testdata/` を C# 版と共有しています。C# 版と出力が一致するかは、C# 版を Release でビルドしてから `../scripts/compare_with_csharp.sh` で確かめられます（CI でも PR ごとに実行します）。

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の文言をサービス内に表示する必要があります（`houjin_bangou.ATTRIBUTION` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

一括ファイルのデータを公開・加工して使う場合は、[サイトの利用規約](https://www.houjin-bangou.nta.go.jp/riyokiyaku/)により、出典の記載が必要です。加工したときは、そのことも書きます。

> 国税庁法人番号公表サイト（国税庁）（ダウンロードしたページの URL）を加工して作成

## ライセンス

[MIT](LICENSE)
