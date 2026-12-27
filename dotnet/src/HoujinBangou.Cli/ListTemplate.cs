using System.Text;

namespace HoujinBangou.Cli;

/// <summary>--list に渡す一覧ファイルの雛形を作る（houjin template）。</summary>
internal static class ListTemplate {
    // 列名「法人番号」は、--column を付けなくても法人番号の列とみなされる
    private const string ExampleNumber = "7000012050002";
    private const string ExampleName = "国税庁";
    private const string ExampleAddress = "東京都千代田区霞が関3-1-1";

    public static async Task<int> RunAsync(ParsedArgs parsed, TextWriter stdout, CancellationToken ct) {
        if (parsed.Positionals.Count != 1) {
            throw new UsageException("作る雛形のファイル名（.csv / .tsv / .json）を 1 つ指定してください。");
        }

        var path = parsed.Positionals[0];
        var force = parsed.Has("--force");
        var names = parsed.Has("--names");
        parsed.EnsureAllConsumed();

        var (header, example) = names
            ? (("会社名", "住所"), (ExampleName, ExampleAddress))
            : (("法人番号", "取引先名"), (ExampleNumber, ExampleName));
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var text = ext switch {
            ".csv" => Table(','),
            ".tsv" => Table('\t'),
            ".json" => $$"""
                [
                  {
                    "{{header.Item1}}": "{{example.Item1}}",
                    "{{header.Item2}}": "{{example.Item2}}"
                  }
                ]

                """.ReplaceLineEndings("\n"),
            _ => throw new UsageException($"雛形のファイル名の拡張子は .csv / .tsv / .json のいずれかにしてください: {path}"),
        };
        string Table(char delimiter)
            => $"{header.Item1}{delimiter}{header.Item2}\r\n{example.Item1}{delimiter}{example.Item2}\r\n";

        if (!force && (File.Exists(path) || Directory.Exists(path))) {
            throw new UsageException($"すでにファイルがあります。上書きするなら --force を付けてください: {path}");
        }

        // CSV / TSV は Excel が UTF-8 と判断できるよう BOM を付ける
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: ext != ".json"), ct);

        await stdout.WriteLineAsync($"雛形を作りました: {path}");
        if (names) {
            await stdout.WriteLineAsync("記入例を消して、会社名と住所を 1 社ずつ書いてください。住所は市区町村まであれば絞り込めます（番地まであるとより確実です）。");
            return CliApp.ExitOk;
        }

        await stdout.WriteLineAsync("記入例を消して、法人番号を 1 件ずつ書いてください。取引先名は控えで、取得には使いません。");
        if (ext != ".json") {
            await stdout.WriteLineAsync("Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください（7.00001E+12 のように保存されるのを防ぐため）。");
        }

        return CliApp.ExitOk;
    }
}
