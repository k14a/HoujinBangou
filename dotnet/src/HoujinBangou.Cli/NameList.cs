using System.Text.Json;

namespace HoujinBangou.Cli;

/// <summary>一覧ファイルの 1 社分。</summary>
/// <param name="Row">CSV / TSV では行番号、JSON では何件目か（1 始まり）。</param>
/// <param name="Name">会社名。</param>
/// <param name="Address">住所。列がないか空欄なら空文字。</param>
internal sealed record NameEntry(int Row, string Name, string Address);

/// <summary>会社名の一覧ファイル（CSV / TSV / JSON）を読む（houjin match 用）。</summary>
internal sealed class NameList {
    /// <summary>--name-column / --address-column を省略したときに使う列名（先に書いたものを優先）。</summary>
    private static readonly string[] NameColumns =
        ["name", "会社名", "商号又は名称", "商号", "名称", "法人名", "企業名", "取引先名"];
    private static readonly string[] AddressColumns = ["address", "住所", "所在地", "本社所在地"];

    private const string BulkFileHint =
        "会社名の一覧から法人番号を探すときは、houjin match <一括ファイル> --list <一覧ファイル> の形で指定してください。";

    private readonly List<NameEntry> _entries = [];

    public IReadOnlyList<NameEntry> Entries => this._entries;

    /// <summary>会社名が空欄で、探さない行の数。</summary>
    public int Blanks { get; private set; }

    public static async Task<NameList> ReadAsync(string path, string? nameColumn, string? addressColumn, CancellationToken ct) {
        var (ext, text) = await ListFile.LoadAsync(path, BulkFileHint, ct);
        var list = new NameList();
        if (ext == ".json") {
            list.ReadJson(text, path, nameColumn, addressColumn);
        } else {
            await list.ReadDelimitedAsync(text, ext == ".tsv" ? '\t' : ',', path, nameColumn, addressColumn);
        }

        return list;
    }

    private void Add(int row, string? name, string? address) {
        if (string.IsNullOrWhiteSpace(name)) {
            this.Blanks++;
        } else {
            this._entries.Add(new NameEntry(row, name.Trim(), address?.Trim() ?? ""));
        }
    }

    private async Task ReadDelimitedAsync(string text, char delimiter, string path, string? nameColumn, string? addressColumn) {
        int? nameIndex = null;
        var addressIndex = -1;
        await foreach (var (line, fields) in ListFile.ReadRecordsAsync(text, delimiter, path)) {
            if (nameIndex is null) {
                var header = fields.Select(f => f!.Trim()).ToList();
                var (name, address) = FindColumns(header, nameColumn, addressColumn, path, required: fields.Count > 1);
                if (name is not null) {
                    nameIndex = header.IndexOf(name);
                    addressIndex = address is null ? -1 : header.IndexOf(address);
                    continue;
                }

                nameIndex = 0; // 列名の行がなく、会社名だけが並ぶファイル
            }

            this.Add((int)line, Field(fields, nameIndex.Value), Field(fields, addressIndex));
        }
    }

    private static string? Field(List<string?> fields, int index) => index >= 0 && index < fields.Count ? fields[index] : null;

    private void ReadJson(string text, string path, string? nameColumn, string? addressColumn) {
        using var doc = ListFile.ParseJsonArray(text, path, "会社名");
        var items = doc.RootElement.EnumerateArray().ToList();
        var keys = items.Where(x => x.ValueKind == JsonValueKind.Object)
            .SelectMany(x => x.EnumerateObject().Select(p => p.Name)).Distinct().ToList();
        var (name, address) = FindColumns(keys, nameColumn, addressColumn, path, required: keys.Count > 0);
        for (var i = 0; i < items.Count; i++) {
            if (items[i].ValueKind == JsonValueKind.Object) {
                this.Add(i + 1, Property(items[i], name), Property(items[i], address));
            } else {
                this.Add(i + 1, Text(items[i]), null);
            }
        }
    }

    private static string? Property(JsonElement item, string? name)
        => name is not null && item.TryGetProperty(name, out var value) ? Text(value) : null;

    private static string? Text(JsonElement value) => value.ValueKind switch {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null,
    };

    private static (string? Name, string? Address) FindColumns(
        List<string> names, string? nameColumn, string? addressColumn, string path, bool required) {
        var name = ListFile.FindColumn(names, nameColumn, NameColumns);
        if (name is null && (required || nameColumn is not null)) {
            throw ListFile.ColumnNotFound(path, nameColumn, names, "会社名", "--name-column");
        }

        var address = ListFile.FindColumn(names, addressColumn, AddressColumns);
        if (address is null && addressColumn is not null) {
            throw ListFile.ColumnNotFound(path, addressColumn, names, "住所", "--address-column");
        }

        return (name, address);
    }
}
