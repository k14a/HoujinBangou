# TODO

C# 版と Python 版の両方の作業をここで管理する。完了済みの TODO は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) に移動する。

## TODO: リポジトリを public にする（2026-12-26）

### 背景

- GitHub リポジトリを private から public にする。NuGet と PyPI への公開は含めない。

### 対応内容

- [x] 公開して困るものがないか調べる（2026-12-26）
  - 全履歴・PR の本文・Actions の全 50 回のログ・v0.1.0 の配布物を検索し、アプリケーションID と手元のパスは見つからなかった
- [x] 公開前にファイルを直す（2026-12-26）
  - `testdata/README.md` に国税庁のデータの出典を書き、README の「非公開」の記述を直した
  - CONTRIBUTING.md と SECURITY.md を追加し、CI の権限を読み取りだけにした
- [x] 署名のテストに使う差分 zip を、国税庁の実物から架空のデータに替える（2026-12-26、k14a の判断）
  - 実物には個人名を含む会社名があったため。テスト専用の鍵で署名し、テストのときだけその鍵を使う
  - 実物の署名の確認は自動テストから外れたので、署名の処理を変えたときは、ダウンロードしたファイルに `houjin check --verify` を実行して確かめる
- [ ] リポジトリに topics を付ける
- [ ] public にする
- [ ] develop のブランチ保護と、脆弱性の非公開の報告（Private vulnerability reporting）を有効にする

## TODO: 残っている検討項目

- [ ] Shift_JIS 版で置き換えられた文字の扱いを決める（Unicode 版を使うよう README で案内しているだけ）
- [ ] 差分ファイルを日付順に自動で DB に当てる同期の仕組み（インターフェースを決めて実装は利用者）を検討する

## 今後の候補（未着手・やるかは未定）

- NuGet（`HoujinBangou`、`HoujinBangou.Cli`）と PyPI（`houjin-bangou`）へ公開する。今は GitHub Releases への添付だけ
