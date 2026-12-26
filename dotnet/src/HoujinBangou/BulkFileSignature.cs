using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace HoujinBangou;

/// <summary>署名の確認結果。</summary>
public enum SignatureStatus {
    /// <summary>国税庁の鍵による正しい署名。</summary>
    Valid,
    /// <summary>署名が合わない（ファイルが壊れているか、書き換えられている）。</summary>
    Invalid,
    /// <summary>署名ファイル（.asc）がない。</summary>
    Missing,
}

/// <summary>1 つのデータファイル（CSV / XML）の署名の確認結果。</summary>
/// <param name="Name">データファイルの名前（zip の中ならエントリ名）。</param>
/// <param name="Status">結果。</param>
/// <param name="SignedAt">署名した日時（UTC）。署名が読めた場合のみ。</param>
/// <param name="Reason">Invalid の理由。</param>
public sealed record SignatureCheck(string Name, SignatureStatus Status, DateTimeOffset? SignedAt = null, string? Reason = null);

/// <summary>
/// 一括ファイルの OpenPGP 署名（.asc）を、国税庁の公開鍵で確かめる。外部のライブラリは使わない。
/// </summary>
/// <remarks>
/// 一括ファイルの zip には、中の CSV・XML ごとに分離署名（例: diff_20261208.csv.asc）が入っている。
/// 署名は OpenPGP v4・RSA・SHA-256（2026-12-08 の差分ファイルで確認）。
/// 公開鍵は法人番号公表サイトの「PGP公開鍵について」に掲載されているもの（下の <see cref="PublicKeyFingerprint"/>）。
/// </remarks>
public static class BulkFileSignature {
    /// <summary>国税庁の公開鍵のフィンガープリント（法人番号公表サイトの掲載値。鍵ID 4D615230、RSA 2048bit、有効期限なし）。</summary>
    public const string PublicKeyFingerprint = "F4109E821F0DE67C4BA1947C4BCD87A24D615230";

    /// <summary>国税庁の公開鍵（"National Tax Agency Corporate Number"）。</summary>
    public const string PublicKeyArmored = """
        -----BEGIN PGP PUBLIC KEY BLOCK-----

        xsBNBFVQE0cBCADQVrjUJHr1lpnYlRK/aPT5XODrmTqL5rMvcF0phixyvVrkEjZ5
        sa4GqKoQeOpxlJjONFuju+g3PL+xSXpPms9lQMGcOA1S3bZhLnmQz1jGGN0aEmE/
        vu0aYWXL/UGxjQxIeAuRk/GMiK+XcQX8CBXjbU73/aPR5U9XK0oUYAprm/idf997
        L8BV55VPizcUDOPi1NnmT52QlpuKJ0ni7tWLtXHoyWtymgI1+v+7LP+Ovec9bzFu
        Y5ECBUKc2ZD8qHi9FNNuvsuhFruGWFS/G6X8WtXg8uM87WRoCZmXnoGN7geoxw9c
        MvKSBSTRJeHwajrGoRe/xU0deXISqpvSEOMvABEBAAHNJE5hdGlvbmFsIFRheCBB
        Z2VuY3kgQ29ycG9yYXRlIE51bWJlcsLAeAQTAQIAIgUCVVATRwIbAwYLCQgHAwIG
        FQgCCQoLBBYCAwECHgECF4AACgkQS82Hok1hUjCwZAgAiABGDrVclbtW9Z8CySUB
        m1BSpFG3oZbLDAfY+xbnyntfJ4scWSBNi5/kYcg/ACd1YoU5AIDL8PvXgRJIOTEH
        srbFs5dxRfFeil533jpKpdS1TYmCgOxGetIDjSFYwNw0MH5HRSILLhUCNER6k21f
        hjvbCGwRhpnJ34INHEjtg8zuRke5tw7IG69PL3sUXXY1rUxfdyTxvEpHyWDHzfc6
        stHPEOTSOANeksUO3SIGnVoN4xD7xdpdF/n4IxExGkD0m8N+l/kEyynZ88dv3ATI
        bopVgQ+FM7tgKQExLWxmcNTls9LIVOzYOyxYuOAsY+N0B6gMJZ71+uulH6YaP0VY
        7Q==
        =GIkq
        -----END PGP PUBLIC KEY BLOCK-----
        """;

    private static readonly Lazy<PublicKey> NtaKey = new(() => PublicKey.Parse(PublicKeyArmored, PublicKeyFingerprint));

    // テスト専用の鍵。値は設定した非同期フローの中だけで有効で、並行するほかの処理には影響しない
    private static readonly AsyncLocal<PublicKey?> TestKey = new();

    /// <summary>テスト用のデータを確かめるために、国税庁の鍵の代わりに使う鍵を設定する（null で元に戻す）。テスト専用。</summary>
    internal static void UseTestKey(string? armored) => TestKey.Value = armored is null ? null : PublicKey.Parse(armored);

    /// <summary>
    /// データと署名（.asc の中身）を受け取り、国税庁の鍵による正しい署名かを確かめる。
    /// </summary>
    public static async Task<SignatureCheck> VerifyAsync(
        string name, Stream data, Stream signature, CancellationToken cancellationToken = default) {
        Signature sig;
        try {
            using var reader = new StreamReader(signature, Encoding.ASCII);
            sig = Signature.Parse(OpenPgp.Dearmor(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false)));
        } catch (FormatException ex) {
            return new SignatureCheck(name, SignatureStatus.Invalid, Reason: $"署名ファイルを読めません（{ex.Message}）");
        } catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException) {
            return new SignatureCheck(name, SignatureStatus.Invalid, Reason: "署名ファイルを読めません（途中で切れています）");
        }
        if (sig.KeyAlgorithm != 1) {
            return new SignatureCheck(name, SignatureStatus.Invalid, sig.CreatedAt, $"対応していない署名方式です（公開鍵アルゴリズム {sig.KeyAlgorithm}）");
        }

        if (sig.HashName is not { } hashName) {
            return new SignatureCheck(name, SignatureStatus.Invalid, sig.CreatedAt, $"対応していないハッシュです（{sig.HashAlgorithm}）");
        }

        using var hash = IncrementalHash.CreateHash(hashName);
        var buffer = new byte[1 << 16];
        int n;
        while ((n = await data.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0) {
            hash.AppendData(buffer, 0, n);
        }

        hash.AppendData(sig.HashedTrailer);
        var digest = hash.GetHashAndReset();

        if (digest[0] != sig.DigestPrefix[0] || digest[1] != sig.DigestPrefix[1]) {
            return new SignatureCheck(name, SignatureStatus.Invalid, sig.CreatedAt, "データが署名と一致しません");
        }

        var key = TestKey.Value ?? NtaKey.Value;
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = key.Modulus, Exponent = key.Exponent });
        var ok = rsa.VerifyHash(digest, PadLeft(sig.RsaSignature, key.Modulus.Length), hashName, RSASignaturePadding.Pkcs1);
        return ok
            ? new SignatureCheck(name, SignatureStatus.Valid, sig.CreatedAt)
            : new SignatureCheck(name, SignatureStatus.Invalid, sig.CreatedAt, "国税庁の鍵による署名ではありません");
    }

    /// <summary>
    /// 一括ファイルの署名を確かめる。zip なら中の CSV・XML ごとに、同じ zip の中の「名前 + .asc」で確かめる。
    /// 展開済みの CSV・XML なら、同じフォルダの「ファイル名 + .asc」で確かめる。
    /// </summary>
    public static async Task<IReadOnlyList<SignatureCheck>> VerifyFileAsync(string path, CancellationToken cancellationToken = default) {
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
            return await VerifyZipAsync(path, cancellationToken).ConfigureAwait(false);
        }

        var name = Path.GetFileName(path);
        if (!File.Exists(path + ".asc")) {
            return [new SignatureCheck(name, SignatureStatus.Missing)];
        }

        await using var data = File.OpenRead(path);
        await using var asc = File.OpenRead(path + ".asc");
        return [await VerifyAsync(name, data, asc, cancellationToken).ConfigureAwait(false)];
    }

    /// <summary>zip の中の CSV・XML ごとに署名を確かめる。拡張子は見ない。</summary>
    internal static async Task<IReadOnlyList<SignatureCheck>> VerifyZipAsync(string path, CancellationToken cancellationToken) {
        var results = new List<SignatureCheck>();
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries.ToDictionary(e => e.FullName, StringComparer.Ordinal);
        foreach (var entry in entries.Values.Where(e => CorporationFile.IsDataEntry(e.FullName)).OrderBy(e => e.FullName, StringComparer.Ordinal)) {
            if (!entries.TryGetValue(entry.FullName + ".asc", out var ascEntry)) {
                results.Add(new SignatureCheck(entry.FullName, SignatureStatus.Missing));
                continue;
            }
            await using var data = entry.Open();
            await using var asc = ascEntry.Open();
            results.Add(await VerifyAsync(entry.FullName, data, asc, cancellationToken).ConfigureAwait(false));
        }
        return results;
    }

    private static byte[] PadLeft(byte[] value, int length) {
        if (value.Length >= length) {
            return value;
        }

        var padded = new byte[length];
        value.CopyTo(padded, length - value.Length);
        return padded;
    }

    /// <summary>公開鍵（v4・RSA）。expectedFingerprint を渡すと、読み込み時にフィンガープリントを確かめる。</summary>
    private sealed record PublicKey(byte[] Modulus, byte[] Exponent) {
        public static PublicKey Parse(string armored, string? expectedFingerprint = null) {
            var (tag, body) = OpenPgp.ReadPackets(OpenPgp.Dearmor(armored)).First();
            if (tag != 6 || body[0] != 4 || body[5] != 1) {
                throw new FormatException("公開鍵は v4 の RSA 鍵である必要があります。");
            }

            var pos = 6;
            var modulus = OpenPgp.ReadMpi(body, ref pos);
            var exponent = OpenPgp.ReadMpi(body, ref pos);

            // フィンガープリント = SHA-1(0x99 || 2 バイトの長さ || 公開鍵パケットの本体)
            var prefix = new byte[] { 0x99, (byte)(body.Length >> 8), (byte)body.Length };
            var fingerprint = Convert.ToHexString(SHA1.HashData([.. prefix, .. body]));
            if (expectedFingerprint is not null && fingerprint != expectedFingerprint) {
                throw new InvalidOperationException($"埋め込んだ公開鍵のフィンガープリントが掲載値と違います: {fingerprint}");
            }

            return new PublicKey(modulus, exponent);
        }
    }

    /// <summary>署名パケット（v4）。</summary>
    private sealed record Signature(
        int KeyAlgorithm, int HashAlgorithm, byte[] HashedTrailer, byte[] DigestPrefix, byte[] RsaSignature, DateTimeOffset? CreatedAt) {
        public HashAlgorithmName? HashName => this.HashAlgorithm switch {
            8 => HashAlgorithmName.SHA256,
            9 => HashAlgorithmName.SHA384,
            10 => HashAlgorithmName.SHA512,
            _ => null,
        };

        public static Signature Parse(byte[] packets) {
            var (tag, body) = OpenPgp.ReadPackets(packets).First();
            if (tag != 2) {
                throw new FormatException("署名パケットがありません");
            }

            if (body.Length < 6 || body[0] != 4) {
                throw new FormatException("v4 の署名ではありません");
            }

            if (body[1] != 0x00) {
                throw new FormatException($"バイナリ文書への署名ではありません（種類 0x{body[1]:x2}）");
            }

            var hashedLength = (body[4] << 8) | body[5];
            var hashedEnd = 6 + hashedLength;
            var created = FindCreationTime(body.AsSpan(6, hashedLength));

            // ハッシュの対象: データ || 署名パケットの先頭からハッシュ対象サブパケットの終わりまで || 0x04 0xFF || その長さ（4 バイト）
            var trailer = new byte[hashedEnd + 6];
            body.AsSpan(0, hashedEnd).CopyTo(trailer);
            trailer[hashedEnd] = 0x04;
            trailer[hashedEnd + 1] = 0xFF;
            trailer[hashedEnd + 2] = (byte)(hashedEnd >> 24);
            trailer[hashedEnd + 3] = (byte)(hashedEnd >> 16);
            trailer[hashedEnd + 4] = (byte)(hashedEnd >> 8);
            trailer[hashedEnd + 5] = (byte)hashedEnd;

            var pos = hashedEnd;
            var unhashedLength = (body[pos] << 8) | body[pos + 1];
            pos += 2 + unhashedLength;
            var prefix = body[pos..(pos + 2)];
            pos += 2;
            var rsa = OpenPgp.ReadMpi(body, ref pos);
            return new Signature(body[2], body[3], trailer, prefix, rsa, created);
        }

        private static DateTimeOffset? FindCreationTime(ReadOnlySpan<byte> subpackets) {
            var pos = 0;
            while (pos < subpackets.Length) {
                var len = OpenPgp.ReadSubpacketLength(subpackets, ref pos);
                if (len < 1 || pos + len > subpackets.Length) {
                    throw new FormatException("サブパケットが壊れています");
                }

                if ((subpackets[pos] & 0x7F) == 2 && len == 5) {
                    var seconds = (subpackets[pos + 1] << 24) | (subpackets[pos + 2] << 16) | (subpackets[pos + 3] << 8) | subpackets[pos + 4];
                    return DateTimeOffset.FromUnixTimeSeconds((uint)seconds);
                }
                pos += len;
            }
            return null;
        }
    }
}

/// <summary>OpenPGP（RFC 4880）の最小限の読み込み。</summary>
internal static class OpenPgp {
    /// <summary>ASCII armor を外して中身のバイト列を返す。</summary>
    public static byte[] Dearmor(string text) {
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        var begin = lines.FindIndex(l => l.StartsWith("-----BEGIN PGP ", StringComparison.Ordinal));
        var end = lines.FindIndex(l => l.StartsWith("-----END PGP ", StringComparison.Ordinal));
        if (begin < 0 || end < begin) {
            throw new FormatException("ASCII armor ではありません");
        }

        var i = begin + 1;
        while (i < end && lines[i].Length > 0) // ヘッダー（Version: など）は空行まで
{
            i++;
        }

        var base64 = new StringBuilder();
        for (i++; i < end; i++) {
            if (lines[i].StartsWith('=')) {
                break; // チェックサム
            }

            base64.Append(lines[i]);
        }
        try {
            return Convert.FromBase64String(base64.ToString());
        } catch (FormatException) {
            throw new FormatException("Base64 として読めません");
        }
    }

    /// <summary>パケットを順に読む（タグと本体）。</summary>
    public static IEnumerable<(int Tag, byte[] Body)> ReadPackets(byte[] data) {
        var pos = 0;
        while (pos < data.Length) {
            var header = data[pos++];
            if ((header & 0x80) == 0) {
                throw new FormatException("パケットの先頭が不正です");
            }

            int tag, length;
            if ((header & 0x40) != 0) {
                tag = header & 0x3F;
                var first = data[pos++];
                if (first < 192) {
                    length = first;
                } else if (first < 224) {
                    length = ((first - 192) << 8) + data[pos++] + 192;
                } else if (first == 255) {
                    length = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
                    pos += 4;
                } else {
                    throw new FormatException("部分長のパケットには対応していません");
                }
            } else {
                tag = (header >> 2) & 0x0F;
                switch (header & 0x03) {
                    case 0: length = data[pos]; pos += 1; break;
                    case 1: length = (data[pos] << 8) | data[pos + 1]; pos += 2; break;
                    case 2: length = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3]; pos += 4; break;
                    default: throw new FormatException("長さ不定のパケットには対応していません");
                }
            }
            if (length < 0 || pos + length > data.Length) {
                throw new FormatException("パケットの長さが不正です");
            }

            yield return (tag, data[pos..(pos + length)]);
            pos += length;
        }
    }

    /// <summary>MPI（2 バイトのビット数 + 値）を読む。</summary>
    public static byte[] ReadMpi(byte[] data, ref int pos) {
        if (pos + 2 > data.Length) {
            throw new FormatException("MPI が途中で切れています");
        }

        var bits = (data[pos] << 8) | data[pos + 1];
        var bytes = (bits + 7) / 8;
        pos += 2;
        if (pos + bytes > data.Length) {
            throw new FormatException("MPI が途中で切れています");
        }

        var value = data[pos..(pos + bytes)];
        pos += bytes;
        return value;
    }

    /// <summary>サブパケットの長さを読む。</summary>
    public static int ReadSubpacketLength(ReadOnlySpan<byte> data, ref int pos) {
        var first = data[pos++];
        if (first < 192) {
            return first;
        }

        if (first < 255) {
            return ((first - 192) << 8) + data[pos++] + 192;
        }

        var len = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
        pos += 4;
        return len;
    }
}
