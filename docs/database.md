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

## 1. CLI の CSV を一括取り込みに流す

`houjin` の CSV 出力は 1 行目がヘッダーで、列の並びは Web-API の XML 要素順と同じです。空の項目は引用符なしの空になり、`correct`・`latest`・`hihyoji` は `0` / `1` です。

PostgreSQL・MySQL・SQLite の SQL が [docs/sql](sql/) にあります。どの DB も同じ 4 つのファイルで、名前の先頭（`postgresql_`・`mysql_`・`sqlite_`）だけが違います。

| ファイル | 内容 |
| --- | --- |
| `*_create.sql` | テーブルを作る（`corporations`: 法人ごとの現在の状態、`corporation_diff_rows`: 差分の全行を貯める（任意）） |
| `*_load_all.sql` | 全件ファイルで `corporations` を作り直す |
| `*_apply_diff.sql` | 差分ファイルを `corporations` に反映する（法人番号ごとに置き換え） |
| `*_append_diff_rows.sql` | 差分ファイルの全行を `corporation_diff_rows` に追記する（同じ日付を入れ直しても重複しない） |

どの DB でも、空の項目は NULL として入ります。差分は日付の古い順に反映してください。同じ差分を 2 回反映しても結果は変わりません。

MySQL 用と SQLite 用の `*_load_all.sql` は、`houjin` が失敗して CSV が空だったときはエラーで止まり、元のデータを残します。PostgreSQL 用にはこの確認がなく、`corporations` が空になるので注意してください。

### PostgreSQL

```sh
psql -f docs/sql/postgresql_create.sql

# 初回: 全件ファイル（展開せずに zip のまま）
houjin file 00_zenkoku_all_20261130.zip -f csv | psql -f docs/sql/postgresql_load_all.sql

# 毎日: 差分ファイル。--latest-only で法人ごとに最新の 1 行にしてから置き換える
houjin file diff_20261208.zip --latest-only -f csv | psql -f docs/sql/postgresql_apply_diff.sql

# 任意: 差分の全行を記録として残す
houjin file diff_20261208.zip -f csv | psql -v source_date=2026-12-08 -f docs/sql/postgresql_append_diff_rows.sql
```

- PostgreSQL 16 で、テスト用データ（埼玉の全件 7 行）に実物の差分 diff_20261208 を反映し、1,991 法人になることを確かめました。

### MySQL

`houjin` は入れ先のデータベースの名前です。接続先やユーザーの指定は、ふだんの `mysql` コマンドと同じように足してください。

```sh
mysql houjin < docs/sql/mysql_create.sql

# 初回: 全件ファイル
houjin file 00_zenkoku_all_20261130.zip -f csv | mysql --local-infile=1 houjin -e "source docs/sql/mysql_load_all.sql"

# 毎日: 差分ファイル
houjin file diff_20261208.zip --latest-only -f csv | mysql --local-infile=1 houjin -e "source docs/sql/mysql_apply_diff.sql"

# 任意: 差分の全行を記録として残す
houjin file diff_20261208.zip -f csv | mysql --local-infile=1 --init-command="SET @source_date = '2026-12-08'" houjin -e "source docs/sql/mysql_append_diff_rows.sql"
```

- `LOAD DATA LOCAL INFILE` を使うので、サーバー側でも `local_infile` を有効にしておきます（MySQL 8 の既定は無効。管理者で `SET GLOBAL local_infile = 1;`）。
- 文字の照合順序は `utf8mb4_bin` です。MySQL 8 の既定では「か」と「が」が同じ文字として扱われ、商号の検索で別の会社も当たるためです。
- MySQL 8.0 で、全国の全件ファイル（2026-12-28 時点、5,871,216 法人）を入れ、下の SQLite と中身がすべて一致することを確かめました。取り込みは手元の環境で約 2 分、データベースの大きさは約 1.6 GB でした（CSV の書き出しの時間は含みません）。実物の差分 diff_20261208 と diff_20261228 の反映も確かめています。

### SQLite

`houjin.db` は作るデータベースのファイル名です。`sqlite3` コマンドは 3.32 以降が必要です。

```sh
sqlite3 houjin.db < docs/sql/sqlite_create.sql

# 初回: 全件ファイル
houjin file 00_zenkoku_all_20261130.zip -f csv | sqlite3 houjin.db ".read docs/sql/sqlite_load_all.sql"

# 毎日: 差分ファイル
houjin file diff_20261208.zip --latest-only -f csv | sqlite3 houjin.db ".read docs/sql/sqlite_apply_diff.sql"

# 任意: 差分の全行を記録として残す（日付は date('...') の形で渡す）
houjin file diff_20261208.zip -f csv | sqlite3 -cmd ".parameter set @source_date date('2026-12-08')" houjin.db ".read docs/sql/sqlite_append_diff_rows.sql"
```

- 日付は `YYYY-MM-DD` の文字列、`correct`・`latest`・`hihyoji` は `0` / `1` の整数で入ります（SQLite に日付型と真偽値型がないため）。
- SQLite 3.45 で、全国の全件ファイル（2026-12-28 時点、5,871,216 法人）を入れ、全行が CSV と一致することを確かめました。取り込みは手元の環境で約 30 秒、データベースの大きさは約 1.4 GB でした（CSV の書き出しの時間は含みません）。実物の差分 diff_20261208 と diff_20261228 の反映も確かめています。

### Windows で使う場合

MySQL と SQLite の SQL は標準入力を `/dev/stdin` として読むので、Windows ではそのままでは動きません。`houjin file ... -f csv -o houjin.csv` でいったんファイルに書き出し、SQL の `/dev/stdin` をそのファイルのパスに書き換えてください（区切りは `/`）。WSL ならそのまま使えます。

### ほかの DB

流れは同じです。CSV を一時テーブルに取り込み（SQL Server は `BULK INSERT`）、同じ法人番号の行を消してから入れ直します（または各 DB の upsert 構文を使います）。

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
