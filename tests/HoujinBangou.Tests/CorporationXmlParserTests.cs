namespace HoujinBangou.Tests;

public class CorporationXmlParserTests
{
    [Fact]
    public void Parses_header_and_all_fields()
    {
        var r = CorporationXmlParser.Parse(TestData.Read("num_two.xml"));

        Assert.Equal(new DateOnly(2026, 12, 14), r.LastUpdateDate);
        Assert.Equal(2, r.Count);
        Assert.Equal(1, r.DivideNumber);
        Assert.Equal(1, r.DivideSize);
        Assert.False(r.HasNextDivision);
        Assert.Equal(2, r.Corporations.Count);

        var a = r.Corporations[0];
        Assert.Equal(1, a.SequenceNumber);
        Assert.Equal("7000012050002", a.CorporateNumber);
        Assert.Equal("01", a.Process);
        Assert.False(a.Correct);
        Assert.Equal(new DateOnly(2018, 4, 2), a.UpdateDate);
        Assert.Equal("架空商事株式会社", a.Name);
        Assert.Null(a.NameImageId);
        Assert.Equal("301", a.Kind);
        Assert.Equal("13", a.PrefectureCode);
        Assert.Equal("101", a.CityCode);
        Assert.Equal("1000000", a.PostCode);
        Assert.Null(a.CloseDate);
        Assert.Null(a.CloseCause);
        Assert.True(a.Latest);
        Assert.Equal("Kakuu Shoji Co., Ltd.", a.EnName);
        Assert.Equal("カクウショウジ", a.Furigana);
        Assert.False(a.Hihyoji);
    }

    [Fact]
    public void Parses_closed_corporation_and_escaped_text()
    {
        var b = CorporationXmlParser.Parse(TestData.Read("num_two.xml")).Corporations[1];

        Assert.Equal("合同会社サンプル & パートナーズ", b.Name);
        Assert.Equal("21", b.Process);
        Assert.True(b.Correct);
        Assert.Equal(new DateOnly(2024, 6, 1), b.CloseDate);
        Assert.Equal("11", b.CloseCause);
        Assert.Equal("7000012050002", b.SuccessorCorporateNumber);
        Assert.False(b.Latest);
        Assert.True(b.Hihyoji);
    }

    [Fact]
    public void Parses_empty_result()
    {
        var r = CorporationXmlParser.Parse(TestData.Read("empty.xml"));
        Assert.Equal(0, r.Count);
        Assert.Empty(r.Corporations);
    }

    [Fact]
    public async Task Parses_from_stream()
    {
        await using var fs = File.OpenRead(TestData.Path("diff_page1.xml"));
        var r = await CorporationXmlParser.ParseAsync(fs);
        Assert.True(r.HasNextDivision);
        Assert.Equal("分割テスト1", r.Corporations.Single().Name);
    }

    [Fact]
    public void Rejects_unexpected_root()
    {
        Assert.Throws<FormatException>(() => CorporationXmlParser.Parse("<foo/>"));
    }

    [Fact]
    public void Rejects_dtd()
    {
        const string xml = """<?xml version="1.0"?><!DOCTYPE corporations [<!ENTITY x "y">]><corporations/>""";
        Assert.Throws<System.Xml.XmlException>(() => CorporationXmlParser.Parse(xml));
    }
}
