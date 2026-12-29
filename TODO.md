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

## TODO: 残っている検討項目

- [ ] Shift_JIS 版で置き換えられた文字の扱いを決める（Unicode 版を使うよう README で案内しているだけ）
- [ ] 差分ファイルを日付順に自動で DB に当てる同期の仕組み（インターフェースを決めて実装は利用者）を検討する

## 今後の候補（未着手・やるかは未定）

- Python 版を PyPI（`houjin-bangou`）へ公開する。今は GitHub Releases への添付だけ。依存する `ja-entity-name` を先に PyPI へ公開する必要がある
