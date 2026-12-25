using System.Text;

namespace HoujinBangou;

/// <summary>ダブルクォートで囲まれた項目（"" はエスケープ、改行を含んでもよい）に対応する CSV / TSV リーダー。</summary>
internal sealed class CsvLineParser(TextReader reader, char delimiter = ',') {
    private readonly StringBuilder _field = new();

    /// <summary>読んだ行数（直前のレコードの最後の行番号）。</summary>
    public long LineNumber { get; private set; }

    /// <summary>直前に読んだ（または読めなかった）レコードの最初の行番号。</summary>
    public long RecordLine { get; private set; }

    /// <summary>次のレコードを読む。ダブルクォートの対応が正しくなければ <see cref="FormatException"/>。</summary>
    public async Task<bool> ReadRecordAsync(List<string?> fields) {
        fields.Clear();
        var line = await reader.ReadLineAsync().ConfigureAwait(false);
        if (line is null) {
            return false;
        }

        this.LineNumber++;
        this.RecordLine = this.LineNumber;

        var pos = 0;
        while (true) {
            this._field.Clear();
            if (pos < line.Length && line[pos] == '"') {
                pos++;
                while (true) {
                    var q = line.IndexOf('"', pos);
                    if (q < 0) {
                        // 項目の中の改行
                        this._field.Append(line, pos, line.Length - pos).Append('\n');
                        line = await reader.ReadLineAsync().ConfigureAwait(false)
                            ?? throw UnbalancedQuotes();
                        this.LineNumber++;
                        pos = 0;
                        continue;
                    }
                    this._field.Append(line, pos, q - pos);
                    if (q + 1 < line.Length && line[q + 1] == '"') {
                        this._field.Append('"');
                        pos = q + 2;
                        continue;
                    }
                    pos = q + 1;
                    break;
                }
                fields.Add(this._field.ToString());
                if (pos < line.Length && line[pos] != delimiter) {
                    throw UnbalancedQuotes();
                }
            } else {
                var next = line.IndexOf(delimiter, pos);
                var end = next < 0 ? line.Length : next;
                fields.Add(line.Substring(pos, end - pos));
                pos = end;
            }

            if (pos >= line.Length) {
                return true;
            }

            pos++; // 区切り文字
            if (pos == line.Length) {
                fields.Add("");
                return true;
            }
        }
    }

    private static FormatException UnbalancedQuotes() => new("ダブルクォートの対応が正しくありません");
}
