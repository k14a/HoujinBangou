# 変更履歴

C# 版と Python 版は同じバージョン番号を使い、同じ番号なら同じ動きをします。
公開日とパッケージは [Releases](https://github.com/k14a/HoujinBangou/releases) にあります。C# 版は 0.2.0 から nuget.org にもあります。

## 未リリース

- 一括ファイルをデータベースに入れる SQL に、MySQL 用と SQLite 用を追加。使い方は [docs/database.md](https://github.com/k14a/HoujinBangou/blob/develop/docs/database.md)
- PostgreSQL 用の全件投入の SQL で、CSV が空のときにテーブルが空になっていたのを修正。エラーで止まり、元のデータが残る

## 0.2.0

- C# 版を nuget.org に公開（ライブラリ [HoujinBangou](https://www.nuget.org/packages/HoujinBangou)、CLI [HoujinBangou.Cli](https://www.nuget.org/packages/HoujinBangou.Cli)）。`dotnet add package HoujinBangou` と `dotnet tool install --global HoujinBangou.Cli` で入れられる
- 会社名と住所の一覧から法人番号を探す `houjin match` を追加。全件データを使い、会社ごとに「決定」「要確認」「該当なし」と候補を出力する。会社名の表記は [JaEntityName](https://github.com/k14a/JaEntityName) でそろえる。一覧の雛形は `houjin template --names` で作れる。ID 不要
- C# 版の CLI を Linux で使うときは、ICU（`libicu`）が必要になった（会社名の表記をそろえるため）
- 一括ファイルをダウンロードする `houjin download` を追加（ライブラリは `BulkFileDownloader`）。手元のフォルダに足りない全件・差分だけを取得し、PGP 署名を確かめて保存する。`--force` で手元のファイルも取り直して上書きする。ID 不要
- `houjin check` が、まだダウンロードできる差分を「提供期間を過ぎている可能性」と表示することがあったのを修正。提供されるのは暦の 40 日ではなく、提供日で数えて 40 日分

## 0.1.0

最初の版です。C# 版（.NET 10 以降）と Python 版（3.11 以降）があり、CLI `houjin` の使い方と出力は共通です。

### Web-API（Ver.4、アプリケーションID が必要）

- 法人番号（`houjin num`）、期間（`houjin diff`）、法人名（`houjin name`）で取得し、JSON / CSV / TSV で出力する
- 法人番号の一覧ファイル（CSV / TSV / JSON）からまとめて取得する（`num --list`、1,000 件まで）。一覧ファイルの雛形は `houjin template` で作れる
- 通信の失敗と HTTP 5xx のときは、間隔を延ばしながら 3 回まで再試行する。アクセス制限（HTTP 403）のときは再試行しない
- 保存した応答 XML を変換する（`houjin convert`、ID 不要）

### 一括ダウンロードファイル（ID 不要）

- 全件・差分データの zip / CSV / XML を読み、絞り込んで出力する（`houjin file`）。一覧ファイルにある法人だけを取り出すこともできる（`file --list`、件数の上限なし）
- 差分ファイルの抜け、中身、国税庁の PGP 署名を調べる（`houjin check`）。Web-API の `/diff` との突き合わせもできる（`check --api`、ID が必要）
- 差分の行を法人ごとにまとめる（ライブラリの `CorporationChanges.GroupAsync` / `group_changes`）。PostgreSQL への入れ方は [docs/database.md](https://github.com/k14a/HoujinBangou/blob/develop/docs/database.md)
