namespace HoujinBangou;

/// <summary>Web-API のコード値と名称の対応表（Web-API 機能仕様 Ver.4 より）。</summary>
public static class CodeTables
{
    /// <summary>処理区分（process）。</summary>
    public static IReadOnlyDictionary<string, string> Process { get; } = new Dictionary<string, string>
    {
        ["01"] = "新規",
        ["11"] = "商号又は名称の変更",
        ["12"] = "国内所在地の変更",
        ["13"] = "国外所在地の変更",
        ["21"] = "登記記録の閉鎖等",
        ["22"] = "登記記録の復活等",
        ["71"] = "吸収合併",
        ["72"] = "吸収合併無効",
        ["81"] = "商号の登記の抹消",
        ["99"] = "削除",
    };

    /// <summary>法人種別（kind）。</summary>
    public static IReadOnlyDictionary<string, string> Kind { get; } = new Dictionary<string, string>
    {
        ["101"] = "国の機関",
        ["201"] = "地方公共団体",
        ["301"] = "株式会社",
        ["302"] = "有限会社",
        ["303"] = "合名会社",
        ["304"] = "合資会社",
        ["305"] = "合同会社",
        ["399"] = "その他の設立登記法人",
        ["401"] = "外国会社等",
        ["499"] = "その他",
    };

    /// <summary>登記記録の閉鎖等の事由（closeCause）。</summary>
    public static IReadOnlyDictionary<string, string> CloseCause { get; } = new Dictionary<string, string>
    {
        ["01"] = "清算の結了等",
        ["11"] = "合併による解散等",
        ["21"] = "登記官による閉鎖",
        ["31"] = "その他の清算の結了等",
    };

    /// <summary>
    /// 法人種別（kind、3 桁）を検索条件の区分（01〜04）に対応させる。
    /// 1xx 国の機関、2xx 地方公共団体、3xx 設立登記法人、4xx 外国会社等・その他。該当しなければ null。
    /// </summary>
    public static CorporationCategory? GetCategory(string? kind) => kind is { Length: 3 } ? kind[0] switch
    {
        '1' => CorporationCategory.NationalOrgan,
        '2' => CorporationCategory.LocalGovernment,
        '3' => CorporationCategory.RegisteredCorporation,
        '4' => CorporationCategory.Other,
        _ => null,
    } : null;
}
