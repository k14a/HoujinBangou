# HoujinBangou

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) の .NET クライアントライブラリと CLI です。
.NET client library and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4.

> **非公式**のライブラリです。国税庁とは関係ありません。

- 3 つの機能すべてに対応: 法人番号指定 (`/num`)、取得期間指定 (`/diff`)、法人名指定 (`/name`)
- 応答は XML (type=12、Unicode) で受け取り、型付きの `Corporation` に変換
- 2,000 件ごとの分割応答を `IAsyncEnumerable<Corporation>` で自動的にたどって全件取得
- API のエラー（HTTP ステータス・エラーコード・メッセージ）を `HoujinBangouApiException` で返す
- CLI `houjin` で JSON / CSV / TSV に出力
- 法人番号の一覧ファイル（CSV / TSV / JSON）から、Web-API でも一括ファイルでもまとめて取得

対象: .NET 8 以降（net8.0 / net10.0 向けにビルド）

## アプリケーションID

Web-API の利用には、国税庁へ届け出て発行される**アプリケーションID**が必要です。
ID はソースコードや設定ファイルに書かず、環境変数 `HOUJIN_BANGOU_APP_ID` などで渡してください（利用規約で第三者への開示が禁じられています）。

```sh
export HOUJIN_BANGOU_APP_ID=xxxxxxxxxxxxx
```

`.env` ファイルで管理する場合は、`.env.example` を `.env` にコピーして値を入れ、シェルに読み込んでください（`set -a; . ./.env; set +a`）。
`.env` は `.gitignore` で除外されています。CLI・ライブラリは `.env` を自動では読みません。

## ライブラリの使い方

```csharp
using HoujinBangou;

var options = HoujinBangouClientOptions.FromEnvironment(); // HOUJIN_BANGOU_APP_ID を読む
using var client = new HoujinBangouClient(options);        // HttpClient を渡すコンストラクタもあります

// 法人番号で取得（最大 10 件）
var result = await client.GetByNumberAsync(["7000012050002"], includeHistory: false);
foreach (var c in result.Corporations)
    Console.WriteLine($"{c.CorporateNumber} {c.Name} {c.PrefectureName}{c.CityName}{c.StreetNumber}");

// 取得期間を指定して、分割された結果をすべて取得
await foreach (var c in client.GetAllDiffAsync(new DiffQuery
{
    From = new DateOnly(2026, 12, 1),
    To = new DateOnly(2026, 12, 14),
    Address = "13",                                   // 東京都
    Kinds = [CorporationCategory.RegisteredCorporation],
}))
{
    Console.WriteLine(c.Name);
}

// 法人名で検索（部分一致）
var found = await client.SearchByNameAsync(new NameQuery
{
    Name = "サンプル",
    Mode = NameSearchMode.Partial,
    IncludeClosed = false,
});
```

- コード値（処理区分・法人種別・閉鎖事由）は API の値の文字列のまま持っています。名称は `CodeTables.Process` / `CodeTables.Kind` / `CodeTables.CloseCause` で引けます。
- 法人番号のチェックデジットは `CorporateNumber.IsValid("7000012050002")` で検証できます。
- 分割取得の間隔は `HoujinBangouClientOptions.DivisionRequestInterval` で指定できます（既定 0。短時間の大量アクセスは利用規約で禁止されています）。
- 例外メッセージにアプリケーションIDは含めません。

## CLI の使い方

```sh
dotnet tool install --global HoujinBangou.Cli   # NuGet 公開後。いまはローカルでビルドして使う
```

```sh
houjin num 7000012050002 5111101000006            # JSON で出力
houjin num 7000012050002 --history -f csv -o out.csv --bom
houjin num --list customers.csv --column 法人番号 -f csv -o result.csv   # 一覧ファイルからまとめて取得
houjin diff --from 2026-12-01 --to 2026-12-14 --address 13 --all -f csv
houjin name "サンプル" --mode partial --exclude-closed
houjin convert response.xml -f csv                # 保存済みの応答XMLを変換（ID不要）
houjin file 13_tokyo_all_20261130.zip -f csv     # 一括ファイルを読む（ID不要）
houjin --help
```

| オプション | 内容 |
| --- | --- |
| `-f, --format json\|csv\|tsv` | 出力形式（既定 json）。CSV / TSV の列名は API の XML 要素名と同じ |
| `-o, --output <path>` | ファイルに出力（UTF-8） |
| `--bom` | UTF-8 BOM を付ける（Excel 向け） |
| `--list <path>` | 法人番号の一覧ファイル（`num` と `file` で使える） |
| `--column <name>` | 一覧ファイルの法人番号の列名 |
| `--all` | `/diff` `/name` の分割応答をすべて取得 |
| `--divide <n>` | 分割番号を指定して 1 ファイル分だけ取得 |
| `--interval <ms>` | 連続して取得するときの間隔（既定 1000） |

`num` は 11 件以上の法人番号を渡すと 10 件ずつに分けて取得します。一度に取得できるのは 1,000 件までです。

終了コード: 0 成功 / 1 API・通信エラー / 2 引数の誤り / 3 アプリケーションID未設定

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
- 全国版の全件データ（Unicode 版、586 万件）から 5,000 件を抜き出すのに約 12 秒でした（クラウド環境、Release ビルド）。
- 出力の順は、`num --list` では一覧ファイルの順、`file --list` では一括ファイルの順です。
- 全件データは前月末時点の内容で、変更履歴は入っていません。`file` に全件と差分を並べて指定すると、同じ法人が複数行出ることがあります。

## 一括ファイル（全件・差分データ）を読む

法人番号公表サイトからダウンロードできる都道府県ごとの全件データ・差分データ（zip）を、アプリケーションID なしで読めます。
zip のまま、または展開した CSV / XML を指定します。CSV は **Unicode 版**を使ってください（Shift_JIS 版は JIS 第一・第二水準にない文字が置き換えられています）。

```csharp
await foreach (var c in CorporationFile.ReadAsync("11_saitama_all_20261130.zip"))
{
    if (CodeTables.GetCategory(c.Kind) == CorporationCategory.RegisteredCorporation && c.CloseDate is null)
        Console.WriteLine($"{c.CorporateNumber} {c.Name}");
}
```

```sh
houjin file 11_saitama_all_20261130.zip --kind 03 --exclude-closed -f csv -o saitama.csv
houjin file 11_saitama_all_20261130_01.zip 11_saitama_all_20261130_02.zip --address 11201 --name 工業
houjin file diff_20261208.zip --latest-only -f csv -o diff.csv
```

- zip は展開せずにそのまま読みます。zip の中に XML が複数ある場合（全国版は `_01`〜`_06`）は名前の順に続けて読みます。
- 1 件ずつ読むので、全件ファイル（全国版は展開すると XML 6.5 GB / CSV 1.27 GB）でもメモリに全部は載せません。全国版 XML の zip（586 万件）を CSV に変換して約 76 秒、メモリは最大 290 MB でした（クラウド環境、Release ビルド）。
- CSV の文字コードは自動判定します（`--encoding utf8|sjis` で指定も可）。
- 絞り込み: `--address`（都道府県 2 桁 / 市区町村 5 桁）、`--kind`（01〜04）、`--name`（部分一致）、`--exclude-closed`、`--exclude-hihyoji`、`--latest-only`
- 差分ファイル（`diff_yyyyMMdd.zip`）には、訂正があった法人の過去情報（`latest` が 0 の行）がまとめて入り、同じ法人番号が複数行出ます。
  同じ法人の行は `changeDate` の順に並び、最後の行が最新です。法人ごとに最新の 1 行だけが欲しいときは `--latest-only`（ライブラリでは `c.Latest` が true の行だけを使う）を指定してください。
  ライブラリの `CorporationChanges.GroupAsync` を使うと、差分の行を法人ごとに「最新の 1 行」と「過去情報の行」にまとめられます。
- データベースへの入れ方（PostgreSQL の SQL 例つき）は [docs/database.md](docs/database.md) を参照してください。

### 差分ファイルがそろっているか調べる

全件ファイルは毎月末日時点のものが提供され、それ以降は差分ファイルが土日・祝日・12/29〜1/3 を除く毎日提供されます（過去 40 日分まで）。
一括ファイルで最新にするには、最新の全件ファイルと、その翌日以降のすべての差分が必要です。`houjin check` で抜けを調べられます。

```sh
houjin check ~/Downloads/houjin            # フォルダの中を調べる
houjin check ~/Downloads/houjin --verify   # 中身（一連番号の抜け、更新年月日とファイル名の日付、PGP 署名）も調べる
houjin check diffs/ --all-date 2026-11-30  # 全件ファイルを置いていない場合（DB に反映済みの全件の日付を指定）
```

```text
全件ファイル: 2026-11-30（00_zenkoku_all_20261130.zip）
確認した期間: 2026-12-01 〜 2026-12-14（差分の提供日 10 日）
差分ファイル: 1 日分が足りません: 2026-12-09
```

- 既定では、今日より前の最後の提供日までを調べます（今日の分はまだ出ていないことがあるため）。`--until` で変えられます。
- 全件ファイル（2026-11-30）には、その日の差分の内容まで含まれていました（更新年月日の最大が 2026-11-30）。
- `--verify` では、zip に入っている署名（.asc）が国税庁の公開鍵による正しい署名かも確かめます（外部ライブラリは使いません。ライブラリでは `BulkFileSignature.VerifyFileAsync`）。
  公開鍵は[法人番号公表サイトの「PGP公開鍵について」](https://www.houjin-bangou.nta.go.jp/pc/download/kokaikagi/index.html)に掲載されているもの（フィンガープリント `F410 9E82 1F0D E67C 4BA1 947C 4BCD 87A2 4D61 5230`）を埋め込んでいます。
  展開した CSV・XML は、同じフォルダに `.asc` があれば確かめ、なければ「署名なし」と表示します。全国版の全件（Unicode 版 CSV、586 万行）を約 13 秒で確認できました。
- 提供日は祝日を計算して求めています（2022〜2099 年の現行法。春分・秋分は近似式）。ライブラリでは `DiffFileCalendar`・`DiffCoverage.Check`・`BulkFileVerifier.VerifyAsync` が使えます。DB に反映した差分の日付を記録しておけば、`DiffCoverage.Check` で同じ確認ができます。

## 開発

.NET 10 SDK が必要です（`global.json` で 10.0 系を指定）。テストは .NET 8 と .NET 10 の両方で実行するので、.NET 8 ランタイムも入れてください。

```sh
dotnet build
dotnet test
```

テストは手作りのサンプル XML と保存した実際の応答（`tests/HoujinBangou.Tests/TestData`）、差し替えた `HttpMessageHandler` で行い、実際の API にはアクセスしません。

### 実際の API で確認した仕様

公式資料だけでは確定できなかった点を、2026-12-25 に実際の API で確認しました（詳細は [TODO.md](TODO.md)）。

- HTTP 400 の本文は「`エラーコード,メッセージ`」の行が並ぶ CSV（ヘッダー行なし・引用符なし・UTF-8・改行は LF）。条件に誤りが複数あると、その数だけ行が返る（`HoujinBangouApiException.Errors` で全件を取れる）
- 無効なアプリケーションID では HTTP 404 で、本文は HTML
- `/name` の `mode` は部分一致が `2`。`0` はエラー（コード 112）になる
- `/diff` に 50 日を超える期間を指定するとエラー（コード 031）になる。クライアントでは開始日 ≤ 終了日のみ確認し、上限は API 側の検証に任せている
- 該当する法人番号がないときはエラーではなく、0 件の応答（HTTP 200）になる

`kind` 01〜04 の意味と、取得元明示の文言（`HoujinBangouClient.Attribution`）は、公式資料と一致することを確認済みです。

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の趣旨の文言をサービス内に表示する必要があります（`HoujinBangouClient.Attribution` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

## ライセンス

[MIT](LICENSE)
