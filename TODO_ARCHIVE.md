# TODO アーカイブ

完了済みの TODO を TODO.md から移動したもの。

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
