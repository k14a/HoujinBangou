# HoujinBangou.Cli

国税庁 [法人番号システム Web-API](https://www.houjin-bangou.nta.go.jp/) (Ver.4) と、法人番号公表サイトの一括ダウンロードファイルから法人の情報を取り出し、JSON / CSV / TSV で出力するコマンド `houjin` です。
Command-line tool for the Japan National Tax Agency Corporate Number (Houjin Bangou) Web-API v4 and bulk download files.

> **非公式**のツールです。国税庁とは関係ありません。

## インストール

```sh
dotnet tool install --global HoujinBangou.Cli
```

.NET 10 か、それより新しいランタイムで動きます。Linux では ICU（Debian / Ubuntu では `libicu`）も必要です。

## 使い方

Web-API を使うコマンドには、国税庁へ届け出て発行される**アプリケーションID**が必要です。環境変数で渡します。

```sh
export HOUJIN_BANGOU_APP_ID=xxxxxxxxxxxxx

houjin num 7000012050002                                          # 法人番号で取得
houjin num --list customers.csv --column 法人番号 -f csv -o result.csv   # 一覧ファイルからまとめて取得
houjin diff --from 2026-12-01 --to 2026-12-14 --address 13 --all -f csv # 期間を指定して取得
houjin name "サンプル" --mode partial --exclude-closed              # 法人名で検索
```

一括ファイルを使うコマンドには、アプリケーションID は要りません。

```sh
houjin download ~/houjin-data                                     # 全件と差分のうち、足りないファイルをダウンロード
houjin check ~/houjin-data --verify                               # 差分の抜けと PGP 署名を確かめる
houjin file 13_tokyo_all_20261130.zip --exclude-closed -f csv     # 一括ファイルを読む
houjin match 00_zenkoku_all_20261130.zip --list names.csv -f csv  # 会社名と住所の一覧から法人番号を探す
```

すべてのオプションは `houjin --help` で、詳しい説明は[リポジトリの README](https://github.com/k14a/HoujinBangou/blob/develop/README.md) で確認できます。
.NET のプログラムから使うときは、ライブラリの [HoujinBangou](https://www.nuget.org/packages/HoujinBangou) があります。

## 出典・利用規約

Web-API で取得した情報を使ってサービスを公開する場合は、[Web-API 利用規約](https://www.houjin-bangou.nta.go.jp/documents/k-web-api-tetuduki.pdf) 第6条により、次の文言をサービス内に表示する必要があります。

> このサービスは、国税庁法人番号システム Web-API 機能を利用して取得した情報をもとに作成しているが、サービスの内容は国税庁によって保証されたものではない

一括ファイルのデータを公開・加工して使う場合は、[サイトの利用規約](https://www.houjin-bangou.nta.go.jp/riyokiyaku/)により、出典の記載が必要です。加工したときは、そのことも書きます。

> 国税庁法人番号公表サイト（国税庁）（ダウンロードしたページの URL）を加工して作成

## ライセンス

[MIT](https://github.com/k14a/HoujinBangou/blob/develop/LICENSE)
