# テストデータ

C# 版（`dotnet/`）と Python 版（`python/`）のテスト、および出力の比較（`scripts/compare_with_csharp.sh`）で共有します。

直下にある XML は、Web-API 機能解説書 Ver.4.0 の項目定義（要素名・順序・コード値）をもとに手で作ったサンプルです。
実際の API 応答をそのまま保存したものではありません。法人の内容（名称・所在地など）は架空です。
2026-12-25 に、要素と順序が実際の応答と一致することを確認しました。

## bulk/

`bulk/` は、法人番号公表サイトからダウンロードした一括ファイル（埼玉県 全件データ、2026-11-30 時点）の先頭数行の抜粋です（公開データ）。

- `saitama_all_utf8_head.csv`: Unicode 版 CSV（UTF-8・BOM なし・LF）。先頭 5 行と、Ⅱ・𣳾 を含む行
- `saitama_all_sjis_head.csv`: Shift_JIS 版 CSV（CP932・CRLF）。先頭 5 行と、𣳾 が「泰」に置き換わった行
- `saitama_all_xml_head.xml`: XML 版の先頭 2 件（閉じタグを補った）

## api/

`api/` は、2026-12-25 に実際の Web-API（Ver.4）から取得した応答です（公開データ。アプリケーションID は含みません）。

- `num.xml`: `/num` で国税庁を取得した応答
- `num_not_found.xml`: 該当のない法人番号を指定した応答（0 件）
- `diff_page1_excerpt.xml`: `/diff`（2026-12-08、2 分割の 1 番目）のうち 1 法人の履歴 3 件の抜粋（ヘッダーの件数は元のまま）
- `error_400_multiple.csv`: 条件に誤りが 3 つあるときのエラー応答（HTTP 400）
