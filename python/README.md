# houjin-bangou（Python 版）

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルを扱う Python ライブラリと CLI です。
Python client library and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のライブラリです。国税庁とは関係ありません。

C# 版 [HoujinBangou](https://github.com/k14a/HoujinBangou) の Python 移植です。ライブラリ（Web-API クライアント・一括ファイルの読み込み）と CLI `houjin` がそろいました。CLI のオプションと出力は C# 版と同じです。
進み具合は [TODO.md](TODO.md) を見てください。

対象: Python 3.10 以降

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

## CLI

```sh
pip install -e .                                  # houjin コマンドが入る
houjin num 7000012050002 5111101000006            # JSON で出力
houjin num 7000012050002 --history -f csv -o out.csv --bom
houjin num --list customers.csv --column 法人番号 -f csv -o result.csv   # 一覧ファイルからまとめて取得
houjin file 00_zenkoku_all_20261130.zip --list customers.csv -f csv      # 同じ一覧で全件データから抜き出す（ID不要）
houjin diff --from 2026-12-01 --to 2026-12-14 --address 13 --all -f csv
houjin name "サンプル" --mode partial --exclude-closed
houjin convert response.xml -f csv                # 保存済みの応答XMLを変換（ID不要）
houjin file 11_saitama_all_20261130.zip --kind 03 --exclude-closed -f csv   # 一括ファイル（ID不要）
houjin file diff_20261208.zip --latest-only -f csv   # 差分ファイルから過去情報の行を除く
houjin --help
```

終了コード: 0 成功 / 1 API・通信エラー / 2 引数の誤り / 3 アプリケーションID未設定

### 一覧ファイルからまとめて取得する

取引先リストなどの法人番号を、`--list` でまとめて取得できます。`num --list` は Web-API、`file --list` はダウンロードした一括ファイルから取得します。

一覧ファイルの雛形は `houjin template` で作れます。

```sh
houjin template customers.csv   # 見出しと記入例の入った雛形を作る（.csv / .tsv / .json、ID不要）
```

- 雛形の列は `法人番号` と `取引先名`（控え。取得には使いません）です。列は自由に増やせます。既存のファイルは `--force` がなければ上書きしません。
- Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください。そのままだと `7.00001E+12` のように保存され、番号が失われます
  （読み込むときに「正しくない値」として知らせます）。
- 一覧ファイルの形式は拡張子（`.csv` / `.tsv` / `.json`）で決めます。文字コードは UTF-8・Shift_JIS・UTF-16（BOM 付き）を自動判定します。
- `--column` は法人番号の列名（JSON ではキー）です。省略すると `corporateNumber` か `法人番号` の列を使います。
  法人番号だけが 1 列に並ぶ CSV / TSV と、法人番号の配列の JSON（`["7000012050002", …]`）は、列名なしで読めます。
- 正しくない値（桁数・チェックデジット）と見つからなかった法人番号は行番号と一緒に、空欄と重複は件数だけを標準エラーに出力します（終了コードは 0）。
- `num` で一度に取得できるのは 1,000 件までです（独自に決めた値。API の 100 回分で、既定の間隔では約 2 分）。
  超えると API を呼ばずに全件データ（zip）の利用を案内して終わります（終了コード 2）。`file --list` に上限はありません。
- 出力の順は、`num --list` では一覧ファイルの順、`file --list` では一括ファイルの順です。
- 全件データは前月末時点の内容で、変更履歴は入っていません。`file` に全件と差分を並べて指定すると、同じ法人が複数行出ることがあります。
- 出力形式は `-f json|csv|tsv` です。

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

1 件ずつ読むので、全件ファイル（全国版は展開すると XML 6.5 GB）でもメモリに全部は載せません。zip は展開せずに読み、中に XML が複数ある場合（全国版は `_01`〜`_06`）は名前の順に続けて読みます。全国版 XML の zip（586 万件）を CSV に変換して約 8 分、メモリは最大 26 MB でした（C# 版は約 76 秒）。CSV の文字コードは自動判定します（`csv_encoding="utf8"` / `"sjis"` で指定も可）。

差分ファイル（`diff_yyyyMMdd.zip`）には、訂正があった法人の過去情報（`latest` が False の行）がまとめて入り、同じ法人番号が複数行出ます。同じ法人の行は `change_date` の順に並び、最後の行が最新です。法人ごとに最新の 1 行だけが欲しいときは `c.latest` が True の行だけを使ってください（CLI では `--latest-only`）。`group_changes` を使うと、差分の行を法人ごとに「最新の 1 行」と「過去情報の行」にまとめられます。

データベースへの入れ方（PostgreSQL の SQL 例つき）は [docs/database.md](docs/database.md) を参照してください。

### 差分ファイルがそろっているか調べる

全件ファイルは毎月末日時点のものが提供され、それ以降は差分ファイルが土日・祝日・12/29〜1/3 を除く毎日提供されます（過去 40 日分まで）。一括ファイルで最新にするには、最新の全件ファイルと、その翌日以降のすべての差分が必要です。`houjin check` で抜けを調べられます。

```sh
houjin check ~/Downloads/houjin            # フォルダの中を調べる
houjin check ~/Downloads/houjin --verify   # 中身（一連番号の抜け、更新年月日とファイル名の日付、PGP 署名）も調べる
houjin check diffs/ --all-date 2026-11-30  # 全件ファイルを置いていない場合（DB に反映済みの全件の日付を指定）
```

既定では、今日より前の最後の提供日までを調べます（`--until` で変更可）。抜けや中身の問題があると終了コード 1 です。ライブラリでは `diff_provided_dates`・`check_diff_coverage`・`verify_bulk_file` が使えます。提供日は祝日を計算して求めています（2022〜2099 年の現行法。春分・秋分は近似式）。

`--verify` では、zip に入っている署名（.asc）が国税庁の公開鍵による正しい署名かも確かめます（`verify_file_signatures`。外部ライブラリは使いません）。公開鍵は[法人番号公表サイトの「PGP公開鍵について」](https://www.houjin-bangou.nta.go.jp/pc/download/kokaikagi/index.html)に掲載されているもの（フィンガープリント `F410 9E82 1F0D E67C 4BA1 947C 4BCD 87A2 4D61 5230`）を埋め込んでいます。全国版の全件（Unicode 版 CSV、586 万行）の確認は約 74 秒でした（C# 版は約 13 秒）。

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

**変更はまず C# 版（[k14a/HoujinBangou](https://github.com/k14a/HoujinBangou)）で行い、そのあと Python 版へ移植します。**
C# 版を正とし、移植したら下の `scripts/compare_with_csharp.sh` で出力が一致することを確かめてください。

```sh
python -m venv .venv
. .venv/bin/activate
pip install -e ".[dev]"
pytest
ruff check . && ruff format --check .
mypy
```

`tests/data/` は C# 版の `tests/HoujinBangou.Tests/TestData/` をそのまま写したものです。
C# 版と出力が一致するかは、C# 版の CLI をビルドしてから次で確かめられます。

```sh
scripts/compare_with_csharp.sh "dotnet ../HoujinBangou/src/HoujinBangou.Cli/bin/Release/net10.0/houjin.dll"
```

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の文言をサービス内に表示する必要があります（`houjin_bangou.ATTRIBUTION` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

## ライセンス

[MIT](LICENSE)
