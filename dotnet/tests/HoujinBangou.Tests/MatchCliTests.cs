using System.Text;
using System.Text.Json;
using HoujinBangou.Cli;

namespace HoujinBangou.Tests;

/// <summary>会社名の一覧から法人番号を探す houjin match。testdata/match/ の法人はすべて架空。</summary>
public sealed class MatchCliTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("houjin-test-").FullName;

    private static string AllFile => TestData.Path("match/00_zenkoku_all_20261130.csv");
    private static string DiffFile => TestData.Path("match/diff_20261201.csv");

    public void Dispose() => Directory.Delete(this._dir, recursive: true);

    private string Write(string name, string text, Encoding? encoding = null) {
        var path = Path.Combine(this._dir, name);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args) {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await CliApp.RunAsync(args, stdout, stderr, _ => null);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private async Task<JsonElement> MatchOne(string name, string address) {
        var list = this.Write("one.json", JsonSerializer.Serialize(new[] { new { name, address } }));
        var (exit, output, _) = await Run("match", AllFile, "--list", list);
        Assert.Equal(CliApp.ExitOk, exit);
        return JsonDocument.Parse(output).RootElement[0];
    }

    [Fact]
    public async Task Shared_cases() {
        // 差分を先に指定しても、日付の順に読む
        var (exit, output, err) = await Run("match", DiffFile, AllFile, "--list", TestData.Path("match/list.csv"), "-f", "csv");
        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Equal(File.ReadAllText(TestData.Path("match/expected.csv")), output);
        Assert.Contains("会社名が空欄の行が 1 件", err);
        Assert.Contains("21 件のうち、決定 10 件、要確認 9 件、該当なし 2 件", err);
    }

    [Theory]
    [InlineData("東京都千代田区架空町1-2-3", "8999900000001")]
    [InlineData("東京都千代田区架空町１丁目２番３号", "8999900000001")]
    [InlineData("東京都千代田区架空町一丁目2－3 別のビル2F", "8999900000001")]
    [InlineData("1000000 千代田区 架空町 1ー2ー4", "7999900000002")]
    [InlineData("大阪府北区架空西1-1-1", "6999900000003")]
    public async Task Address_notations(string address, string expected) {
        var result = await this.MatchOne("株式会社架空商事", address);
        Assert.Equal(NameMatcher.Matched, result.GetProperty("result").GetString());
        Assert.Equal(expected, result.GetProperty("candidates")[0].GetProperty("corporateNumber").GetString());
    }

    [Theory]
    [InlineData("二十三丁目4番地の5", "23-4-5")]
    [InlineData("大字見本十丁目6", "見本10-6")]
    [InlineData("例町20番1号2階", "例町20-1")]
    [InlineData("例町3番65号1008号室", "例町3-65")]
    [InlineData("例町", "例町")]
    [InlineData(null, "")]
    public void Street_is_normalized(string? value, string expected) => Assert.Equal(expected, AddressIndex.Street(value));

    [Fact]
    public async Task Candidates_are_limited() {
        var list = this.Write("a.csv", "株式会社架空商事\n");
        var (_, output, _) = await Run("match", AllFile, "--list", list, "--max-candidates", "2");
        var item = JsonDocument.Parse(output).RootElement[0];
        Assert.Equal(1, item.GetProperty("row").GetInt32());
        Assert.Equal(3, item.GetProperty("candidateCount").GetInt32());
        Assert.Equal(2, item.GetProperty("candidates").GetArrayLength());
    }

    [Theory]
    [InlineData("a.csv", "取引先,場所\n架空商事(有),千代田区\n")]
    [InlineData("a.tsv", "取引先\t場所\n架空商事(有)\t千代田区\n")]
    [InlineData("a.json", """[{"取引先": "架空商事(有)", "場所": "千代田区"}]""")]
    public async Task Columns_can_be_specified(string name, string text) {
        var (exit, output, _) = await Run(
            "match", AllFile, "--list", this.Write(name, text), "--name-column", "取引先", "--address-column", "場所", "-f", "tsv");
        Assert.Equal(CliApp.ExitOk, exit);
        Assert.Contains("\t決定\t\t1\t5999900000004\t", output);
    }

    [Theory]
    [InlineData("a,b\nx,y\n", null, "会社名の列が分かりません。--name-column で列名を指定してください")]
    [InlineData("会社名,b\nx,y\n", "--name-column=c", "列「c」がありません")]
    [InlineData("会社名,b\nx,y\n", "--address-column=c", "列「c」がありません")]
    [InlineData("会社名,住所\n,y\n", null, "探す会社名がありません")]
    public async Task List_errors(string text, string? option, string expected) {
        string[] args = ["match", AllFile, "--list", this.Write("a.csv", text), .. option is null ? Array.Empty<string>() : [option]];
        var (exit, output, err) = await Run(args);
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Equal("", output);
        Assert.Contains(expected, err);
    }

    [Fact]
    public async Task List_is_required() {
        var (exit, _, err) = await Run("match", AllFile);
        Assert.Equal(CliApp.ExitUsage, exit);
        Assert.Contains("--list", err);
    }

    [Theory]
    [InlineData(".csv")]
    [InlineData(".tsv")]
    [InlineData(".json")]
    public async Task Template_can_be_read(string ext) {
        var path = Path.Combine(this._dir, "names" + ext);
        Assert.Equal(CliApp.ExitOk, (await Run("template", path, "--names")).Exit);
        var (exit, output, _) = await Run("match", AllFile, "--list", path);
        Assert.Equal(CliApp.ExitOk, exit);
        var item = JsonDocument.Parse(output).RootElement[0];
        Assert.Equal("国税庁", item.GetProperty("inputName").GetString());
        Assert.Equal("東京都千代田区霞が関3-1-1", item.GetProperty("inputAddress").GetString());
    }
}
