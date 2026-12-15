namespace HoujinBangou;

/// <summary>
/// 法人情報 1 件（応答 XML の <c>corporation</c> 要素）。
/// プロパティ名・順序は Web-API Ver.4 の XML 要素名に合わせている。
/// コード値は API の値（文字列）のまま保持する。意味は <see cref="CodeTables"/> を参照。
/// </summary>
public sealed record Corporation
{
    /// <summary>一連番号（分割された全ファイルを通した連番）。</summary>
    public int SequenceNumber { get; init; }
    /// <summary>法人番号（13 桁）。</summary>
    public string CorporateNumber { get; init; } = "";
    /// <summary>処理区分（01 新規, 11 商号又は名称の変更 など）。</summary>
    public string Process { get; init; } = "";
    /// <summary>訂正区分（true: 訂正）。</summary>
    public bool Correct { get; init; }
    /// <summary>更新年月日。</summary>
    public DateOnly? UpdateDate { get; init; }
    /// <summary>変更年月日。</summary>
    public DateOnly? ChangeDate { get; init; }
    /// <summary>商号又は名称。</summary>
    public string? Name { get; init; }
    /// <summary>商号又は名称イメージID。</summary>
    public string? NameImageId { get; init; }
    /// <summary>法人種別（301 株式会社 など）。</summary>
    public string? Kind { get; init; }
    /// <summary>国内所在地（都道府県）。</summary>
    public string? PrefectureName { get; init; }
    /// <summary>国内所在地（市区町村）。</summary>
    public string? CityName { get; init; }
    /// <summary>国内所在地（丁目番地等）。</summary>
    public string? StreetNumber { get; init; }
    /// <summary>国内所在地イメージID。</summary>
    public string? AddressImageId { get; init; }
    /// <summary>都道府県コード（JIS X 0401）。</summary>
    public string? PrefectureCode { get; init; }
    /// <summary>市区町村コード（JIS X 0402）。</summary>
    public string? CityCode { get; init; }
    /// <summary>郵便番号。</summary>
    public string? PostCode { get; init; }
    /// <summary>国外所在地。</summary>
    public string? AddressOutside { get; init; }
    /// <summary>国外所在地イメージID。</summary>
    public string? AddressOutsideImageId { get; init; }
    /// <summary>登記記録の閉鎖等年月日。</summary>
    public DateOnly? CloseDate { get; init; }
    /// <summary>登記記録の閉鎖等の事由（01 清算の結了等 など）。</summary>
    public string? CloseCause { get; init; }
    /// <summary>承継先法人番号。</summary>
    public string? SuccessorCorporateNumber { get; init; }
    /// <summary>変更事由の詳細。</summary>
    public string? ChangeCause { get; init; }
    /// <summary>法人番号指定年月日。</summary>
    public DateOnly? AssignmentDate { get; init; }
    /// <summary>最新履歴（true: 最新情報, false: 過去情報）。</summary>
    public bool Latest { get; init; }
    /// <summary>商号又は名称（英語表記）。</summary>
    public string? EnName { get; init; }
    /// <summary>国内所在地（都道府県）（英語表記）。</summary>
    public string? EnPrefectureName { get; init; }
    /// <summary>国内所在地（市区町村丁目番地等）（英語表記）。</summary>
    public string? EnCityName { get; init; }
    /// <summary>国外所在地（英語表記）。</summary>
    public string? EnAddressOutside { get; init; }
    /// <summary>フリガナ。</summary>
    public string? Furigana { get; init; }
    /// <summary>検索対象除外（true: 検索対象除外）。Ver.4 で追加。</summary>
    public bool Hihyoji { get; init; }
}
