# テストデータ

C# 版（`dotnet/`）と Python 版（`python/`）のテスト、および出力の比較（`scripts/compare_with_csharp.sh`）で共有します。

直下にある XML は、Web-API 機能解説書 Ver.4.0 の項目定義（要素名・順序・コード値）をもとに手で作ったサンプルです。
実際の API 応答をそのまま保存したものではありません。法人の内容（名称・所在地など）は架空です。
2026-12-25 に、要素と順序が実際の応答と一致することを確認しました。

## 出典

`bulk/`（`signed/` を除く）と `api/` には、国税庁が公表している法人の情報が入っています。国税庁法人番号公表サイトの[利用規約](https://www.houjin-bangou.nta.go.jp/riyokiyaku/)に従って利用しており、このリポジトリの MIT ライセンスの対象ではありません。

- `bulk/saitama_all_*`: 国税庁法人番号公表サイト（国税庁）（<https://www.houjin-bangou.nta.go.jp/download/zenken/>）を加工して作成
- `bulk/diff_*`: 国税庁法人番号公表サイト（国税庁）（<https://www.houjin-bangou.nta.go.jp/download/sabun/>）を加工して作成
- `api/`: 国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、内容は国税庁によって保証されたものではない。`diff_page1_excerpt.xml` は抜粋に加工している

内容は取得した時点のもので、今の登録内容とは違うことがあります。最新の情報は[国税庁法人番号公表サイト](https://www.houjin-bangou.nta.go.jp/)で確認してください。

## bulk/

`saitama_all_*` は、埼玉県の全件データ（2026-11-30 時点）の先頭数行の抜粋です。

- `saitama_all_utf8_head.csv`: Unicode 版 CSV（UTF-8・BOM なし・LF）。先頭 5 行と、Ⅱ・𣳾 を含む行
- `saitama_all_sjis_head.csv`: Shift_JIS 版 CSV（CP932・CRLF）。先頭 5 行と、𣳾 が「泰」に置き換わった行
- `saitama_all_xml_head.xml`: XML 版の先頭 2 件（閉じタグを補った）

`diff_*` は、2026-12-08 の差分データから 8 行を抜き出したものです。同じ法人の履歴 5 行を含みます。

- `diff_utf8_excerpt.csv`: Unicode 版 CSV
- `diff_sjis_excerpt.csv`: Shift_JIS 版 CSV
- `diff_xml_excerpt.xml`: XML 版

`signed/` は、署名の確認をテストするためのファイルです。国税庁のデータは入っていません。`scripts/make_signed_testdata.py` で作り直せます。

- `diff_20261208.zip`: 差分データの形式（Unicode 版 CSV と `.asc`）に合わせて作った、架空の法人 300 行。テスト専用の鍵で署名しているので、`houjin check --verify` では「国税庁の鍵による署名ではありません」になる
- `test_key.asc`: その公開鍵。秘密鍵は残していない

## download/

`download/` は、法人番号公表サイトのダウンロードページ（2026-12-26 時点）の構造に合わせて手で作った短い HTML です。
リンクの数を減らし、フォームのトークンはダミーにしています。ファイルの番号と大きさも、一部は実際の値ではありません。

## api/

`api/` は、2026-12-25 に実際の Web-API（Ver.4）から取得した応答です（アプリケーションID は含みません）。

- `num.xml`: `/num` で国税庁を取得した応答
- `num_not_found.xml`: 該当のない法人番号を指定した応答（0 件）
- `diff_page1_excerpt.xml`: `/diff`（2026-12-08、2 分割の 1 番目）のうち 1 法人の履歴 3 件の抜粋（ヘッダーの件数は元のまま）
- `error_400_multiple.csv`: 条件に誤りが 3 つあるときのエラー応答（HTTP 400）

## match/

`match/` は、`houjin match` のテスト用に手で作ったデータです。法人・住所・法人番号はすべて架空です。

- `00_zenkoku_all_20261130.csv`・`diff_20261201.csv`: 一括ファイルと同じ形式の全件と差分
- `list.csv`: 会社名と住所の一覧
- `expected.csv`: 上の 3 つを渡したときの出力（`-f csv`）
