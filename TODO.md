# TODO

C# 版と Python 版の両方の作業をここで管理する。完了済みの TODO は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) に移動する。

## TODO: 残っている検討項目

- [ ] Web-API の `/diff` の件数と、差分ファイルの行数を突き合わせる
- [ ] Shift_JIS 版で置き換えられた文字の扱いを決める（Unicode 版を使うよう README で案内しているだけ）
- [ ] ダウンロードの自動化を検討する（クラウド環境からは国税庁のサイトに直接つながらないため、手元の Mac で試す）
  - あわせて、差分ファイルを日付順に自動で DB に当てる同期の仕組み（インターフェースを決めて実装は利用者）を検討する

## 今後の候補（未着手・やるかは未定）

- NuGet（`HoujinBangou`、`HoujinBangou.Cli`）と PyPI（`houjin-bangou`）へ公開する。現時点ではリポジトリは private のまま
