using System.IO.Compression;
using System.Text;

namespace HoujinBangou.Tests;

public class BulkFileSignatureTests : IDisposable {
    private static readonly string SignedZip = TestData.SignedZip;

    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-sig-tests").FullName;

    public BulkFileSignatureTests() => TestData.UseTestKey();

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    /// <summary>署名済み zip を展開して、CSV と .asc を一時フォルダに置く。</summary>
    private (string Csv, string Asc) Extract() {
        ZipFile.ExtractToDirectory(SignedZip, this._dir);
        return (Path.Combine(this._dir, "diff_20261208.csv"), Path.Combine(this._dir, "diff_20261208.csv.asc"));
    }

    [Fact]
    public async Task Signed_zip_is_valid() {
        var checks = await BulkFileSignature.VerifyFileAsync(SignedZip);

        var check = Assert.Single(checks);
        Assert.Equal("diff_20261208.csv", check.Name);
        Assert.Equal(SignatureStatus.Valid, check.Status);
        Assert.Equal(new DateOnly(2026, 12, 8), DateOnly.FromDateTime(check.SignedAt!.Value.UtcDateTime));
    }

    [Fact]
    public async Task Signature_by_other_key_is_invalid_with_nta_key() {
        BulkFileSignature.UseTestKey(null); // 実際に使うときと同じ、国税庁の鍵

        var check = Assert.Single(await BulkFileSignature.VerifyFileAsync(SignedZip));

        Assert.Equal(SignatureStatus.Invalid, check.Status);
        Assert.Equal("国税庁の鍵による署名ではありません", check.Reason);
    }

    [Fact]
    public async Task Extracted_csv_with_asc_is_valid_and_without_asc_is_missing() {
        var (csv, asc) = this.Extract();
        Assert.Equal(SignatureStatus.Valid, Assert.Single(await BulkFileSignature.VerifyFileAsync(csv)).Status);

        File.Delete(asc);
        Assert.Equal(SignatureStatus.Missing, Assert.Single(await BulkFileSignature.VerifyFileAsync(csv)).Status);
    }

    [Fact]
    public async Task Modified_data_is_invalid() {
        var (csv, asc) = this.Extract();
        var bytes = File.ReadAllBytes(csv);
        bytes[100] ^= 0x01; // 1 ビットだけ変える
        File.WriteAllBytes(csv, bytes);

        var check = Assert.Single(await BulkFileSignature.VerifyFileAsync(csv));

        Assert.Equal(SignatureStatus.Invalid, check.Status);
        Assert.NotNull(check.Reason);
    }

    [Fact]
    public async Task Modified_data_inside_zip_is_invalid() {
        var (csv, asc) = this.Extract();
        File.AppendAllText(csv, "301,9999999999999\n");
        var zip = Path.Combine(this._dir, "tampered", "diff_20261208.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
            archive.CreateEntryFromFile(csv, "diff_20261208.csv");
            archive.CreateEntryFromFile(asc, "diff_20261208.csv.asc");
        }

        Assert.Equal(SignatureStatus.Invalid, Assert.Single(await BulkFileSignature.VerifyFileAsync(zip)).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-----BEGIN PGP SIGNATURE-----\n\nAAAA\n-----END PGP SIGNATURE-----\n")]
    [InlineData("-----BEGIN PGP SIGNATURE-----\n\niQEzBAABCAAd\n-----END PGP SIGNATURE-----\n")]
    public async Task Broken_signature_file_is_invalid(string asc) {
        var check = await BulkFileSignature.VerifyAsync(
            "x.csv", new MemoryStream([1, 2, 3]), new MemoryStream(Encoding.ASCII.GetBytes(asc)));

        Assert.Equal(SignatureStatus.Invalid, check.Status);
        Assert.Contains("署名ファイルを読めません", check.Reason);
    }

    [Fact]
    public async Task Verifier_reports_invalid_signature_as_problem() {
        var (csv, _) = this.Extract();
        File.AppendAllText(csv, "\n");

        var v = await BulkFileVerifier.VerifyAsync([BulkFileName.TryParse(csv)!]);

        Assert.False(v.IsValid);
        Assert.Contains(v.Problems, p => p.Contains("署名が正しくありません"));
    }

    [Fact]
    public async Task Cli_check_verify_shows_signature_ok() {
        var stdout = new StringWriter();
        var exit = await HoujinBangou.Cli.CliApp.RunAsync(
            ["check", SignedZip, "--all-date", "2026-12-07", "--until", "2026-12-08", "--today", "2026-12-09", "--verify"],
            stdout, new StringWriter(), _ => null);

        Assert.Equal(0, exit);
        Assert.Contains("（300 行、署名 OK）", stdout.ToString());
    }
}
