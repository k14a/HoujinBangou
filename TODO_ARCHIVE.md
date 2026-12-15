# TODO アーカイブ

完了済みの TODO を TODO.md から移動したもの。

## TODO: 一括ファイルをデータベースに反映できるようにする（2026-12-15）

### 背景

- 差分ファイルには過去情報の行が入り、同じ法人が複数行出るため、DB に反映するときに「どの行で上書きするか」を決める必要がある。
- 使う DB は利用者ごとに違う。

### 方針

- ライブラリは DB に依存させない。差分の行を法人ごとに「最新の 1 行＋過去情報の行」にまとめるところまでを受け持ち、書き込みは利用者に任せる。
- 件数が多い全件ファイルの投入は、CLI の CSV を DB の一括取り込みに流す手順と SQL 例を用意する。
- 差分ファイルを日付順に自動で当てる同期の仕組み（インターフェースを決めて実装は利用者）は、ダウンロードの自動化をやるときに検討する。

### 対応内容

- [x] `CorporationChanges.GroupAsync` / `Group` と `CorporationChange`（`Latest`・`History`・`Rows`）を追加する（2026-12-15）
  - 同じ法人の行が続けて並ぶ前提で前から順にまとめる。前提が崩れていたら `FormatException`
  - 実物の差分 diff_20261208 で、同じ法人の行は必ず続けて並び、最新の行は各法人ちょうど 1 行で最後にあることを確認（1,984 法人）
  - 過去情報の行は全履歴とは限らない（複数行の 154 法人のうち 15 法人は処理区分 12 から始まる）。差分だけで全履歴は組み立てない
- [x] `docs/database.md` と `docs/sql/`（PostgreSQL のテーブル作成・全件投入・差分反映・差分の全行の記録）を追加する（2026-12-15）
  - PostgreSQL 16 で、テスト用の全件 7 行に実物の差分を反映して 1,991 法人になること、同じ差分を 2 回反映しても変わらないことを確認

## TODO: CI がデフォルトブランチ `develop` への push で動かない（2026-12-15）

### 背景

- `.github/workflows/ci.yml` は `push: branches: [main]` になっていたが、このリポジトリのデフォルトブランチは `develop`（`main` はまだない）。
- PR では動くが、`develop` へのマージ後には動かなかった。

### 対応内容

- [x] CI の `push` 対象を `[develop, main]` にする（2026-12-15）。`main` は今後リリース用に作る場合に備えて残した。

## TODO: C# クライアントライブラリと CLI の初版（2026-12-15、PR #1）

### 対応内容

- [x] ソリューション構成を作る（`HoujinBangou.slnx`、`src/HoujinBangou`（net8.0;net10.0）、`src/HoujinBangou.Cli`（dotnet tool、コマンド `houjin`）、
  `tests/HoujinBangou.Tests`（xUnit）、`global.json` で SDK 10.0）
- [x] `/num`・`/diff`・`/name` を実装し、応答 XML（type=12）を `Corporation` に変換する
- [x] 2,000 件ごとの分割応答を `IAsyncEnumerable<Corporation>` でたどって全件取得する
- [x] API のエラーを `HoujinBangouApiException` で返す（例外メッセージにアプリケーションID を含めない）
- [x] CLI で JSON / CSV に出力する（`--bom`、`--all`、`--divide`、`--interval`、`convert`）
- [x] アプリケーションID は環境変数 `HOUJIN_BANGOU_APP_ID` で渡す。`.env` は `.gitignore` で除外し、`.env.example` はコミットする
- [x] LICENSE（MIT、著作権者 k14a）、README、CI（GitHub Actions）を追加する

### 実装結果

- テストは手作りのサンプル XML と差し替えた `HttpMessageHandler` で行い、実際の API にはアクセスしていない。
- 推測で実装した点が残っている。アプリケーションID の発行後に確認する（TODO.md）。
