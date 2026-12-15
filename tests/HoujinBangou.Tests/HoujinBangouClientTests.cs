using System.Net;
using System.Text;

namespace HoujinBangou.Tests;

public class HoujinBangouClientTests
{
    [Fact]
    public async Task Num_builds_request_and_parses_response()
    {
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
    public async Task Num_validates_before_sending()
    {
        var handler = new FakeHandler();
        using var client = handler.CreateClient();

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetByNumberAsync(Array.Empty<string>()));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetByNumberAsync("123"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.GetByNumberAsync(Enumerable.Repeat("7000012050002", 11)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Diff_builds_request_with_conditions()
    {
        var handler = new FakeHandler().RespondXml("diff_page1.xml");
        using var client = handler.CreateClient();

        await client.GetDiffAsync(new DiffQuery
        {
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

    [Fact]
    public async Task Name_encodes_japanese_and_omits_unset_options()
    {
        var handler = new FakeHandler().RespondXml("empty.xml");
        using var client = handler.CreateClient();

        await client.SearchByNameAsync(new NameQuery { Name = "国税 商事&Co" });

        var uri = handler.Requests.Single();
        Assert.Contains("name=%E5%9B%BD%E7%A8%8E%20%E5%95%86%E4%BA%8B%26Co", uri.AbsoluteUri);
        var q = QueryString.Parse(uri);
        Assert.Equal("国税 商事&Co", q["name"]);
        foreach (var key in new[] { "mode", "target", "address", "kind", "change", "close", "from", "to" })
            Assert.False(q.ContainsKey(key), key);
        Assert.Equal("1", q["divide"]);
    }

    [Fact]
    public async Task Name_sends_all_options()
    {
        var handler = new FakeHandler().RespondXml("empty.xml");
        using var client = handler.CreateClient();

        await client.SearchByNameAsync(new NameQuery
        {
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
    public async Task GetAllDiff_follows_divisions()
    {
        var handler = new FakeHandler().RespondXml("diff_page1.xml").RespondXml("diff_page2.xml");
        using var client = handler.CreateClient();

        var names = new List<string?>();
        await foreach (var c in client.GetAllDiffAsync(new DiffQuery { From = new(2026, 12, 1), To = new(2026, 12, 1) }))
            names.Add(c.Name);

        Assert.Equal(["分割テスト1", "分割テスト2"], names);
        Assert.Equal(["1", "2"], handler.Requests.Select(u => QueryString.Parse(u)["divide"]));
    }

    [Fact]
    public async Task Error_400_is_parsed_into_code_and_message()
    {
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
    public async Task Error_body_in_shift_jis_is_decoded()
    {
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
    public async Task Error_without_body_has_helpful_message(HttpStatusCode status, string expected)
    {
        var handler = new FakeHandler().Respond(status, []);
        using var client = handler.CreateClient("SECRETAPPID99");

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync("7000012050002"));

        Assert.Equal(status, ex.StatusCode);
        Assert.Null(ex.ErrorCode);
        Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain("SECRETAPPID99", ex.ToString());
    }

    [Fact]
    public void Options_from_environment_requires_value()
    {
        const string name = "HOUJIN_BANGOU_TEST_UNSET_VARIABLE";
        Environment.SetEnvironmentVariable(name, null);
        Assert.Throws<InvalidOperationException>(() => HoujinBangouClientOptions.FromEnvironment(name));

        Environment.SetEnvironmentVariable(name, " ABC ");
        try
        {
            Assert.Equal("ABC", HoujinBangouClientOptions.FromEnvironment(name).ApplicationId);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}
