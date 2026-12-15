namespace HoujinBangou.Cli;

/// <summary>コマンドライン引数の簡易パーサー（--name value / --name=value / --flag / 位置引数）。</summary>
internal sealed class ParsedArgs
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _consumed = new(StringComparer.Ordinal);

    public List<string> Positionals { get; } = [];

    public static ParsedArgs Parse(IEnumerable<string> args, ISet<string> flags)
    {
        var result = new ParsedArgs();
        using var e = args.GetEnumerator();
        var onlyPositionals = false;
        while (e.MoveNext())
        {
            var a = e.Current;
            if (onlyPositionals || !a.StartsWith('-') || a == "-")
            {
                result.Positionals.Add(a);
                continue;
            }
            if (a == "--")
            {
                onlyPositionals = true;
                continue;
            }

            var name = a;
            string? value = null;
            var eq = a.IndexOf('=');
            if (a.StartsWith("--") && eq > 0)
            {
                name = a[..eq];
                value = a[(eq + 1)..];
            }
            else if (!flags.Contains(name))
            {
                if (!e.MoveNext())
                    throw new UsageException($"{name} には値が必要です。");
                value = e.Current;
            }
            if (result._options.ContainsKey(name))
                throw new UsageException($"{name} が複数回指定されています。");
            result._options[name] = value;
        }
        return result;
    }

    public bool Has(params string[] names)
    {
        var found = false;
        foreach (var n in names)
        {
            if (_options.ContainsKey(n))
            {
                _consumed.Add(n);
                found = true;
            }
        }
        return found;
    }

    public string? Get(params string[] names)
    {
        foreach (var n in names)
        {
            if (_options.TryGetValue(n, out var v))
            {
                _consumed.Add(n);
                return v;
            }
        }
        return null;
    }

    /// <summary>使われなかったオプションがあればエラーにする（綴り間違いの検出）。</summary>
    public void EnsureAllConsumed()
    {
        var unknown = _options.Keys.Where(k => !_consumed.Contains(k)).ToList();
        if (unknown.Count > 0)
            throw new UsageException($"不明なオプションです: {string.Join(", ", unknown)}");
    }
}

internal sealed class UsageException(string message) : Exception(message);
