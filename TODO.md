# TODO: C# 版 HoujinBangou を Python に移植する（2026-12-15）

完了済みの TODO は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) に移動する。

## 背景

- C# 版（[k14a/HoujinBangou](https://github.com/k14a/HoujinBangou)）でライブラリと CLI を作った。Python からも使えるようにする。
- C# 版を正とし、同じ入力から同じ出力（JSON / CSV）が出ることをテストで確かめながら移す。

## 方針

- パッケージ名 `houjin-bangou`（PyPI で未使用を確認、2026-12-15）、import 名 `houjin_bangou`、CLI のコマンド名は C# 版と同じ `houjin`。
- Python 3.10 以降。HTTP は `httpx`（同期・非同期の両方）、XML は `xml.etree.ElementTree.iterparse`、CSV は `csv`、zip は `zipfile`、CLI は `argparse`。
- C# 版との対応:
  - `Corporation`（record）→ `dataclass(frozen=True)`。属性名は XML 要素名の snake_case。`to_dict()` は C# 版の JSON と同じ camelCase キー
  - `IAsyncEnumerable<Corporation>` → ジェネレーター（同期）と非同期ジェネレーター
  - `CodeTables` → `houjin_bangou.codes`、`CorporateNumber` → `houjin_bangou.corporate_number`
- テストデータは C# 版の `TestData` を `tests/data/` にそのまま写して使う。

## 対応内容

- [x] 雛形（pyproject・CI・.gitignore・README）を作る（2026-12-15）
- [x] 土台を移す: `Corporation`、コード表と `get_category`、法人番号のチェックデジット（2026-12-15）
- [x] XML の解析（Web-API 応答。`CorporationXmlParser` 相当）を `xml_parser.parse_response` として移す（2026-12-15）
  - DTD・外部実体は `defusedxml` で拒否する（C# 版の `DtdProcessing.Prohibit` に合わせて `forbid_dtd=True`）
- [x] 一括ファイルの読み込み（`CorporationFile` 相当）を `bulk_file.read_file` / `read_csv` / `read_xml` として移す（2026-12-15）
  - CSV は標準の `csv`、XML は `iterparse` で 1 件ずつ読み、読み終えた要素は捨てる。文字コード判定は C# 版と同じ（先頭 64KB が UTF-8 として正しいか）
  - C# 版のテストをすべて移した（57 件）。`tests/data` の 4 ファイルを両方で読み、C# 版 `houjin file` の JSON と `to_dict()` の結果が一致することを確認した
  - 27 万行（74 MB）の CSV を読み切るのに約 3.3 秒（C# 版は書き出し込みで約 1.6 秒）
- [ ] Web-API クライアント（`/num`・`/diff`・`/name`、分割応答の全件取得、エラー処理。`HoujinBangouClient` 相当）
- [ ] CLI（`num`・`diff`・`name`・`convert`・`file`、JSON / CSV 出力。オプション名と出力は C# 版とそろえる）
- [ ] C# 版と出力が一致するかを CI で比べる（同じ `tests/data` を両方の `houjin` に通して差分を取る）
- [ ] C# 版の TODO.md の「実 API で確認」の結果を反映する（アプリケーションID 発行後）
