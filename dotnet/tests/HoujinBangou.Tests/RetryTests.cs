using System.Net;
using System.Net.Sockets;
using System.Text;
using HoujinBangou.Cli;

namespace HoujinBangou.Tests;

public class RetryTests {
    private const string Number = "7000012050002";

    private static HoujinBangouClient CreateClient(FakeHandler handler, List<HoujinBangouRetry> retries, int maxRetries = 3)
        => new(new HttpClient(handler), new HoujinBangouClientOptions {
            ApplicationId = "SECRETAPPID99",
            MaxRetries = maxRetries,
            RetryDelay = TimeSpan.Zero,
            Retrying = retries.Add,
        });

    private static TaskCanceledException Timeout() => new("timeout", new TimeoutException());

    [Fact]
    public async Task Transient_failures_are_retried_with_the_same_request() {
        var handler = new FakeHandler()
            .Throw(new HttpRequestException("接続できません"))
            .Throw(Timeout())
            .Respond(HttpStatusCode.ServiceUnavailable, [])
            .RespondXml("num_two.xml");
        var retries = new List<HoujinBangouRetry>();
        using var client = CreateClient(handler, retries);

        var r = await client.GetByNumberAsync(Number);

        Assert.Equal(2, r.Corporations.Count);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Single(handler.Requests.Distinct());
        Assert.Equal([1, 2, 3], retries.Select(x => x.Attempt));
        Assert.IsType<HttpRequestException>(retries[0].Exception);
        Assert.All(retries, x => Assert.DoesNotContain("SECRETAPPID99", x.ToString()));
    }

    /// <summary>応答の本文が途中で切れたとき（1 回目）と、途中で止まったとき（2 回目）も再試行する。</summary>
    [Fact]
    public async Task Broken_or_stalled_body_is_retried() {
        var body = Encoding.UTF8.GetBytes(TestData.Read("num_two.xml"));
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/xml\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var stalled = new List<TcpClient>();
        var server = Task.Run(async () => {
            for (var i = 0; i < 3; i++) {
                var tcp = await listener.AcceptTcpClientAsync();
                var stream = tcp.GetStream();
                _ = await stream.ReadAsync(new byte[4096]);
                await stream.WriteAsync(header);
                await stream.WriteAsync(i == 2 ? body : body.AsMemory(0, 200));
                if (i == 1) {
                    stalled.Add(tcp);
                } else {
                    tcp.Dispose();
                }
            }
        });
        var retries = new List<HoujinBangouRetry>();
        using var client = new HoujinBangouClient(new HttpClient { Timeout = TimeSpan.FromSeconds(1) }, new HoujinBangouClientOptions {
            ApplicationId = "TESTAPPID0001",
            BaseAddress = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/"),
            RetryDelay = TimeSpan.Zero,
            Retrying = retries.Add,
        });

        var r = await client.GetByNumberAsync(Number);
        await server;
        stalled.ForEach(t => t.Dispose());

        Assert.Equal(2, r.Corporations.Count);
        Assert.IsType<HttpRequestException>(retries[0].Exception);
        Assert.IsType<TimeoutException>(retries[1].Exception.InnerException);
    }

    [Fact]
    public async Task Last_error_is_thrown_after_max_retries() {
        var handler = new FakeHandler()
            .Respond(HttpStatusCode.BadGateway, [])
            .Respond(HttpStatusCode.BadGateway, [])
            .Respond(HttpStatusCode.InternalServerError, []);
        using var client = CreateClient(handler, [], maxRetries: 2);

        var ex = await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync(Number));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)] // 短時間の大量アクセスによる制限。繰り返すと悪化する
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Other_errors_are_not_retried(HttpStatusCode status) {
        var handler = new FakeHandler().Respond(status, []);
        var retries = new List<HoujinBangouRetry>();
        using var client = CreateClient(handler, retries);

        await Assert.ThrowsAsync<HoujinBangouApiException>(() => client.GetByNumberAsync(Number));

        Assert.Single(handler.Requests);
        Assert.Empty(retries);
    }

    [Fact]
    public async Task Cancellation_while_waiting_stops_the_retry() {
        var handler = new FakeHandler().Respond(HttpStatusCode.ServiceUnavailable, []);
        using var cts = new CancellationTokenSource();
        using var client = new HoujinBangouClient(new HttpClient(handler), new HoujinBangouClientOptions {
            ApplicationId = "TESTAPPID0001",
            RetryDelay = TimeSpan.FromMinutes(1),
            Retrying = _ => cts.Cancel(),
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetByNumberAsync(Number, cancellationToken: cts.Token));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public void Delay_doubles_and_is_not_shorter_than_the_request_interval() {
        static double[] Delays(HoujinBangouClientOptions options) {
            using var client = new HoujinBangouClient(options);
            return [.. Enumerable.Range(1, 3).Select(i => client.GetRetryDelay(i).TotalSeconds)];
        }

        Assert.Equal([2, 4, 8], Delays(new() { ApplicationId = "X" }));
        Assert.Equal([5, 5, 8], Delays(new() { ApplicationId = "X", DivisionRequestInterval = TimeSpan.FromSeconds(5) }));
    }

    [Fact]
    public void Negative_options_are_rejected() {
        Assert.Throws<ArgumentException>(() => new HoujinBangouClient(new() { ApplicationId = "X", MaxRetries = -1 }));
        Assert.Throws<ArgumentException>(() => new HoujinBangouClient(new() { ApplicationId = "X", RetryDelay = TimeSpan.FromSeconds(-1) }));
    }

    [Fact]
    public async Task Cli_reports_each_retry_and_the_timeout() {
        var handler = new FakeHandler().Respond(HttpStatusCode.ServiceUnavailable, []).Throw(Timeout()).Throw(Timeout()).Throw(Timeout());
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await CliApp.RunAsync(["num", Number], stdout, stderr, _ => "SECRETAPPID99",
            o => new HoujinBangouClient(new HttpClient(handler), new HoujinBangouClientOptions {
                ApplicationId = o.ApplicationId, RetryDelay = TimeSpan.Zero, Retrying = o.Retrying,
            }));

        Assert.Equal(CliApp.ExitError, exit);
        Assert.Empty(stdout.ToString());
        var err = stderr.ToString();
        Assert.Contains("(HTTP 503)", err);
        Assert.Contains("0 秒後に再試行します（1/3）。", err);
        Assert.Contains("注意: 法人番号Web-APIから時間内に応答がありませんでした。 0 秒後に再試行します（3/3）。", err);
        Assert.Contains("エラー: 法人番号Web-APIから時間内に応答がありませんでした。", err);
        Assert.DoesNotContain("SECRETAPPID99", err);
    }
}
