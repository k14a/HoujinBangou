namespace HoujinBangou.Tests;

public class CorporationChangesTests
{
    private static async Task<List<Corporation>> ReadDiffExcerptAsync()
    {
        var list = new List<Corporation>();
        await foreach (var c in CorporationFile.ReadAsync(TestData.Path("bulk/diff_utf8_excerpt.csv")))
            list.Add(c);
        return list;
    }

    private static async Task<List<CorporationChange>> GroupAsync(IEnumerable<Corporation> rows)
    {
        var list = new List<CorporationChange>();
        await foreach (var c in CorporationChanges.GroupAsync(ToAsync(rows)))
            list.Add(c);
        return list;
    }

    private static async IAsyncEnumerable<Corporation> ToAsync(IEnumerable<Corporation> rows)
    {
        foreach (var r in rows)
        {
            await Task.Yield();
            yield return r;
        }
    }

    private static Corporation Row(int seq, string number, bool latest) =>
        new() { SequenceNumber = seq, CorporateNumber = number, Latest = latest };

    [Fact]
    public async Task Groups_diff_rows_by_corporation()
    {
        var rows = await ReadDiffExcerptAsync();

        var changes = await GroupAsync(rows);

        Assert.Equal(4, changes.Count);
        Assert.Equal(rows.Select(r => r.CorporateNumber).Distinct(), changes.Select(c => c.CorporateNumber));

        var corrected = changes.Single(c => c.CorporateNumber == "2130001071100");
        Assert.Equal(384, corrected.Latest.SequenceNumber);
        Assert.Equal("京都府", corrected.Latest.PrefectureName);
        Assert.Equal([380, 381, 382, 383], corrected.History.Select(c => c.SequenceNumber));
        Assert.Equal([380, 381, 382, 383, 384], corrected.Rows.Select(c => c.SequenceNumber));

        var single = changes.First();
        Assert.Empty(single.History);
        Assert.Equal([single.Latest], single.Rows);
    }

    [Fact]
    public async Task Sync_and_async_give_same_result()
    {
        var rows = await ReadDiffExcerptAsync();
        var sync = CorporationChanges.Group(rows).ToList();
        var async = await GroupAsync(rows);
        Assert.Equal(sync.Select(c => (c.CorporateNumber, c.Latest, c.Rows.Count)), async.Select(c => (c.CorporateNumber, c.Latest, c.Rows.Count)));
    }

    [Fact]
    public async Task Empty_input_gives_nothing()
    {
        Assert.Empty(await GroupAsync([]));
    }

    [Fact]
    public async Task Rows_of_same_corporation_apart_is_an_error()
    {
        var rows = new[] { Row(1, "1000000000001", true), Row(2, "1000000000002", true), Row(3, "1000000000001", true) };
        var ex = await Assert.ThrowsAsync<FormatException>(() => GroupAsync(rows));
        Assert.Contains("1000000000001", ex.Message);
        Assert.Contains("3", ex.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Corporation_without_exactly_one_latest_row_is_an_error(bool first, bool second)
    {
        var rows = new[] { Row(1, "1000000000001", first), Row(2, "1000000000001", second) };
        var ex = await Assert.ThrowsAsync<FormatException>(() => GroupAsync(rows));
        Assert.Contains("latest", ex.Message);
    }
}
