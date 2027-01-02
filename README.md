# HoujinBangou

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルを扱うライブラリと CLI です。C# 版と Python 版があります。
Client libraries (.NET / Python) and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のライブラリです。国税庁とは関係ありません。

| | C# 版 | Python 版 |
| --- | --- | --- |
| 使い方（ライブラリ） | [dotnet/README.md](dotnet/README.md) | [python/README.md](python/README.md) |
| パッケージ名 | [`HoujinBangou`](https://www.nuget.org/packages/HoujinBangou)、CLI は [`HoujinBangou.Cli`](https://www.nuget.org/packages/HoujinBangou.Cli) | `houjin-bangou`（PyPI には未公開） |
| 対象 | .NET 10 以降 | Python 3.11 以降 |

- 3 つの機能すべてに対応: 法人番号指定 (`/num`)、取得期間指定 (`/diff`)、法人名指定 (`/name`)
- 2,000 件ごとの分割応答を自動でたどって全件取得
- CLI `houjin` で JSON / CSV / TSV に出力
- 法人番号の一覧ファイル（CSV / TSV / JSON）から、Web-API でも一括ファイルでもまとめて取得
- 会社名と住所の一覧から、一括ファイルを使って法人番号を探す
- 一括ファイル（全件・差分データ）のダウンロードと読み込み、差分の抜け・PGP 署名の確認

CLI の使い方と、両版に共通の説明はこのページにまとめています。

## アプリケーションID

Web-API の利用には、国税庁へ届け出て発行される**アプリケーションID**が必要です。
ID はソースコードや設定ファイルに書かず、環境変数 `HOUJIN_BANGOU_APP_ID` などで渡してください（利用規約で第三者への開示が禁じられています）。

```sh
export HOUJIN_BANGOU_APP_ID=xxxxxxxxxxxxx
```

`.env` ファイルで管理する場合は、`.env.example` を `.env` にコピーして値を入れ、シェルに読み込んでください（`set -a; . ./.env; set +a`）。
`.env` は `.gitignore` で除外されています。CLI・ライブラリは `.env` を自動では読みません。

## CLI の使い方

C# 版は nuget.org から、Python 版は [Releases](https://github.com/k14a/HoujinBangou/releases) から入れられます。C# 版と Python 版のどちらを入れても、コマンド名（`houjin`）・オプション・出力は同じです。入れ方は [dotnet/README.md](dotnet/README.md) と [python/README.md](python/README.md) を見てください。

```sh
houjin num 7000012050002 5111101000006            # JSON で出力
houjin num 7000012050002 --history -f csv -o out.csv --bom
houjin num --list customers.csv --column 法人番号 -f csv -o result.csv   # 一覧ファイルからまとめて取得
houjin diff --from 2026-12-01 --to 2026-12-14 --address 13 --all -f csv
houjin name "サンプル" --mode partial --exclude-closed
houjin convert response.xml -f csv                # 保存済みの応答XMLを変換（ID不要）
houjin download ~/houjin-data                    # 一括ファイルをダウンロードする（ID不要）
houjin file 13_tokyo_all_20261130.zip -f csv     # 一括ファイルを読む（ID不要）
houjin match 00_zenkoku_all_20261130.zip --list names.csv -f csv   # 会社名の一覧から法人番号を探す（ID不要）
houjin --help
```

| オプション | 内容 |
| --- | --- |
| `-f, --format json\|csv\|tsv` | 出力形式（既定 json）。CSV / TSV の列名は API の XML 要素名と同じ |
| `-o, --output <path>` | ファイルに出力（UTF-8） |
| `--bom` | UTF-8 BOM を付ける（Excel 向け） |
| `--list <path>` | 法人番号の一覧ファイル（`num` と `file`）、会社名の一覧ファイル（`match`） |
| `--column <name>` | 一覧ファイルの法人番号の列名 |
| `--all` | `/diff` `/name` の分割応答をすべて取得 |
| `--divide <n>` | 分割番号を指定して 1 ファイル分だけ取得 |
| `--interval <ms>` | 連続して取得するときの間隔（既定 1000） |

`num` は 11 件以上の法人番号を渡すと 10 件ずつに分けて取得します。一度に取得できるのは 1,000 件までです。

接続の失敗・切断・タイムアウトと HTTP 5xx のときは、2 秒・4 秒・8 秒と間隔を延ばして 3 回まで再試行し、そのたびに標準エラーに表示します。
アクセス制限（HTTP 403）は、短時間の大量アクセスで起きるため再試行しません。時間をおいてからやり直してください。

終了コード: 0 成功 / 1 API・通信・ファイル形式のエラー / 2 引数の誤り / 3 アプリケーションID未設定

### 一覧ファイルからまとめて取得する

取引先リストなどの法人番号を、`--list` でまとめて取得できます。

```sh
houjin num --list customers.csv --column 法人番号 -f csv -o result.csv           # Web-API（1,000 件まで）
houjin file 00_zenkoku_all_20261130.zip --list customers.csv -f csv -o result.csv  # 全件データ（件数の上限なし、ID不要）
```

一覧ファイルの雛形は `houjin template` で作れます。

```sh
houjin template customers.csv   # 見出しと記入例の入った雛形を作る（.csv / .tsv / .json、ID不要）
```

- 雛形の列は `法人番号` と `取引先名`（控え。取得には使いません）です。列は自由に増やせます。既存のファイルは `--force` がなければ上書きしません。
- Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください。そのままだと `7.00001E+12` のように保存され、番号が失われます
  （読み込むときに「正しくない値」として知らせます）。
- 一覧ファイルの形式は拡張子（`.csv` / `.tsv` / `.json`）で決めます。文字コードは UTF-8・Shift_JIS・UTF-16（BOM 付き）を自動判定します。
- `--column` は法人番号の列名（JSON ではキー）です。省略すると `corporateNumber` か `法人番号` の列を使います。
  法人番号だけが 1 列に並ぶ CSV / TSV と、法人番号の配列の JSON（`["7000012050002", …]`）は、列名なしで読めます。
- 正しくない値（桁数・チェックデジット）と見つからなかった法人番号は行番号と一緒に、空欄と重複は件数だけを標準エラーに出力します（終了コードは 0）。
- `num --list` は重複を除いて 1,000 件を超えると、API を呼ばずに全件データ（zip）の利用を案内して終わります（終了コード 2）。
  1,000 件は API の 100 回分で、既定の間隔では約 2 分です。短時間の大量アクセスは利用規約（第9条）で禁止されていて、
  アクセス数が多いと制限される（HTTP 403）ため、独自に決めた値です。
- 全国版の全件データ（Unicode 版、586 万件）から 5,000 件を抜き出すのにC# 版で約 12 秒、Python 版で約 81 秒でした（クラウド環境）。
- 出力の順は、`num --list` では一覧ファイルの順、`file --list` では一括ファイルの順です。
- 全件データは前月末時点の内容で、変更履歴は入っていません。`file` に全件と差分を並べて指定すると、同じ法人が複数行出ることがあります。

### 会社名の一覧から法人番号を探す

法人番号の分からない取引先リストから、`houjin match` で法人番号を探せます。ダウンロードした全件データを使うので、アプリケーションID は不要です。

```sh
houjin template names.csv --names                 # 一覧ファイルの雛形（会社名・住所）を作る
houjin match 00_zenkoku_all_20261130.zip --list names.csv -f csv -o result.csv --bom
houjin match 00_zenkoku_all_20261130.zip diff_*.zip --list names.csv -f csv   # 差分も反映した最新の状態で探す
```

会社ごとに結果（`result`）と理由（`reason`）、候補の法人を出力します。CSV / TSV では候補 1 件が 1 行です。`row` は一覧ファイルの行番号（JSON では何件目か）です。

| 結果 | 意味 |
| --- | --- |
| 決定 | 住所の市区町村に、同じ名前の営業中の法人が 1 件だけある（複数あれば町名・番地で 1 件に絞れた） |
| 要確認 | 候補はあるが 1 件に決められない。理由は「住所がない」「住所の市区町村が分からない」「住所が違う」「表記か法人格が違う」「閉鎖した法人」「候補が複数」のどれか |
| 該当なし | 同じ名前の法人がない |

- 会社名は [JaEntityName](https://github.com/k14a/JaEntityName) でそろえて比べます。「(株)」と「株式会社」、前株と後株、全角と半角、記号や長音の有無、新字体と旧字体の違いは同じ名前とみなします。
  英字の大文字と小文字、ひらがなとカタカナ、「嶋」と「島」、法人格の違いは「要確認」にします。
- 住所は市区町村まで必要です。都道府県名・郡名・郵便番号の有無、「ヶ」と「ケ」、「1丁目2番3号」と「1-2-3」の違いはそろえて比べます。
  会社名だけでは、同じ名前の別会社と区別できないため、候補が 1 件でも「決定」にしません。
- 会社名の列は `name`・`会社名`・`商号`・`名称`・`法人名`・`企業名`・`取引先名` など、住所の列は `address`・`住所`・`所在地`・`本社所在地` を自動で使います。違う列名は `--name-column` と `--address-column` で指定します。
- 候補は 1 社につき 10 件まで出力します（`--max-candidates` で変更）。全部で何件あるかは `candidateCount` に出ます。
- 旧社名では見つかりません（全件データには最新の会社名しか入っていないため）。移転した会社は、一覧の住所が古いと「住所が違う」になります。
- 「決定」も登記の情報との一致を見ているだけです。移転した会社と同じ名前の別会社が、元の市区町村にある場合などは間違えることがあるので、大事な用途では確かめてから使ってください。
- 全国版の全件データ（Unicode 版、2026-11-30）から営業中の会社 19,872 社を選び、会社名を「(株)」などの略記、住所を「1-2-3」形式に変えた一覧で試すと、99.9% が正しく「決定」になりました（住所が市区町村までなら 97.0%）。別の会社に決まったものはありませんでした。
  時間は C# 版で約 30 秒、Python 版で約 2 分半でした（クラウド環境）。

住所を町名・丁目・番地に分けて扱いたいときは、同じ作者の [JaAddress](https://github.com/k14a/JaAddress)（.NET / Python）があります。`houjin match` では使っていません。

## 一括ファイル（全件・差分データ）を読む

法人番号公表サイトからダウンロードできる都道府県ごとの全件データ・差分データ（zip）を、アプリケーションID なしで読めます。
zip のまま、または展開した CSV / XML を指定します。CSV は **Unicode 版**を使ってください（Shift_JIS 版は JIS 第一・第二水準にない文字が置き換えられています）。

```sh
houjin file 11_saitama_all_20261130.zip --kind 03 --exclude-closed -f csv -o saitama.csv
houjin file 11_saitama_all_20261130_01.zip 11_saitama_all_20261130_02.zip --address 11201 --name 工業
houjin file diff_20261208.zip --latest-only -f csv -o diff.csv
```

- 読む前に、指定したファイルが一括ファイルかを確かめます。別の CSV・Excel・Web ページ・法人番号の一覧ファイルなどを指定したときは、何が違うかと正しい指定方法を表示して止まります（終了コード 1）。
  複数のファイルを指定したときも、先にすべての先頭だけを調べます。Excel などで保存し直した CSV は、法人番号や日付が変わるため読めません。
- 途中で切れたファイルや壊れたファイルは、読めない行に着いたところで止まり、「出力は途中まで」と表示します。CSV がちょうど行の区切りで切れていると、読むだけでは分かりません。`houjin check --verify` で署名を確かめてください。
- zip は展開せずにそのまま読みます。zip の中に XML が複数ある場合（全国版は `_01`〜`_06`）は名前の順に続けて読みます。
- 1 件ずつ読むので、全件ファイル（全国版は展開すると XML 6.5 GB / CSV 1.27 GB）でもメモリに全部は載せません。全国版 XML の zip（586 万件）を CSV に変換してC# 版で約 76 秒・最大 290 MB、Python 版で約 8 分・最大 26 MB でした（クラウド環境）。
- CSV の文字コードは自動判定します（`--encoding utf8|sjis` で指定も可）。
- 絞り込み: `--address`（都道府県 2 桁 / 市区町村 5 桁）、`--kind`（01〜04）、`--name`（部分一致）、`--exclude-closed`、`--exclude-hihyoji`、`--latest-only`
- 差分ファイル（`diff_yyyyMMdd.zip`）には、訂正があった法人の過去情報（`latest` が 0 の行）がまとめて入り、同じ法人番号が複数行出ます。
  同じ法人の行は `changeDate` の順に並び、最後の行が最新です。法人ごとに最新の 1 行だけが欲しいときは `--latest-only`を指定してください。
  ライブラリの `CorporationChanges.GroupAsync`（Python 版は `group_changes`）を使うと、差分の行を法人ごとに「最新の 1 行」と「過去情報の行」にまとめられます。
- データベースへの入れ方（PostgreSQL・MySQL・SQLite の SQL つき）は [docs/database.md](docs/database.md) を参照してください。

### ダウンロードする

`houjin download` は、フォルダの中を見て、最新にするのに足りないファイルだけを法人番号公表サイトからダウンロードします。アプリケーションID は不要です。

```sh
houjin download ~/houjin-data                             # 全国の全件と、その後の差分。2 回目からは足りない差分だけ
houjin download ~/houjin-data --dry-run                   # 何をダウンロードするかの表示だけ
houjin download ~/houjin-data --area 11 --no-diff         # 埼玉県の最新の全件だけ
houjin download diffs/ --all-date 2026-11-30              # 全件は DB に反映済みで、差分だけが必要な場合
```

- 手元の全件ファイルに差分を足していけるあいだは、新しい全件ファイル（全国版は約 260 MB）が出てもダウンロードし直しません。新しい全件に切り替えるときは `--no-diff` を使います。
  続きの差分がもう提供されていないときは、自動で最新の全件からやり直します。
- 国税庁の PGP 署名を確かめてから保存します。失敗したときは、もう一度実行すると残りをダウンロードします。手元のファイルは、`--force` を付けなければ上書きしません。削除はしません。
- 1 日に何度実行しても、手元にあるファイルはダウンロードしません。`--force` を付けると、最新の全件とその後の差分をすべてダウンロードし直して上書きします。
  署名を確かめてから置き換えるので、途中で失敗しても元のファイルは残ります。差分だけを取り直すときは `--all-date` と一緒に指定してください。
- 見るのは指定したフォルダの直下だけです。
- 形式は `--type csv`（Unicode 版、既定）・`csv-sjis`・`xml`。形式が違ってもファイル名は同じなので、形式ごとにフォルダを分けてください（混ざっているとエラーになります）。
- 差分は提供日の 16 時頃に公開されます（遅れることもあります）。1 つずつ、既定で 1 秒空けてダウンロードします。
- サイトに一括ファイル用の API はなく、ダウンロードページのフォームを使っています。ページの作りが変わると、エラーを表示して止まります。
- ダウンロードしたデータを公開・加工して使うときは、[サイトの利用規約](https://www.houjin-bangou.nta.go.jp/riyokiyaku/)にある出典の記載が必要です。

### 差分ファイルがそろっているか調べる

全件ファイルは毎月末（休日なら直前の平日）に作られ、それ以降は差分ファイルが土日・祝日・12/29〜1/3 を除く毎日提供されます（提供日で数えて過去 40 日分まで。暦では約 2 か月）。
一括ファイルで最新にするには、最新の全件ファイルと、その翌日以降のすべての差分が必要です。`houjin check` で抜けを調べられます。

```sh
houjin check ~/Downloads/houjin            # フォルダの中を調べる
houjin check ~/Downloads/houjin --verify   # 中身（一連番号の抜け、更新年月日とファイル名の日付、PGP 署名）も調べる
houjin check ~/Downloads/houjin --api      # 差分ファイルを Web-API の /diff と突き合わせる（アプリケーションID が必要）
houjin check diffs/ --all-date 2026-11-30  # 全件ファイルを置いていない場合（DB に反映済みの全件の日付を指定）
```

```text
全件ファイル: 2026-11-30（00_zenkoku_all_20261130.zip）
確認した期間: 2026-12-01 〜 2026-12-14（差分の提供日 10 日）
差分ファイル: 1 日分が足りません: 2026-12-09
```

- 既定では、今日より前の最後の提供日までを調べます（今日の分はまだ出ていないことがあるため）。`--until` で変えられます。
- 全件ファイル（2026-11-30）には、その日の差分の内容まで含まれていました（更新年月日の最大が 2026-11-30）。
- `--verify` では、zip に入っている署名（.asc）が国税庁の公開鍵による正しい署名かも確かめます（外部ライブラリは使いません）。
  公開鍵は[法人番号公表サイトの「PGP公開鍵について」](https://www.houjin-bangou.nta.go.jp/pc/download/kokaikagi/index.html)に掲載されているもの（フィンガープリント `F410 9E82 1F0D E67C 4BA1 947C 4BCD 87A2 4D61 5230`）を埋め込んでいます。
  展開した CSV・XML は、同じフォルダに `.asc` があれば確かめ、なければ「署名なし」と表示します。全国版の全件（Unicode 版 CSV、586 万行）の確認は C# 版で約 13 秒、Python 版で約 74 秒でした。
- `--api` では、差分ファイルごとに同じ日の `/diff` を取得し、API の行がすべてファイルにあるかを調べます。1 日分につき 2 回ほど API を呼びます（間隔は `--interval`）。
  - 件数は一致しなくて構いません。ファイルができたあとに訂正が入った法人は、履歴の更新年月日がすべて新しい日付に変わり、元の日付の `/diff` から消えます。そのため、過去の日付ではファイルのほうが行が多くなります（2026-12-08 の分は、12-25 の時点で API 2,186 行、ファイル 2,202 行）。
  - API にあってファイルにない行があれば「NG」として法人番号を表示します。同じ行かどうかは、法人番号・処理区分・訂正区分・更新年月日・変更年月日で見ます。
  - 全件ファイルの総件数を返す API はないため、全件ファイルは対象外です。中身は `--verify` の一連番号と署名で確かめてください。
- 提供日は祝日を計算して求めています（2022〜2099 年の現行法。春分・秋分は近似式）。同じ確認はライブラリからもできます（各 README を参照）。

## 実際の API で確認した仕様

公式資料だけでは確定できなかった点を、2026-12-25 に実際の API で確認しました（詳細は [TODO_ARCHIVE.md](TODO_ARCHIVE.md)）。

- HTTP 400 の本文は「`エラーコード,メッセージ`」の行が並ぶ CSV（ヘッダー行なし・引用符なし・UTF-8・改行は LF）。条件に誤りが複数あると、その数だけ行が返る（C# 版は `HoujinBangouApiException.Errors`、Python 版は `HoujinBangouApiError.errors` で全件を取れる）
- 無効なアプリケーションID では HTTP 404 で、本文は HTML
- `/name` の `mode` は部分一致が `2`。`0` はエラー（コード 112）になる
- `/diff` に 50 日を超える期間を指定するとエラー（コード 031）になる。日数は**開始日と終了日の両方を含めて**数える（2026-10-01 からなら 2026-11-19 まで）。両版とも、超えていれば API を呼ばずにエラーにする（CLI の終了コードは 2）。長い期間の変更を調べるときは期間を分け、最新の状態だけが必要なときは全件データ（zip）を `houjin file` で読む（ファイルを読むときに期間の制限はない）
- `/diff` は現在の状態を返す。訂正が入った法人は履歴全体の更新年月日が新しくなり、元の日付の結果から消える。新しい変更が入った法人の行は残り、`latest` が 0 に変わる
- 該当する法人番号がないときはエラーではなく、0 件の応答（HTTP 200）になる

`kind` 01〜04 の意味と、取得元明示の文言（C# 版の `HoujinBangouClient.Attribution`、Python 版の `houjin_bangou.ATTRIBUTION`）は、公式資料と一致することを確認済みです。

## 開発

| フォルダ | 内容 |
| --- | --- |
| `dotnet/` | C# 版（ライブラリ・CLI・テスト） |
| `python/` | Python 版（ライブラリ・CLI・テスト） |
| `testdata/` | 両版のテストで共有するデータ |
| `docs/` | データベースへの入れ方と SQL |
| `scripts/` | 両版の出力を比べるスクリプト |

**変更はまず C# 版で行い、同じ PR で Python 版にも移植します。** C# 版を正とします。
CI では両版のテストに加えて、`scripts/compare_with_csharp.sh` で両版の CLI の出力が一致するかを PR ごとに確かめます。手元では次のように実行します。

```sh
(cd dotnet && dotnet build -c Release)
(cd python && pip install -e ".[dev]")
scripts/compare_with_csharp.sh
```

CSV / TSV とメッセージはバイト単位、JSON は内容で比べます（C# 版の JSON は `&` などを `\uXXXX` にエスケープするため）。

### リリース

バージョンは両版共通で、タグも `v0.2.0` のように 1 つです。変更内容は [CHANGELOG.md](CHANGELOG.md) にまとめます。

1. `dotnet/Directory.Build.props` の `Version` と `python/src/houjin_bangou/__init__.py` の `__version__` を同じ番号にし、CHANGELOG.md に `## 番号` の見出しで変更内容を書いて、`develop` にマージする（そろっていなければ CI が失敗する）
2. `develop` の最新のコミットにタグを付けて push する

   ```sh
   git switch develop && git pull
   git tag v0.2.0 && git push origin v0.2.0
   ```

3. GitHub Actions（`release.yml`）が CI と同じ確認をしたあと、C# 版を nuget.org に公開し、両版のパッケージと変更内容を Releases に置く。PyPI には公開しない

nuget.org に公開した版は削除できません（一覧から隠せるだけです）。公開には Trusted Publishing を使い、API キーは保存しません。必要な設定は `release.yml` の先頭に書いてあります。

不具合の報告や変更の提案は [CONTRIBUTING.md](CONTRIBUTING.md)、脆弱性の報告は [SECURITY.md](SECURITY.md) を見てください。
今後の作業は [TODO.md](TODO.md)、終わった作業は [TODO_ARCHIVE.md](TODO_ARCHIVE.md) にあります。

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の趣旨の文言をサービス内に表示する必要があります（C# 版は `HoujinBangouClient.Attribution`、Python 版は `houjin_bangou.ATTRIBUTION` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

一括ファイルのデータを公開・加工して使う場合は、[サイトの利用規約](https://www.houjin-bangou.nta.go.jp/riyokiyaku/)により、出典の記載が必要です。加工したときは、そのことも書きます。

> 国税庁法人番号公表サイト（国税庁）（ダウンロードしたページの URL）を加工して作成

## ライセンス

[MIT](LICENSE)。ただし、`testdata/` にある国税庁のデータは対象外です（[出典](testdata/README.md#出典)）。
