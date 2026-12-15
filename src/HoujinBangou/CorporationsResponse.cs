namespace HoujinBangou;

/// <summary>Web-API の応答 1 回分（応答 XML の <c>corporations</c> 要素）。</summary>
public sealed record CorporationsResponse {
    /// <summary>最終更新年月日。</summary>
    public DateOnly? LastUpdateDate { get; init; }
    /// <summary>総件数（分割された全ファイル分）。</summary>
    public int Count { get; init; }
    /// <summary>分割番号（1 始まり）。</summary>
    public int DivideNumber { get; init; }
    /// <summary>分割数。</summary>
    public int DivideSize { get; init; }
    /// <summary>この応答に含まれる法人情報。</summary>
    public IReadOnlyList<Corporation> Corporations { get; init; } = [];

    /// <summary>まだ取得していない分割ファイルがあるかどうか。</summary>
    public bool HasNextDivision => this.DivideNumber < this.DivideSize;
}
