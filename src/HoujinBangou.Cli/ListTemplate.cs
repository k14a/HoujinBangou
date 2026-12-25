using System.Text;

namespace HoujinBangou.Cli;

/// <summary>--list に渡す一覧ファイルの雛形を作る（houjin template）。</summary>
internal static class ListTemplate {
    // 列名「法人番号」は、--column を付けなくても法人番号の列とみなされる
    private const string ExampleNumber = "7000012050002";
    private const string ExampleName = "国税庁";

    public static async Task<int> RunAsync(ParsedArgs parsed, TextWriter stdout, CancellationToken ct) {
        if (parsed.Positionals.Count != 1) {
            throw new UsageException("作る雛形のファイル名（.csv / .tsv / .json）を 1 つ指定してください。");
        }

        var path = parsed.Positionals[0];
        var force = parsed.Has("--force");
        parsed.EnsureAllConsumed();

        var ext = Path.GetExtension(path).ToLowerInvariant();
        var text = ext switch {
            ".csv" => Table(','),
            ".tsv" => Table('\t'),
            ".json" => $$"""
                [
                  {
                    "法人番号": "{{ExampleNumber}}",
                    "取引先名": "{{ExampleName}}"
                  }
                ]

                """.ReplaceLineEndings("\n"),
            _ => throw new UsageException($"雛形のファイル名の拡張子は .csv / .tsv / .json のいずれかにしてください: {path}"),
        };
        if (!force && (File.Exists(path) || Directory.Exists(path))) {
            throw new UsageException($"すでにファイルがあります。上書きするなら --force を付けてください: {path}");
        }

        // CSV / TSV は Excel が UTF-8 と判断できるよう BOM を付ける
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: ext != ".json"), ct);

        await stdout.WriteLineAsync($"雛形を作りました: {path}");
        await stdout.WriteLineAsync("記入例を消して、法人番号を 1 件ずつ書いてください。取引先名は控えで、取得には使いません。");
        if (ext != ".json") {
            await stdout.WriteLineAsync("Excel で編集するときは、法人番号の列の表示形式を「文字列」にしてから入力してください（7.00001E+12 のように保存されるのを防ぐため）。");
        }

        return CliApp.ExitOk;
    }

    private static string Table(char delimiter)
        => $"法人番号{delimiter}取引先名\r\n{ExampleNumber}{delimiter}{ExampleName}\r\n";
}
