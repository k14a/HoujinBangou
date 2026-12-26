# 開発に参加する

不具合の報告や提案は [Issue](https://github.com/k14a/HoujinBangou/issues) に書いてください。
個人で開発しているため、返信に時間がかかることや、提案を取り入れられないことがあります。
脆弱性は Issue に書かず、[SECURITY.md](SECURITY.md) の方法で知らせてください。

国税庁とは関係のない非公式のツールです。法人番号の制度や Web-API そのものについては、[国税庁法人番号公表サイト](https://www.houjin-bangou.nta.go.jp/)で確認してください。

## 不具合の報告

次のことを書いてください。**アプリケーションID は書かないでください**（利用規約で第三者への開示が禁じられています）。取引先の一覧など、公開できない情報も除いてください。

- 使っている版（C# 版か Python 版か、`houjin --version` の表示）と OS
- 実行したコマンドか、呼び出したコード
- 実際の結果（エラーの表示など）と、期待する結果

## 変更の提案

大きな変更は、先に Issue で相談してください。PR は `develop` に向けて作ります。

- 変更は C# 版で行い、同じ PR で Python 版にも移植します。C# 版を正とし、CLI の出力は両版で一致させます。
- テストで実際の API やサイトにアクセスしないでください。テスト用のデータは `testdata/` に置き、国税庁のデータを使うときは[出典](testdata/README.md#出典)を書きます。
- 利用者に関わる変更は、[CHANGELOG.md](CHANGELOG.md) の「未リリース」に書きます。

ビルドとテストの方法は、[README の「開発」](README.md#開発)、[C# 版の README](dotnet/README.md#開発)、[Python 版の README](python/README.md#開発)にあります。
