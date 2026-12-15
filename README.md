# houjin-bangou（Python 版）

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルを扱う Python ライブラリと CLI です。
Python client library and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のライブラリです。国税庁とは関係ありません。

C# 版 [HoujinBangou](https://github.com/k14a/HoujinBangou) の Python 移植です。**移植中**で、いまは土台（データ型・コード表・法人番号のチェックデジット）と、応答 XML・一括ファイルの読み込みがあります。
進み具合は [TODO.md](TODO.md) を見てください。

対象: Python 3.10 以降

## 使い方（いま使えるもの）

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

1 件ずつ読むので、全件ファイル（数百 MB）でもメモリに全部は載せません。CSV の文字コードは自動判定します（`csv_encoding="utf8"` / `"sjis"` で指定も可）。

### 保存した Web-API の応答 XML を読む

```python
from houjin_bangou import parse_response

r = parse_response(open("response.xml", "rb"))
r.count, r.divide_number, r.divide_size, r.has_next_division
for c in r.corporations:
    print(c.name)
```

## アプリケーションID

Web-API の利用には、国税庁へ届け出て発行される**アプリケーションID**が必要です。
ID はソースコードや設定ファイルに書かず、環境変数 `HOUJIN_BANGOU_APP_ID` で渡してください（利用規約で第三者への開示が禁じられています）。
`.env` で管理する場合は `.env.example` を `.env` にコピーして値を入れてください。`.env` は `.gitignore` で除外されています。

## 開発

```sh
python -m venv .venv
. .venv/bin/activate
pip install -e ".[dev]"
pytest
ruff check . && ruff format --check .
mypy
```

`tests/data/` は C# 版の `tests/HoujinBangou.Tests/TestData/` をそのまま写したものです。C# 版と同じ入力から同じ出力が出ることを確かめるために使います。

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の文言をサービス内に表示する必要があります（`houjin_bangou.ATTRIBUTION` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

## ライセンス

[MIT](LICENSE)
