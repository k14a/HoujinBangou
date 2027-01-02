# TODO

C# 版と Python 版の両方の作業をここで管理する。完了済みの TODO は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) に移動する。

## TODO: C# 版を nuget.org に公開する（2026-12-29）

### 背景

- C# 版は GitHub Releases から `.nupkg` をダウンロードして入れる必要があり、手間がかかる。v0.2.0 から nuget.org に公開する。

### 方針

- 公開するのはライブラリ `HoujinBangou` と CLI `HoujinBangou.Cli`。Python 版の PyPI への公開は別に行う。
- JaEntityName と同じく Trusted Publishing を使い、API キーは保存しない。タグを push すると、CI と同じ確認のあとに公開する。

### 対応内容

- [x] パッケージの中身と説明文を直す（2026-12-29）
  - CLI のパッケージに README がなかったので、専用の README を追加した
  - ライブラリにソースの場所（SourceLink）とシンボル（`.snupkg`）を付けた
  - 出典の文言を Web-API 利用規約の原文と照らし、一致を確かめた。一括ファイルを使うときの出典の書き方も README に足した
- [x] `release.yml` に nuget.org への公開を追加する（2026-12-29）
- [x] バージョンを 0.2.0 にする（2026-12-29）
- [ ] nuget.org に Trusted Publishing のポリシーを、GitHub に環境 `nuget` と変数 `NUGET_USER` を作る
- [ ] タグ `v0.2.0` を push し、nuget.org から入れて動くことを確かめる

## TODO: MySQL と SQLite に入れる SQL を用意する（2027-01-02）

### 背景

- `docs/sql/` には PostgreSQL 用の SQL しかなく、MySQL と SQLite は `docs/database.md` で取り込みのコマンド名に触れているだけだった。

### 方針

- PostgreSQL 用と同じ 4 つのファイル（テーブル作成・全件投入・差分反映・差分の全行の記録）を、同じ列名で用意する。
- どちらも空の項目が空文字列になるので、一時テーブルに取り込んでから NULL に直して移す。

### 対応内容

- [x] `docs/sql/` に `mysql_*.sql` と `sqlite_*.sql` を追加し、`docs/database.md` に使い方を書く（2027-01-02）
  - MySQL 8.0 と SQLite 3.45 で、全国の全件 5,871,216 法人を入れて中身が CSV と一致することを確認。取り込みは MySQL 約 2 分、SQLite 約 30 秒
  - 埼玉の全件 7 行に diff_20261208 を反映して 1,991 法人になること（PostgreSQL と同じ）、2 回反映しても変わらないことを確認
  - CSV が空のとき、全件投入はエラーで止まり、元のデータが残る
- [x] PostgreSQL 用の全件投入も、CSV が空のときはエラーで止まり、元のデータが残るようにする（2027-01-02）
  - 以前はエラーにならず `corporations` が空になっていた。PostgreSQL 16 で、空の CSV とヘッダーだけの CSV の両方で元のデータが残ることを確認

## TODO: 残っている検討項目

- [ ] Shift_JIS 版で置き換えられた文字の扱いを決める（Unicode 版を使うよう README で案内しているだけ）
- [ ] 差分ファイルを日付順に自動で DB に当てる同期の仕組み（インターフェースを決めて実装は利用者）を検討する

## 今後の候補（未着手・やるかは未定）

- Python 版を PyPI（`houjin-bangou`）へ公開する。今は GitHub Releases への添付だけ。依存する `ja-entity-name` を先に PyPI へ公開する必要がある
