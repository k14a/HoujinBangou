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
- [x] Web-API クライアント（`HoujinBangouClient` 相当）を移す（2026-12-15）
  - 同期版 `HoujinBangouClient` と非同期版 `AsyncHoujinBangouClient`（どちらも httpx）。分割応答は `iter_diff` / `iter_name` でたどる
  - URL の組み立て（空白は `%20`、パラメータの順番）、エラー本文の解析（「コード,メッセージ」、UTF-8 → cp932）は C# 版と同じ
  - `repr()` や例外にアプリケーションID を出さない
- [x] CLI（`num`・`diff`・`name`・`convert`・`file`）を移す（2026-12-15）。オプション名・終了コード・出力は C# 版とそろえた
- [x] C# 版のクライアント・CLI のテストを移した（全 101 件）
- [x] C# 版と出力が一致するかを確かめるスクリプト `scripts/compare_with_csharp.sh` を追加（2026-12-15）
  - `convert`・`file`（絞り込み含む）で、CSV はバイト単位、JSON は内容が一致した。27 万行の CSV でも一致
  - JSON は C# 版が一部の文字（`&` `"` や JIS 第一・第二水準外の文字など）を `\uXXXX` にエスケープするため、バイト単位では一致しない（内容は同じ）
  - 27 万行（74 MB）の CSV を CSV に書き出すのに約 5 秒（C# 版は約 1.6 秒）
- [x] C# 版の「差分ファイル対応」（`houjin file --latest-only`、差分ファイルの抜粋テストデータ）を移す（2026-12-15）
  - 実物の差分 3 種（Unicode / Shift_JIS / XML）と `--latest-only` で、C# 版と出力が一致
  - 全国版 XML の zip（586 万件、中に XML 6 つ）を CSV にした結果も C# 版とバイト単位で一致。約 8 分・最大 26 MB（C# 版は約 76 秒・最大 290 MB）
- [x] C# 版の「DB への反映」（`CorporationChanges` → `group_changes` / `CorporationChange`、`docs/database.md`・`docs/sql/`）を移す（2026-12-15）
  - 実物の差分 3 種で 1,984 法人・過去情報 218 行・複数行の法人 154 にまとまることを確認（C# 版で確認した数と同じ）
  - Python 版の CLI の CSV でも docs/sql の手順で PostgreSQL 16 に入ることを確認
- [x] C# 版の「差分がそろっているかの確認」（`houjin check`、祝日・提供日の計算、中身の確認）を移す（2026-12-15）
  - `bulk_files.py`（`get_holidays`・`diff_provided_dates`・`BulkFileName`・`check_diff_coverage`・`verify_bulk_file`）と `check_command.py`
  - 祝日は 2022〜2099 年で `jpholiday` と一致することをテストで確認（dev 依存に `jpholiday` を追加）
  - `houjin check` の出力は C# 版とバイト単位で一致（実物の差分 3 種の `--verify` を含む）。`scripts/compare_with_csharp.sh` に追加
- [x] C# 版の PGP 署名の検証（`BulkFileSignature` → `signature.py`）を移す（2026-12-15）
  - 標準ライブラリだけで実装（hashlib と整数演算で RSA PKCS#1 v1.5 を確かめる）。テスト用に実物の差分 zip を `tests/data/bulk/signed/` に置いた
  - `houjin check --verify` の出力は、正しい署名・書き換えたデータ・壊れた署名ファイルのどれでも C# 版とバイト単位で一致
- [ ] C# 版との比較を CI で自動化する（C# 版のリポジトリが private なので、読み取り用のトークンが要る）
- [x] C# 版の TODO.md の「実 API で確認」の結果を反映する（2026-12-25）
  - 実際の API で `/num`・`/name`（前方一致・部分一致）・`/diff`（2 分割、2,186 件）を実行し、C# 版と CSV がバイト単位で一致した
  - HTTP 400 の本文に複数のエラーが入る場合に対応した（`HoujinBangouApiError.errors`）。`error_code`・`api_message` は最初のもの
  - CLI は最初の 1 件を取れてから書き始める（エラーのときに途中までの出力をしない、`-o` の既存ファイルを空にしない）
  - 実際の応答を `tests/data/api/` に置き、テストを追加した
- [x] C# 版の「一覧ファイルからまとめて取得」（`num`・`file` の `--list` / `--column`、`-f tsv`）を移す（2026-12-25）
  - `number_list.py`。上限（1,000 件）と案内・注意の文言は C# 版と同じ。`scripts/compare_with_csharp.sh` に追加し、標準エラーも含めてバイト単位で一致
  - 全国版の全件データ（Unicode 版、586 万件）から 5,000 件を抜き出した結果も C# 版とバイト単位で一致。約 81 秒（C# 版は約 12 秒）
- [x] `num --list` を実際の API で確認する（2026-12-25）。15 行の一覧（実在 12・実在しない番号 1・不正 1・重複 1）で 12 件すべて取れ、一覧の順に並び、C# 版と Python 版の出力が一致
- [x] C# 版の一覧ファイルの雛形を作る `houjin template` を移す（2026-12-25）。できるファイルと表示は C# 版とバイト単位で一致
