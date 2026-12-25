# HoujinBangou（C# 版）

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルを扱う .NET ライブラリと CLI です。
.NET client library and CLI for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のライブラリです。国税庁とは関係ありません。

CLI `houjin` の使い方、アプリケーションID、一括ファイルの説明は[リポジトリの README](https://github.com/k14a/HoujinBangou/blob/develop/README.md) にあります。

対象: .NET 8 以降（net8.0 / net10.0 向けにビルド）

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

### 一括ファイル（全件・差分データ）を読む

```csharp
await foreach (var c in CorporationFile.ReadAsync("11_saitama_all_20261130.zip"))
{
    if (CodeTables.GetCategory(c.Kind) == CorporationCategory.RegisteredCorporation && c.CloseDate is null)
        Console.WriteLine($"{c.CorporateNumber} {c.Name}");
}
```

- 一括ファイルとして読めないときは `CorporationFileFormatException` を投げます。`Error` で「一括ファイルではない」（`NotBulkFile`）と「切れている・壊れている」（`Corrupted`）を見分けられます。読む前に形式だけを確かめるときは `CorporationFile.CheckFormatAsync` を使います（先頭の 1 件だけを読むので、すぐに終わります）。
- 差分ファイルから法人ごとに最新の 1 行だけを取るときは、`c.Latest` が true の行だけを使います。`CorporationChanges.GroupAsync` は、差分の行を法人ごとに「最新の 1 行」と「過去情報の行」にまとめます。データベースへの入れ方は [docs/database.md](https://github.com/k14a/HoujinBangou/blob/develop/docs/database.md) を参照してください。
- 差分がそろっているかの確認には `DiffFileCalendar`・`DiffCoverage.Check`・`BulkFileVerifier.VerifyAsync` が使えます。DB に反映した差分の日付を記録しておけば、`DiffCoverage.Check` で `houjin check` と同じ確認ができます。PGP 署名の確認は `BulkFileSignature.VerifyFileAsync` です。差分ファイルの行と `/diff` の行の突き合わせは `DiffFileComparison.Compare` です。

## CLI のインストール

```sh
dotnet tool install --global HoujinBangou.Cli   # NuGet 公開後。いまはローカルでビルドして使う
```

## 開発

.NET 10 SDK が必要です（`global.json` で 10.0 系を指定）。テストは .NET 8 と .NET 10 の両方で実行するので、.NET 8 ランタイムも入れてください。
コマンドは `dotnet/` フォルダで実行します。

```sh
dotnet build
dotnet test
```

テストはリポジトリ直下の `testdata/`（手作りのサンプル XML と保存した実際の応答）と、差し替えた `HttpMessageHandler` で行い、実際の API にはアクセスしません。

## 出典・利用規約

このライブラリを使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の趣旨の文言をサービス内に表示する必要があります（`HoujinBangouClient.Attribution` に定数があります）。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

## ライセンス

[MIT](https://github.com/k14a/HoujinBangou/blob/develop/LICENSE)
