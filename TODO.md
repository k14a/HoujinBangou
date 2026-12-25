# TODO

C# 版と Python 版の両方の作業をここで管理する。完了済みの TODO は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) に移動する。

## TODO: C# 版と Python 版を 1 つのリポジトリにまとめる（2026-12-25）

### 背景

- C# 版（k14a/HoujinBangou）と Python 版（k14a/houjin-bangou-py）は別のリポジトリで、変更のたびに PR が 2 つ必要だった。
- テストデータ・SQL・説明が二重になっていた。C# 版が private のため、出力の比較を CI で自動化できていなかった。

### 方針

- HoujinBangou を `dotnet/` と `python/` に分け、Python 版の `develop` を履歴ごと取り込む。
- テストデータ（`testdata/`）、`docs/`、TODO、共通の説明（README）は 1 か所にまとめる。
- 変更はまず C# 版で行い、同じ PR で Python 版へ移植する。
- リリースのタグは `dotnet-v1.0.0`・`python-v1.0.0` のように分ける。

### 対応内容

- [x] C# 版を `dotnet/` に移す（2026-12-25）
- [x] Python 版を履歴ごと `python/` に取り込む（2026-12-25、houjin-bangou-py の 1df9833）
- [x] テストデータ・`docs/`・TODO・README をまとめる（2026-12-25）。両版のテストデータと SQL は、まとめる前に同じ内容だったことを確認した
- [x] CI を両版のテストと、`scripts/compare_with_csharp.sh` による出力の比較にする（2026-12-25）
- [ ] この変更をマージしたあと、k14a/houjin-bangou-py を読み取り専用（アーカイブ）にする

## TODO: 残っている検討項目

- [ ] `/diff` の期間上限（50 日）をクライアント側でも検証するか決める。上限の値は公式資料と実際の API（コード 031）で確認済み
- [ ] Web-API の `/diff` の件数と、差分ファイルの行数を突き合わせる
- [ ] Shift_JIS 版で置き換えられた文字の扱いを決める（Unicode 版を使うよう README で案内しているだけ）
- [ ] ダウンロードの自動化を検討する（クラウド環境からは国税庁のサイトに直接つながらないため、手元の Mac で試す）
  - あわせて、差分ファイルを日付順に自動で DB に当てる同期の仕組み（インターフェースを決めて実装は利用者）を検討する

## 今後の候補（未着手・やるかは未定）

- NuGet（`HoujinBangou`、`HoujinBangou.Cli`）と PyPI（`houjin-bangou`）へ公開する。現時点ではリポジトリは private のまま
