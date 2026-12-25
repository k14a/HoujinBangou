using System.Net;
using System.Text;

namespace HoujinBangou.Tests;

public class HoujinBangouClientTests {
    [Fact]
    public async Task Num_builds_request_and_parses_response() {
        var handler = new FakeHandler().RespondXml("num_two.xml");
        using var client = handler.CreateClient();

        var r = await client.GetByNumberAsync(["7000012050002", "1180301018771"], includeHistory: true);

        Assert.Equal(2, r.Corporations.Count);
        var uri = handler.Requests.Single();
        Assert.Equal("https://api.houjin-bangou.nta.go.jp/4/num", uri.GetLeftPart(UriPartial.Path));
        var q = QueryString.Parse(uri);
        Assert.Equal("TESTAPPID0001", q["id"]);
        Assert.Equal("7000012050002,1180301018771", q["number"]);
        Assert.Equal("1", q["history"]);
        Assert.Equal("12", q["type"]);
    }

    [Fact]
    public async Task Num_validates_before_sending() {
        var handler = new FakeHandler();
        using var client = handler.CreateClient();

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetByNumberAsync(Array.Empty<string>()));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetByNumberAsync("123"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.GetByNumberAsync(Enumerable.Repeat("7000012050002", 11)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Diff_builds_request_with_conditions() {
        var handler = new FakeHandler().RespondXml("diff_page1.xml");
        using var client = handler.CreateClient();

        await client.GetDiffAsync(new DiffQuery {
            From = new DateOnly(2026, 12, 1),
            To = new DateOnly(2026, 12, 14),
            Address = "13",
            Kinds = [CorporationCategory.RegisteredCorporation, CorporationCategory.Other],
            Divide = 3,
        });

        var uri = handler.Requests.Single();
        Assert.EndsWith("/4/diff", uri.AbsolutePath);
        var q = QueryString.Parse(uri);
        Assert.Equal("2026-12-01", q["from"]);
        Assert.Equal("2026-12-14", q["to"]);
        Assert.Equal("13", q["address"]);
        Assert.Equal("03,04", q["kind"]);
        Assert.Equal("3", q["divide"]);
        Assert.Equal("12", q["type"]);
    }

    [Theory]
    [InlineData("2026-10-01", "2026-11-19", "2026-11-20")]
    [InlineData("2026-02-01", "2026-03-22", "2026-03-23")]
    public async Task Diff_accepts_50_days_including_both_ends(string from, string lastAllowed, string firstRejected) {
        var handler = new FakeHandler().RespondXml("empty.xml");
        using var client = handler.CreateClient();
        var query = new DiffQuery { From = DateOnly.Parse(from), To = DateOnly.Parse(lastAllowed) };

        await client.GetDiffAsync(query);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => client.GetDiffAsync(query with { To = DateOnly.Parse(firstRejected) }));

        Assert.Contains("指定は 51 日間", ex.Message);
        Assert.Contains($"終了日は {lastAllowed} まで", ex.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Name_encodes_japanese_and_omits_unset_options() {
        var handler = new FakeHandler().RespondXml("empty.xml");
        using var client = handler.CreateClient();

        await client.SearchByNameAsync(new NameQuery { Name = "国税 商事&Co" });

        var uri = handler.Requests.Single();
        Assert.Contains("name=%E5%9B%BD%E7%A8%8E%20%E5%95%86%E4%BA%8B%26Co", uri.AbsoluteUri);
        var q = QueryString.Parse(uri);
        Assert.Equal("国税 商事&Co", q["name"]);
        foreach (var key in new[] { "mode", "target", "address", "kind", "change", "close", "from", "to" }) {
            Assert.False(q.ContainsKey(key), key);
        }

        Assert.Equal("1", q["divide"]);
    }

    [Fact]
    public async Task Name_sends_all_options() {
        var handler = new FakeHandler().RespondXml("empty.xml");
        using var client = handler.CreateClient();

        await client.SearchByNameAsync(new NameQuery {
            Name = "サンプル",
            Mode = NameSearchMode.Partial,
            Target = NameSearchTarget.English,
            Address = "13101",
            Kinds = [CorporationCategory.NationalOrgan],
            IncludeHistory = true,
            IncludeClosed = false,
            AssignedFrom = new DateOnly(2015, 10, 5),
            AssignedTo = new DateOnly(2020, 1, 1),
        });

        var q = QueryString.Parse(handler.Requests.Single());
        Assert.Equal("2", q["mode"]);
        Assert.Equal("3", q["target"]);
        Assert.Equal("13101", q["address"]);
        Assert.Equal("01", q["kind"]);
        Assert.Equal("1", q["change"]);
        Assert.Equal("0", q["close"]);
        Assert.Equal("2015-10-05", q["from"]);
        Assert.Equal("2020-01-01", q["to"]);
    }

    [Fact]
    public async Task GetAllDiff_follows_divisions() {
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");
        using var client = handler.CreateClient();

        var names = new List<string?>();
        await foreach (var c in client.GetAllDiffAsync(new DiffQuery { From = new(2026, 12, 1), To = new(2026, 12, 1) })) {
            names.Add(c.Name);
        }

        Assert.Equal(["分割テスト1", "分割テスト2"], names);
        Assert.Equal(["1", "2"], handler.Requests.Select(u => QueryString.Parse(u)["divide"]));
    }

    [Fact]
    public async Task Error_400_is_parsed_into_code_and_message() {
        var body = Encoding.UTF8.GetBytes("041,法人番号は10件以内で指定してください。");
        var handler = new FakeHandler().Respond(HttpStatusCode.BadRequest, body);
        using var client = handler.CreateClient("SECRETAPPID99");

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("041", ex.ErrorCode);
        Assert.Equal("法人番号は10件以内で指定してください。", ex.ApiMessage);
        Assert.DoesNotContain("SECRETAPPID99", ex.ToString());
    }

    [Fact]
    public async Task Error_400_with_multiple_lines_keeps_all_errors() {
        var handler = new FakeHandler().Respond(HttpStatusCode.BadRequest, File.ReadAllBytes(TestData.Path("api/error_400_multiple.csv")));
        using var client = handler.CreateClient();

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Equal(["013", "051", "063"], ex.Errors.Select(e => e.Code));
        Assert.Equal("所在地は2桁又は5桁で指定してください。", ex.Errors[1].Message);
        Assert.Equal("013", ex.ErrorCode);
        Assert.Equal("取得期間開始日は2015-12-01以降を指定してください。", ex.ApiMessage);
        Assert.Equal(
            "法人番号Web-APIがエラーを返しました (HTTP 400, 3 件): 013 取得期間開始日は2015-12-01以降を指定してください。 / "
            + "051 所在地は2桁又は5桁で指定してください。 / 063 法人種別の項目値が正しくありません。",
            ex.Message);
    }

    [Fact]
    public async Task Html_error_body_has_no_error_code() {
        var handler = new FakeHandler().Respond(HttpStatusCode.NotFound, Encoding.UTF8.GetBytes("<html>\r\n<title>404 Not Found</title></html>"));
        using var client = handler.CreateClient();

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Null(ex.ErrorCode);
        Assert.Empty(ex.Errors);
        Assert.Contains("アプリケーションID", ex.Message);
    }

    [Fact]
    public async Task Real_api_responses_are_parsed() {
        var handler = new FakeHandler().RespondXml("api/num.xml").RespondXml("api/num_not_found.xml").RespondXml("api/diff_page1_excerpt.xml");
        using var client = handler.CreateClient();

        var num = await client.GetByNumberAsync("7000012050002");
        Assert.Equal("国税庁", Assert.Single(num.Corporations).Name);

        var notFound = await client.GetByNumberAsync("1234567890123");
        Assert.Equal(0, notFound.Count);
        Assert.Empty(notFound.Corporations);

        var diff = await client.GetDiffAsync(new DiffQuery { From = new(2026, 12, 8), To = new(2026, 12, 8) });
        Assert.Equal((2186, 1, 2), (diff.Count, diff.DivideNumber, diff.DivideSize));
        Assert.True(diff.HasNextDivision);
        Assert.Equal(3, diff.Corporations.Count);
        Assert.Contains(diff.Corporations, c => !c.Latest);
    }

    [Fact]
    public async Task Error_body_in_shift_jis_is_decoded() {
        var sjis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        var handler = new FakeHandler().Respond(HttpStatusCode.BadRequest, sjis.GetBytes("100,商号又は名称が指定されていません。"));
        using var client = handler.CreateClient();

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Equal("100", ex.ErrorCode);
        Assert.Equal("商号又は名称が指定されていません。", ex.ApiMessage);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "アクセスが制限")]
    [InlineData(HttpStatusCode.NotFound, "アプリケーションID")]
    [InlineData(HttpStatusCode.InternalServerError, "障害")]
    public async Task Error_without_body_has_helpful_message(HttpStatusCode status, string expected) {
        var handler = new FakeHandler().Respond(status, []);
        using var client = handler.CreateClient("SECRETAPPID99");

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Equal(status, ex.StatusCode);
        Assert.Null(ex.ErrorCode);
        Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain("SECRETAPPID99", ex.ToString());
    }

    [Fact]
    public void Options_from_environment_requires_value() {
        const string name = "HOUJIN_BANGOU_TEST_UNSET_VARIABLE";
        Environment.SetEnvironmentVariable(name, null);
        Assert.Throws<InvalidOperationException>(() => HoujinBangouClientOptions.FromEnvironment(name));

        Environment.SetEnvironmentVariable(name, " ABC ");
        try {
            Assert.Equal("ABC", HoujinBangouClientOptions.FromEnvironment(name).ApplicationId);
        } finally {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
