using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace HoujinBangou;

/// <summary>Web-API の XML 応答（type=12）を <see cref="CorporationsResponse"/> に変換する。</summary>
public static class CorporationXmlParser {
    private static readonly XmlReaderSettings ReaderSettings = new() {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
    };

    /// <summary>XML 文字列を解析する。</summary>
    public static CorporationsResponse Parse(string xml) {
        using var reader = XmlReader.Create(new StringReader(xml), ReaderSettings);
        return Parse(XDocument.Load(reader));
    }

    /// <summary>XML ストリームを解析する（文字コードは XML 宣言に従う）。</summary>
    public static CorporationsResponse Parse(Stream stream) {
        using var reader = XmlReader.Create(stream, ReaderSettings);
        return Parse(XDocument.Load(reader));
    }

    /// <summary>ストリームを非同期に読み込んで解析する。</summary>
    public static async Task<CorporationsResponse> ParseAsync(Stream stream, CancellationToken cancellationToken = default) {
        var settings = ReaderSettings.Clone();
        settings.Async = true;
        using var reader = XmlReader.Create(stream, settings);
        var doc = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken).ConfigureAwait(false);
        return Parse(doc);
    }

    private static CorporationsResponse Parse(XDocument doc) {
        var root = doc.Root ?? throw new FormatException("XML にルート要素がありません。");
        if (root.Name.LocalName != "corporations") {
            throw new FormatException($"ルート要素が corporations ではありません: {root.Name.LocalName}");
        }

        return new CorporationsResponse {
            LastUpdateDate = Date(root, "lastUpdateDate"),
            Count = Int(root, "count"),
            DivideNumber = Int(root, "divideNumber"),
            DivideSize = Int(root, "divideSize"),
            Corporations = root.Elements().Where(e => e.Name.LocalName == "corporation").Select(ParseCorporation).ToList(),
        };
    }

    internal static Corporation ParseCorporation(XElement e) => new() {
        SequenceNumber = Int(e, "sequenceNumber"),
        CorporateNumber = Str(e, "corporateNumber") ?? "",
        Process = Str(e, "process") ?? "",
        Correct = Flag(e, "correct"),
        UpdateDate = Date(e, "updateDate"),
        ChangeDate = Date(e, "changeDate"),
        Name = Str(e, "name"),
        NameImageId = Str(e, "nameImageId"),
        Kind = Str(e, "kind"),
        PrefectureName = Str(e, "prefectureName"),
        CityName = Str(e, "cityName"),
        StreetNumber = Str(e, "streetNumber"),
        AddressImageId = Str(e, "addressImageId"),
        PrefectureCode = Str(e, "prefectureCode"),
        CityCode = Str(e, "cityCode"),
        PostCode = Str(e, "postCode"),
        AddressOutside = Str(e, "addressOutside"),
        AddressOutsideImageId = Str(e, "addressOutsideImageId"),
        CloseDate = Date(e, "closeDate"),
        CloseCause = Str(e, "closeCause"),
        SuccessorCorporateNumber = Str(e, "successorCorporateNumber"),
        ChangeCause = Str(e, "changeCause"),
        AssignmentDate = Date(e, "assignmentDate"),
        Latest = Flag(e, "latest"),
        EnName = Str(e, "enName"),
        EnPrefectureName = Str(e, "enPrefectureName"),
        EnCityName = Str(e, "enCityName"),
        EnAddressOutside = Str(e, "enAddressOutside"),
        Furigana = Str(e, "furigana"),
        Hihyoji = Flag(e, "hihyoji"),
    };

    private static string? Str(XElement parent, string name) {
        var value = parent.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int Int(XElement parent, string name) {
        var s = Str(parent, name);
        if (s is null) {
            return 0;
        }

        return int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"{name} が数値ではありません: {s}");
    }

    private static bool Flag(XElement parent, string name) => Str(parent, name)?.Trim() == "1";

    private static DateOnly? Date(XElement parent, string name) {
        var s = Str(parent, name)?.Trim();
        if (s is null) {
            return null;
        }

        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new FormatException($"{name} の日付形式が不正です: {s}");
    }
}
