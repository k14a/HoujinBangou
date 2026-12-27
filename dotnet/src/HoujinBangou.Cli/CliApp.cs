using System.Globalization;
using System.Reflection;
using System.Text;

namespace HoujinBangou.Cli;

/// <summary>houjin コマンドの本体。</summary>
internal static class CliApp {
    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitUsage = 2;
    public const int ExitNoAppId = 3;

    /// <summary>分割ファイルを続けて取得するときの既定の間隔（ミリ秒）。アクセス制限を避けるため控えめにする。</summary>
    public const int DefaultIntervalMs = 1000;

    /// <summary>
    /// num で一度に取得できる法人番号の上限。Web-API は 1 回 10 件までなので 100 回分にあたり、既定の間隔で約 2 分かかる。
    /// 規約は短時間の大量アクセスを禁じており、これより多いなら全件ファイルを読むほうが速い。
    /// </summary>
    public const int MaxNumbers = 1000;

    private static readonly HashSet<string> Flags =
    [
        "--history", "--all", "--bom", "--exclude-closed", "--include-closed", "--exclude-hihyoji", "--latest-only", "--verify", "--api", "--force", "--no-diff", "--dry-run", "--names", "-h", "--help", "--version",
    ];

    public const string Usage = """
        houjin - 国税庁 法人番号システム Web-API (Ver.4) の結果を JSON / CSV / TSV で出力します。

        使い方:
          houjin num <法人番号>... [--history]
          houjin num --list <一覧ファイル> [--column <列名>] [--history]
          houjin template <雛形.csv|.tsv|.json> [--names] [--force]
                                              (--list に渡す一覧ファイルの雛形を作る。--names は match 用。ID不要)
          houjin diff --from <YYYY-MM-DD> --to <YYYY-MM-DD> [--address <コード>] [--kind <01..04,...>] [--all | --divide <n>]
          houjin name <商号又は名称> [--mode prefix|partial] [--target fuzzy|exact|english]
                      [--address <コード>] [--kind <01..04,...>] [--history] [--exclude-closed]
                      [--from <YYYY-MM-DD>] [--to <YYYY-MM-DD>] [--all | --divide <n>]
          houjin convert <応答XMLファイル>     (API を呼ばずに XML を変換)
          houjin file <一括ファイル>... [--address <コード>] [--kind <01..04,...>] [--name <文字列>]
                      [--exclude-closed] [--exclude-hihyoji] [--latest-only] [--encoding auto|utf8|sjis]
                      [--list <一覧ファイル> [--column <列名>]]
                                              (法人番号公表サイトの全件・差分ファイルを読む。ID不要)
          houjin match <一括ファイル>... --list <会社名の一覧ファイル> [--name-column <列名>] [--address-column <列名>]
                      [--max-candidates <n>] [--encoding auto|utf8|sjis]
                                              (会社名と住所の一覧から、一括ファイルを使って法人番号を探す。ID不要)
          houjin download <フォルダ> [--area <コード>] [--type csv|csv-sjis|xml] [--all-date <YYYY-MM-DD>] [--no-diff] [--force] [--dry-run]
                                              (足りない全件・差分ファイルを法人番号公表サイトからダウンロードする。ID不要)
          houjin check <一括ファイルかフォルダ>... [--until <YYYY-MM-DD>] [--all-date <YYYY-MM-DD>] [--today <YYYY-MM-DD>] [--verify] [--api]
                                              (全件ファイル以降の差分ファイルがそろっているかを調べる。--api のときだけ ID が必要)

        共通オプション:
          -f, --format json|csv|tsv  出力形式（既定: json）
          -o, --output <path>     ファイルに出力（既定: 標準出力。UTF-8）
              --bom               UTF-8 の BOM を付ける（Excel で CSV を開く場合など）
              --interval <ms>     --all・check --api・download で続けて取得する間隔（既定: 1000）
          -h, --help              このヘルプを表示
              --version           バージョンを表示

        num:  法人番号は 11 件以上でも 10 件ずつに分けて取得します。一度に取得できるのは 1,000 件までです。
              それより多いときは、国税庁の全件データ（zip）をダウンロードして file --list を使ってください。
        --list: 法人番号の一覧ファイル（.csv / .tsv / .json）を読み、まとめて取得します（num と file で使えます）。
              --column は法人番号の列名（JSON ではキー）。省略すると corporateNumber か 法人番号 の列を使います。
              法人番号だけが 1 列に並ぶ CSV / TSV と、法人番号の配列の JSON は、列名なしで読めます。
              雛形は houjin template で作れます（既存のファイルは --force がなければ上書きしません）。
              正しくない値、重複、見つからない法人番号は標準エラーに出力します。
        diff/name: 結果は 2,000 件ごとに分割されます。--all で全件を順に取得します。
        diff: 期間は --from と --to の日を含めて 50 日以内で指定します。
              それより長い期間の変更は、期間を分けて取得してください。最新の状態だけが必要なときは、
              国税庁の全件データ（zip）をダウンロードして file で読んでください（file に期間の制限はありません）。
        --kind: 01 国の機関, 02 地方公共団体, 03 設立登記法人, 04 外国会社等・その他（最大 4 件）
        file: zip のまま、または展開した CSV / XML を指定します。分割された XML（_01, _02 …）は並べて指定します。
              --address は都道府県コード（2 桁）か、都道府県＋市区町村コード（5 桁）。
              --name は商号又は名称に含まれる文字列（部分一致）。
              --latest-only は過去情報（latest=0）の行を除きます。差分ファイルには、訂正があった法人の履歴が
              まとめて入るため、法人ごとに最新の 1 行だけが欲しいときに使います。
              読む前に形式を確かめ、一括ファイルでなければ何が違うかを表示して止まります。
              CSV の文字コードは自動判定します。Shift_JIS 版は一部の文字が置き換えられているので、Unicode 版を使ってください。

        match: 会社名の一覧ファイル（.csv / .tsv / .json）の会社ごとに、決定・要確認・該当なしのどれかと、候補の法人を出力します。
              会社名の列は name・会社名・取引先名 など、住所の列は address・住所・所在地 などを自動で使います。
              住所はなくても構いませんが、市区町村まで書かれていないと「決定」にはなりません。
              「(株)」と「株式会社」、全角と半角、新字体と旧字体などの違いはそろえて比べます。
              全件のあとの差分ファイルも並べて指定すると、最新の会社名と所在地で探します。
              --max-candidates は 1 社について出力する候補の上限です（既定: 10）。

        download: フォルダの中を見て、最新にするのに足りないファイルだけをダウンロードします。繰り返し実行できます。
              全件ファイルがなければ最新の全件と、その後の差分すべて。あれば足りない差分だけです。
              続きの差分がもう提供されていないときは、最新の全件からやり直します。
              --area は全件ファイルの地域: 00 全国（既定）, 01〜47 都道府県コード, 99 国外。差分は全国分だけです。
              --type は形式: csv（Unicode 版、既定）, csv-sjis（Shift_JIS 版）, xml。形式ごとにフォルダを分けてください。
              --all-date は全件ファイルを手元に置いていない場合に、反映済みの全件の日付を指定します（差分だけをダウンロードします）。
              --no-diff は最新の全件ファイルだけ、--dry-run は何をダウンロードするかの表示だけです。
              --force は手元にあるファイルもダウンロードし直して上書きします（最新の全件と、その後の差分すべて）。
              保存する前に国税庁の PGP 署名を確かめます。差分は提供日の 16 時頃に公開されます。
              差分が足りず最新にできないときは終了コード 1 になります。

        check: 全件ファイルのうち最新の日付を基準に、その翌日から --until（既定: 今日より前の最後の提供日）までの
              差分がそろっているかを調べます。差分は土日・祝日・12/29〜1/3 を除く日に提供され、過去 40 日分（提供日で数えて）まで
              ダウンロードできます。フォルダを指定すると中のファイルをすべて調べます。
              --all-date は全件ファイルを手元に置いていない場合に、反映済みの全件の日付を指定します。
              --today は今日の日付（既定: 日本時間の今日）。提供期間の判定と --until の既定値に使います。
              --verify を付けると中身も読み、一連番号の抜け、更新年月日がファイル名の日付と合うか、
              国税庁の PGP 署名（.asc）が正しいかを調べます。
              --api を付けると、差分ファイルごとに同じ日の /diff を取得し、API の行がすべてファイルにあるかを調べます
              （1 日分につき 2 回ほど API を呼びます）。あとから訂正された法人の行は API では新しい日付に移るので、
              ファイルのほうが行が多くても問題ありません。
              差分がそろっていない、または中身に問題があると終了コード 1 になります。

        通信の失敗と HTTP 5xx のときは、2 秒・4 秒・8 秒と間隔を延ばして 3 回まで再試行します。
        アクセス制限（HTTP 403）のときは再試行しません。

        アプリケーションIDは環境変数 HOUJIN_BANGOU_APP_ID から読みます。

        出典: このツールは国税庁法人番号システム Web-API 機能を利用して情報を取得します。
              取得した情報の内容は国税庁によって保証されたものではありません。
        """;

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?> getEnvironmentVariable,
        Func<HoujinBangouClientOptions, HoujinBangouClient>? clientFactory = null,
        Func<BulkFileDownloaderOptions, BulkFileDownloader>? downloaderFactory = null,
        CancellationToken cancellationToken = default) {
        var outputStarted = false;
        try {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help") {
                await stdout.WriteLineAsync(Usage);
                return args.Length == 0 ? ExitUsage : ExitOk;
            }
            if (args[0] == "--version") {
                await stdout.WriteLineAsync(GetVersion());
                return ExitOk;
            }

            var command = args[0];
            var parsed = ParsedArgs.Parse(args.Skip(1), Flags);
            if (parsed.Has("-h", "--help")) {
                await stdout.WriteLineAsync(Usage);
                return ExitOk;
            }

            void NotifyRetry(HoujinBangouRetry r) => stderr.WriteLine(
                string.Create(CultureInfo.InvariantCulture, $"注意: {ErrorMessage(r.Exception)} {r.Delay.TotalSeconds:0.###} 秒後に再試行します（{r.Attempt}/{r.MaxRetries}）。"));

            HoujinBangouClient CreateClient(int interval) {
                var appId = getEnvironmentVariable(HoujinBangouClientOptions.DefaultEnvironmentVariable);
                if (string.IsNullOrWhiteSpace(appId)) {
                    throw new MissingAppIdException();
                }

                var options = new HoujinBangouClientOptions {
                    ApplicationId = appId.Trim(),
                    DivisionRequestInterval = TimeSpan.FromMilliseconds(interval),
                    Retrying = NotifyRetry,
                };
                return clientFactory?.Invoke(options) ?? new HoujinBangouClient(options);
            }

            if (command == "check") {
                return await BulkFileCheck.RunAsync(parsed, stdout, stderr, CreateClient, cancellationToken);
            }

            if (command == "download") {
                var options = new BulkFileDownloaderOptions { Retrying = NotifyRetry };
                return await BulkFileDownloadCommand.RunAsync(
                    parsed, stdout, stderr, () => downloaderFactory?.Invoke(options) ?? new BulkFileDownloader(options), cancellationToken);
            }

            if (command == "template") {
                return await ListTemplate.RunAsync(parsed, stdout, cancellationToken);
            }

            if (command == "match") {
                return await MatchCommand.RunAsync(parsed, stdout, stderr, cancellationToken);
            }

            var format = ParseFormat(parsed.Get("-f", "--format"));
            var outputPath = parsed.Get("-o", "--output");
            var bom = parsed.Has("--bom");
            var intervalMs = ParseInt(parsed.Get("--interval"), "--interval", DefaultIntervalMs, min: 0);

            IAsyncEnumerable<Corporation> items;
            HoujinBangouClient? client = null;
            var warnings = new List<string>();

            // --list は num と file だけで使える（ほかのコマンドでは不明なオプションになる）
            NumberList? list = null;
            var found = new HashSet<string>(StringComparer.Ordinal);
            if (command is "num" or "file") {
                list = await ReadListAsync(parsed, outputPath, stderr, cancellationToken);
            }

            if (command == "file") {
                items = BuildFile(parsed, list, found, stderr, cancellationToken);
            } else if (command == "convert") {
                var file = SinglePositional(parsed, "XML ファイル");
                parsed.EnsureAllConsumed();
                var response = await ReadResponseFileAsync(file, cancellationToken);
                if (response.HasNextDivision) {
                    warnings.Add($"このファイルは分割 {response.DivideNumber}/{response.DivideSize} です（全 {response.Count} 件）。");
                }

                items = response.Corporations.ToAsyncEnumerable();
            } else {
                Func<HoujinBangouClient> createClient = () => CreateClient(intervalMs);

                items = command switch {
                    "num" => BuildNum(parsed, list, found, createClient, warnings, intervalMs, out client, cancellationToken),
                    "diff" => BuildDiff(parsed, createClient, warnings, out client, cancellationToken),
                    "name" => BuildName(parsed, createClient, warnings, out client, cancellationToken),
                    _ => throw new UsageException($"不明なコマンドです: {command}"),
                };
            }

            using (client) {
                // 最初の 1 件を取ってから書き始める。エラーのときに "[" や見出し行だけを出したり、既存の出力ファイルを空にしたりしない
                var fetched = await FetchFirstAsync(items, cancellationToken);
                await using var writer = OpenWriter(outputPath, stdout, bom);
                outputStarted = true;
                await OutputWriters.WriteAsync(fetched, format, writer, cancellationToken);
            }

            foreach (var w in warnings) {
                await stderr.WriteLineAsync($"注意: {w}");
            }

            if (list is not null) {
                await list.WriteNotFoundAsync(found, stderr);
            }

            return ExitOk;
        } catch (UsageException ex) {
            await stderr.WriteLineAsync($"エラー: {ex.Message}");
            await stderr.WriteLineAsync("使い方は houjin --help を参照してください。");
            return ExitUsage;
        } catch (MissingAppIdException) {
            await stderr.WriteLineAsync($"エラー: 環境変数 {HoujinBangouClientOptions.DefaultEnvironmentVariable} にアプリケーションIDを設定してください。");
            return ExitNoAppId;
        } catch (Exception ex) when (ex is HoujinBangouApiException or BulkFileDownloadException or TaskCanceledException { InnerException: TimeoutException }) {
            await stderr.WriteLineAsync($"エラー: {ErrorMessage(ex)}");
            await WriteIncompleteNoteAsync(outputStarted, stderr);
            return ExitError;
        } catch (CorporationFileFormatException ex) {
            await stderr.WriteLineAsync($"エラー: {ex.Message}");
            await stderr.WriteLineAsync(args[0] == "convert" ? ConvertHint : ex.Error == CorporationFileError.Corrupted ? CorruptedHint : NotBulkFileHint);
            await WriteIncompleteNoteAsync(outputStarted, stderr);
            return ExitError;
        } catch (ArgumentException ex) {
            // .NET が末尾に付ける引数名（ライブラリの内部の名前）は、CLI の利用者には見せない
            var message = ex.Message.Replace($" (Parameter '{ex.ParamName}')", "");
            await stderr.WriteLineAsync($"エラー: {message}");
            return ExitUsage;
        } catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or FormatException or System.Xml.XmlException) {
            await stderr.WriteLineAsync($"エラー: {ex.Message}");
            await WriteIncompleteNoteAsync(outputStarted && ex is not IOException, stderr);
            return ExitError;
        } catch (OperationCanceledException) {
            await stderr.WriteLineAsync("中断しました。");
            return ExitError;
        }
    }

    private static string ErrorMessage(Exception ex)
        => ex is TaskCanceledException ? "法人番号Web-APIから時間内に応答がありませんでした。" : ex.Message;

    private const string NotBulkFileHint = """
        国税庁 法人番号公表サイトからダウンロードした全件データか差分データ（zip、または展開した CSV / XML）を指定してください。
        Excel などで保存し直したファイルは読めません。
          ダウンロード: houjin download <フォルダ>（または https://www.houjin-bangou.nta.go.jp/download/zenken/ ）
        法人番号の一覧ファイルは --list で指定します。
          houjin file <一括ファイル> --list <一覧ファイル>
        """;

    private const string CorruptedHint = "ファイルが途中で切れているか、壊れている可能性があります。ダウンロードし直してください。";

    private const string ConvertHint = """
        houjin convert には、Web-API の応答を保存した XML ファイルを指定してください。
        一括ファイル（zip / CSV / XML）は houjin file で読みます。
        """;

    /// <summary>書き始めたあとのエラーでは、出力が途中までであることを知らせる。</summary>
    private static async Task WriteIncompleteNoteAsync(bool outputStarted, TextWriter stderr) {
        if (outputStarted) {
            await stderr.WriteLineAsync("注意: 出力は途中までです。使わないでください。");
        }
    }

    private static async Task<CorporationsResponse> ReadResponseFileAsync(string path, CancellationToken ct) {
        await using var fs = File.OpenRead(path);
        try {
            return await CorporationXmlParser.ParseAsync(fs, ct);
        } catch (System.Xml.XmlException ex) {
            throw CorporationFile.XmlError(ex, Path.GetFileName(path), FileContent.Describe(CorporationFile.ReadHead(path)));
        } catch (FormatException ex) {
            var space = char.IsAscii(ex.Message[0]) ? " " : "";
            throw new CorporationFileFormatException($"{Path.GetFileName(path)} の{space}{ex.Message}", CorporationFileError.NotBulkFile, ex);
        }
    }

    private static async Task<NumberList?> ReadListAsync(ParsedArgs parsed, string? outputPath, TextWriter stderr, CancellationToken ct) {
        var path = parsed.Get("--list");
        var column = parsed.Get("--column");
        if (path is null) {
            return column is null ? null : throw new UsageException("--column は --list と一緒に指定してください。");
        }

        EnsureOutputIsNotList(outputPath, path);
        var list = await NumberList.ReadAsync(path, column, ct);
        await list.WriteNotesAsync(stderr);
        return list.Numbers.Count > 0 ? list : throw new UsageException($"取得できる法人番号がありません: {path}");
    }

    internal static void EnsureOutputIsNotList(string? outputPath, string listPath) {
        if (outputPath is not null && Path.GetFullPath(outputPath) == Path.GetFullPath(listPath)) {
            throw new UsageException("--output に --list と同じファイルは指定できません。");
        }
    }

    private static IAsyncEnumerable<Corporation> BuildFile(
        ParsedArgs parsed, NumberList? list, HashSet<string> found, TextWriter stderr, CancellationToken ct) {
        var paths = BulkFilePaths(parsed);
        var address = parsed.Get("--address");
        if (address is not null && !(address.Length is 2 or 5 && address.All(char.IsAsciiDigit))) {
            throw new UsageException($"--address は 2 桁か 5 桁の数字で指定してください: {address}");
        }

        var kinds = ParseKinds(parsed.Get("--kind"));
        var name = parsed.Get("--name");
        if (name is { Length: 0 }) {
            throw new UsageException("--name に空文字は指定できません。");
        }

        var excludeClosed = parsed.Has("--exclude-closed");
        var excludeHihyoji = parsed.Has("--exclude-hihyoji");
        var latestOnly = parsed.Has("--latest-only");
        var options = BulkFileOptions(parsed, stderr);
        parsed.EnsureAllConsumed();

        var wanted = list?.Numbers.ToHashSet(StringComparer.Ordinal);

        // ほかの条件で除かれる法人も、ファイルにあれば「見つからない」とはしない
        bool InList(Corporation c) {
            if (wanted is null) {
                return true;
            }

            if (!wanted.Contains(c.CorporateNumber)) {
                return false;
            }

            found.Add(c.CorporateNumber);
            return true;
        }

        bool Match(Corporation c) =>
            InList(c)
            && (address is null || (address.Length == 2
                ? c.PrefectureCode == address
                : c.PrefectureCode + c.CityCode == address))
            && (kinds is null || (CodeTables.GetCategory(c.Kind) is { } cat && kinds.Contains(cat)))
            && (name is null || (c.Name?.Contains(name, StringComparison.Ordinal) ?? false))
            && (!excludeClosed || c.CloseDate is null)
            && (!excludeHihyoji || !c.Hihyoji)
            && (!latestOnly || c.Latest);

        return ReadFiles(paths, options, Match, ct);
    }

    internal static List<string> BulkFilePaths(ParsedArgs parsed) {
        if (parsed.Positionals.Count == 0) {
            throw new UsageException("一括ファイル（.zip / .csv / .xml）を指定してください。");
        }

        foreach (var p in parsed.Positionals) {
            if (!File.Exists(p)) {
                throw new UsageException($"ファイルが見つかりません: {p}");
            }
        }

        return [.. parsed.Positionals];
    }

    internal static CorporationFileOptions BulkFileOptions(ParsedArgs parsed, TextWriter stderr) {
        var encoding = parsed.Get("--encoding")?.ToLowerInvariant() switch {
            null or "auto" => CsvFileEncoding.Auto,
            "utf8" or "utf-8" => CsvFileEncoding.Utf8,
            "sjis" or "shift_jis" or "cp932" => CsvFileEncoding.ShiftJis,
            var v => throw new UsageException($"--encoding は auto, utf8, sjis のいずれかを指定してください: {v}"),
        };
        return new CorporationFileOptions {
            CsvEncoding = encoding,
            CsvEncodingResolved = (file, isShiftJis) => {
                if (isShiftJis) {
                    stderr.WriteLine($"注意: {file} は Shift_JIS 版として読みます。JIS 第一・第二水準にない文字は置き換えられています（Unicode 版を推奨）。");
                }
            },
        };
    }

    internal static async IAsyncEnumerable<Corporation> ReadFiles(
        List<string> paths, CorporationFileOptions options, Func<Corporation, bool> match,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        // 取り違えは、大きなファイルを読み終える前に知らせる（それぞれ最初の 1 件だけを読む）
        foreach (var path in paths) {
            await CorporationFile.CheckFormatAsync(path, options, ct);
        }

        foreach (var path in paths) {
            await foreach (var c in CorporationFile.ReadAsync(path, options, ct)) {
                if (match(c)) {
                    yield return c;
                }
            }
        }
    }

    private static IAsyncEnumerable<Corporation> BuildNum(
        ParsedArgs parsed, NumberList? list, HashSet<string> found,
        Func<HoujinBangouClient> createClient, List<string> warnings, int intervalMs,
        out HoujinBangouClient? client, CancellationToken ct) {
        var numbers = parsed.Positionals
            .SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();
        if (list is not null) {
            if (numbers.Count > 0) {
                throw new UsageException("法人番号と --list は同時に指定できません。");
            }

            numbers = [.. list.Numbers];
        }

        if (numbers.Count == 0) {
            throw new UsageException("法人番号を指定してください。");
        }

        foreach (var n in numbers) {
            if (n.Length != 13 || !n.All(char.IsAsciiDigit)) {
                throw new UsageException($"法人番号は 13 桁の半角数字で指定してください: {n}");
            }

            if (!CorporateNumber.IsValid(n)) {
                warnings.Add($"{n} はチェックデジットが一致しません（存在しない番号の可能性があります）。");
            }
        }
        var history = parsed.Has("--history");
        parsed.EnsureAllConsumed();
        if (numbers.Count > MaxNumbers) {
            throw new UsageException(TooManyNumbers(numbers.Count, history));
        }

        var c = createClient();
        client = c;
        var items = FetchNumbers(c, numbers, history, intervalMs, ct);
        return list is null ? items : CollectInListOrder(items, numbers, found, ct);
    }

    private static string TooManyNumbers(int count, bool history) {
        var message = string.Create(CultureInfo.InvariantCulture, $"""
            法人番号が {count:N0} 件あります。Web-API で一度に取得できるのは {MaxNumbers:N0} 件までです（短時間の大量アクセスは利用規約で禁止されています）。
            件数が多いときは、国税庁 法人番号公表サイトの全件データ（zip、Unicode 版）をダウンロードして使ってください。アプリケーションIDは不要です。
              houjin download <フォルダ> --no-diff
              houjin file <ダウンロードしたzip> --list <一覧ファイル>
            """);
        return history
            ? message + "\n全件データに変更履歴は入っていません。--history が必要なときは、一覧ファイルを分けて実行してください。"
            : message;
    }

    /// <summary>
    /// すべて取得してから、一覧ファイルの順に返す。途中でエラーになったときに、書きかけのファイルを残さないためでもある
    /// （件数は <see cref="MaxNumbers"/> で抑えられている）。
    /// </summary>
    private static async IAsyncEnumerable<Corporation> CollectInListOrder(
        IAsyncEnumerable<Corporation> items, List<string> numbers, HashSet<string> found,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        var rows = new List<Corporation>();
        await foreach (var c in items.WithCancellation(ct)) {
            found.Add(c.CorporateNumber);
            rows.Add(c);
        }

        var byNumber = rows.ToLookup(c => c.CorporateNumber, StringComparer.Ordinal);
        foreach (var c in numbers.SelectMany(n => byNumber[n])) {
            yield return c;
        }
    }

    private static async IAsyncEnumerable<Corporation> FetchNumbers(
        HoujinBangouClient client, List<string> numbers, bool history, int intervalMs,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        for (var i = 0; i < numbers.Count; i += HoujinBangouClient.MaxNumbersPerRequest) {
            if (i > 0 && intervalMs > 0) {
                await Task.Delay(intervalMs, ct);
            }

            var batch = numbers.Skip(i).Take(HoujinBangouClient.MaxNumbersPerRequest);
            var response = await client.GetByNumberAsync(batch, history, ct);
            foreach (var corp in response.Corporations) {
                yield return corp;
            }
        }
    }

    private static IAsyncEnumerable<Corporation> BuildDiff(
        ParsedArgs parsed, Func<HoujinBangouClient> createClient, List<string> warnings,
        out HoujinBangouClient? client, CancellationToken ct) {
        if (parsed.Positionals.Count > 0) {
            throw new UsageException($"余分な引数があります: {string.Join(" ", parsed.Positionals)}");
        }

        var query = new DiffQuery {
            From = ParseDate(parsed.Get("--from"), "--from") ?? throw new UsageException("--from を指定してください。"),
            To = ParseDate(parsed.Get("--to"), "--to") ?? throw new UsageException("--to を指定してください。"),
            Address = parsed.Get("--address"),
            Kinds = ParseKinds(parsed.Get("--kind")),
        };
        var (all, divide) = ParsePaging(parsed);
        parsed.EnsureAllConsumed();

        var c = createClient();
        client = c;
        return all
            ? c.GetAllDiffAsync(query, ct)
            : SinglePage(() => c.GetDiffAsync(query with { Divide = divide }, ct), warnings);
    }

    private static IAsyncEnumerable<Corporation> BuildName(
        ParsedArgs parsed, Func<HoujinBangouClient> createClient, List<string> warnings,
        out HoujinBangouClient? client, CancellationToken ct) {
        var name = SinglePositional(parsed, "商号又は名称");
        if (parsed.Has("--exclude-closed") && parsed.Has("--include-closed")) {
            throw new UsageException("--exclude-closed と --include-closed は同時に指定できません。");
        }

        var query = new NameQuery {
            Name = name,
            Mode = parsed.Get("--mode") switch {
                null => null,
                "prefix" or "1" => NameSearchMode.Prefix,
                "partial" or "2" => NameSearchMode.Partial,
                var v => throw new UsageException($"--mode は prefix か partial を指定してください: {v}"),
            },
            Target = parsed.Get("--target") switch {
                null => null,
                "fuzzy" or "1" => NameSearchTarget.Fuzzy,
                "exact" or "2" => NameSearchTarget.Exact,
                "english" or "3" => NameSearchTarget.English,
                var v => throw new UsageException($"--target は fuzzy, exact, english のいずれかを指定してください: {v}"),
            },
            Address = parsed.Get("--address"),
            Kinds = ParseKinds(parsed.Get("--kind")),
            IncludeHistory = parsed.Has("--history") ? true : null,
            IncludeClosed = parsed.Has("--exclude-closed") ? false : parsed.Has("--include-closed") ? true : null,
            AssignedFrom = ParseDate(parsed.Get("--from"), "--from"),
            AssignedTo = ParseDate(parsed.Get("--to"), "--to"),
        };
        var (all, divide) = ParsePaging(parsed);
        parsed.EnsureAllConsumed();

        var c = createClient();
        client = c;
        return all
            ? c.SearchAllByNameAsync(query, ct)
            : SinglePage(() => c.SearchByNameAsync(query with { Divide = divide }, ct), warnings);
    }

    private static async IAsyncEnumerable<Corporation> SinglePage(Func<Task<CorporationsResponse>> fetch, List<string> warnings) {
        var response = await fetch();
        if (response.HasNextDivision) {
            warnings.Add($"結果は全 {response.Count} 件で、{response.DivideSize} 分割のうち {response.DivideNumber} 番目だけを出力しました。全件は --all を指定してください。");
        }

        foreach (var c in response.Corporations) {
            yield return c;
        }
    }

    private static (bool All, int Divide) ParsePaging(ParsedArgs parsed) {
        var all = parsed.Has("--all");
        var divideText = parsed.Get("--divide");
        if (all && divideText is not null) {
            throw new UsageException("--all と --divide は同時に指定できません。");
        }

        return (all, ParseInt(divideText, "--divide", 1, min: 1));
    }

    private static string SinglePositional(ParsedArgs parsed, string what) {
        return parsed.Positionals.Count switch {
            1 => parsed.Positionals[0],
            0 => throw new UsageException($"{what}を指定してください。"),
            _ => throw new UsageException($"{what}は 1 つだけ指定してください（空白を含む場合は引用符で囲んでください）。"),
        };
    }

    internal static OutputFormat ParseFormat(string? s) => s?.ToLowerInvariant() switch {
        null or "json" => OutputFormat.Json,
        "csv" => OutputFormat.Csv,
        "tsv" => OutputFormat.Tsv,
        _ => throw new UsageException($"--format は json, csv, tsv のいずれかを指定してください: {s}"),
    };

    internal static int ParseInt(string? s, string name, int defaultValue, int min) {
        if (s is null) {
            return defaultValue;
        }

        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < min) {
            throw new UsageException($"{name} は {min} 以上の整数で指定してください: {s}");
        }

        return v;
    }

    internal static DateOnly? ParseDate(string? s, string name) {
        if (s is null) {
            return null;
        }

        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new UsageException($"{name} は YYYY-MM-DD 形式で指定してください: {s}");
    }

    private static List<CorporationCategory>? ParseKinds(string? s) {
        if (s is null) {
            return null;
        }

        var kinds = new List<CorporationCategory>();
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v is < 1 or > 4) {
                throw new UsageException($"--kind は 01〜04 で指定してください: {part}");
            }

            kinds.Add((CorporationCategory)v);
        }
        return kinds;
    }

    /// <summary>最初の 1 件を先に取得し、続きと合わせて列挙できるようにする。</summary>
    private static async Task<IAsyncEnumerable<Corporation>> FetchFirstAsync(IAsyncEnumerable<Corporation> items, CancellationToken ct) {
        var enumerator = items.GetAsyncEnumerator(ct);
        try {
            var hasFirst = await enumerator.MoveNextAsync();
            return Enumerate(enumerator, hasFirst);
        } catch {
            await enumerator.DisposeAsync();
            throw;
        }

        static async IAsyncEnumerable<Corporation> Enumerate(IAsyncEnumerator<Corporation> enumerator, bool hasItem) {
            await using (enumerator) {
                while (hasItem) {
                    yield return enumerator.Current;
                    hasItem = await enumerator.MoveNextAsync();
                }
            }
        }
    }

    internal static TextWriter OpenWriter(string? path, TextWriter stdout, bool bom) {
        if (path is null) {
            if (bom) {
                stdout.Write('﻿');
            }

            return new NonClosingWriter(stdout);
        }
        return new StreamWriter(path, append: false, new UTF8Encoding(bom));
    }

    private static string GetVersion() {
        var asm = typeof(CliApp).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        info = info?.Split('+')[0]; // ビルド時に付くコミットのハッシュは出さない（Python 版と同じ表示にする）
        return $"houjin {info ?? asm.GetName().Version?.ToString() ?? "unknown"}";
    }

    private sealed class MissingAppIdException : Exception;

    /// <summary>標準出力を Dispose で閉じないためのラッパー。</summary>
    private sealed class NonClosingWriter(TextWriter inner) : TextWriter {
        public override Encoding Encoding => inner.Encoding;
        public override void Write(char value) => inner.Write(value);
        public override void Write(string? value) => inner.Write(value);
        public override Task WriteAsync(string? value) => inner.WriteAsync(value);
        public override Task FlushAsync() => inner.FlushAsync();
        protected override void Dispose(bool disposing) => inner.Flush();
        public override ValueTask DisposeAsync() {
            inner.Flush();
            return ValueTask.CompletedTask;
        }
    }
}
