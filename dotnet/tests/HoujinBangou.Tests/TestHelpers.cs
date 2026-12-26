using System.Net;
using System.Text;

namespace HoujinBangou.Tests;

internal static class TestData {
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "TestData", name);
    public static string Read(string name) => File.ReadAllText(Path(name));

    /// <summary>架空の法人を、テスト専用の鍵で署名した差分ファイル（Unicode 版 CSV と .asc）。</summary>
    public static string SignedZip => Path("bulk/signed/diff_20261208.zip");

    /// <summary>SignedZip を正しい署名とみなすように、テスト専用の鍵を使う。</summary>
    public static void UseTestKey() => BulkFileSignature.UseTestKey(Read("bulk/signed/test_key.asc"));
}

/// <summary>リクエストを記録し、用意した応答を順に返すハンドラー。</summary>
internal sealed class FakeHandler : HttpMessageHandler {
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();
    public List<Uri> Requests { get; } = [];

    public FakeHandler RespondXml(string testDataName) {
        var xml = TestData.Read(testDataName);
        this._responses.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(xml, Encoding.UTF8, "application/xml"),
        });
        return this;
    }

    public FakeHandler Respond(HttpStatusCode status, byte[] body) {
        this._responses.Enqueue(_ => new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        return this;
    }

    public FakeHandler Throw(Exception exception) {
        this._responses.Enqueue(_ => throw exception);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        this.Requests.Add(request.RequestUri!);
        if (this._responses.Count == 0) {
            throw new InvalidOperationException("想定外のリクエスト: " + request.RequestUri);
        }

        return Task.FromResult(this._responses.Dequeue()(request));
    }

    public HoujinBangouClient CreateClient(string appId = "TESTAPPID0001")
        => new(new HttpClient(this), new HoujinBangouClientOptions { ApplicationId = appId, MaxRetries = 0 });
}

internal static class QueryString {
    public static Dictionary<string, string> Parse(Uri uri)
        => uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
}
