# 一括ファイルをデータベースに入れる

HoujinBangou はデータベースに依存しません。使う DB は人によって違うため、ライブラリは「ファイルを読み、差分を法人ごとにまとめる」ところまでを受け持ち、書き込みは利用者の SQL や ORM で行います。C# 版と Python 版で CLI と SQL は共通です。

やり方は 2 つあります。

1. **CLI の CSV を DB の一括取り込みに流す**（件数が多いときに速い。全件ファイルの初回投入はこちら）
2. **ライブラリで読み、自分のコードで書き込む**（ORM を使う、ほかの処理と組み合わせる場合）

## 差分ファイルの性質（先に知っておくこと）

2026-12-08 の差分ファイル（全国 1 ファイル、2,202 行・1,984 法人）で確かめた内容です。

- 列は全件ファイルと同じ 30 列。`updateDate` は全行がファイル名の日付。
- **過去情報（`latest` が 0 の行）も入る。** 訂正などがあった法人は複数行が続けて並び（この日は 154 法人）、変更年月日の古い順で、最後の 1 行が最新情報（`latest` が 1）。
- 過去情報の行は、その法人の全履歴とは限らない（154 法人のうち 15 法人は途中の変更から始まっていた）。差分ファイルだけで法人の全履歴を組み立てようとしないこと。全履歴が要るときは Web-API の `/num`（`history=1`）を使う。

そのため「現在の状態」を持つテーブルは、**法人ごとに最新の 1 行で上書き**するのが基本です。

## 1. CLI の CSV を一括取り込みに流す（PostgreSQL の例）

`houjin` の CSV 出力は 1 行目がヘッダーで、列の並びは Web-API の XML 要素順と同じです。空の項目は引用符なしの空になるので、PostgreSQL の `COPY ... (FORMAT csv)` では NULL として入ります。`correct`・`latest`・`hihyoji` は `0` / `1` で、PostgreSQL の boolean にそのまま入ります。

SQL は [docs/sql](sql/) にあります。

| ファイル | 内容 |
| --- | --- |
| `postgresql_create.sql` | テーブルを作る（`corporations`: 法人ごとの現在の状態、`corporation_diff_rows`: 差分の全行を貯める（任意）） |
| `postgresql_load_all.sql` | 全件ファイルで `corporations` を作り直す |
| `postgresql_apply_diff.sql` | 差分ファイルを `corporations` に反映する（法人番号ごとに置き換え） |
| `postgresql_append_diff_rows.sql` | 差分ファイルの全行を `corporation_diff_rows` に追記する（同じ日付を入れ直しても重複しない） |

```sh
psql -f docs/sql/postgresql_create.sql

# 初回: 全件ファイル（展開せずに zip のまま）
houjin file 00_zenkoku_all_20261130.zip -f csv | psql -f docs/sql/postgresql_load_all.sql

# 毎日: 差分ファイル。--latest-only で法人ごとに最新の 1 行にしてから置き換える
houjin file diff_20261208.zip --latest-only -f csv | psql -f docs/sql/postgresql_apply_diff.sql

# 任意: 差分の全行を記録として残す
houjin file diff_20261208.zip -f csv | psql -v source_date=2026-12-08 -f docs/sql/postgresql_append_diff_rows.sql
```

- 差分は日付の古い順に反映してください。同じ差分を 2 回反映しても結果は変わりません。
- PostgreSQL 16 で、テスト用データ（埼玉の全件 7 行）に実物の差分 diff_20261208 を反映し、1,991 法人になることを確かめました。

ほかの DB でも流れは同じです。CSV を一時テーブルに取り込み（MySQL は `LOAD DATA LOCAL INFILE`、SQL Server は `BULK INSERT`、SQLite は `.import --csv --skip 1`）、同じ法人番号の行を消してから入れ直します（または各 DB の upsert 構文を使います）。

## 2. ライブラリで読み、自分のコードで書き込む

`CorporationChanges.GroupAsync`（Python 版は `group_changes`）で、差分の行を法人ごとの `CorporationChange`（`Latest` / `latest`: 最新の 1 行、`History` / `history`: 過去情報の行、`Rows` / `rows`: 全行）にまとめられます。あとは使っている DB や ORM で書き込みます。

```csharp
var rows = CorporationFile.ReadAsync("diff_20261208.zip");
await foreach (var change in CorporationChanges.GroupAsync(rows))
{
    // 例: 現在の状態のテーブルを法人番号で upsert する（UpsertAsync は利用者側の実装）
    await repository.UpsertAsync(change.Latest);
}
```

```python
from houjin_bangou import group_changes, read_file

for change in group_changes(read_file("diff_20261208.zip")):
    # 例: 現在の状態のテーブルを法人番号で upsert する（upsert は利用者側の実装）
    repository.upsert(change.latest)
```

- 同じ法人の行は続けて並んでいる前提で、前から順にまとめます。前提が崩れていた場合（同じ法人の行が離れて出てくる、最新の行がちょうど 1 行でない）は `FormatException`（Python 版は `HoujinBangouFormatError`）になります。
- 全件ファイルは 1 法人 1 行なので、まとめずに `CorporationFile.ReadAsync`（Python 版は `read_file`）の結果をそのまま書き込めば足ります。
