namespace HoujinBangou;

/// <summary>検索条件の法人種別（kind パラメータ。最大 4 件まで指定可能）。</summary>
public enum CorporationCategory {
    /// <summary>01: 国の機関。</summary>
    NationalOrgan = 1,
    /// <summary>02: 地方公共団体。</summary>
    LocalGovernment = 2,
    /// <summary>03: 設立登記法人。</summary>
    RegisteredCorporation = 3,
    /// <summary>04: 外国会社等・その他。</summary>
    Other = 4,
}

/// <summary>商号又は名称の検索方式（mode パラメータ）。</summary>
public enum NameSearchMode {
    /// <summary>1: 前方一致（API の既定値）。</summary>
    Prefix = 1,
    /// <summary>2: 部分一致。</summary>
    Partial = 2,
}

/// <summary>商号又は名称の検索対象（target パラメータ）。</summary>
public enum NameSearchTarget {
    /// <summary>1: JIS 第一・第二水準であいまい検索（API の既定値）。</summary>
    Fuzzy = 1,
    /// <summary>2: JIS 第一～第四水準で完全一致検索。</summary>
    Exact = 2,
    /// <summary>3: 英語表記で検索。</summary>
    English = 3,
}

/// <summary>取得期間指定（/diff）の条件。</summary>
public sealed record DiffQuery {
    /// <summary>取得期間の最大日数。開始日と終了日の両方を含めて数える（超えると API はエラーコード 031 を返す）。</summary>
    public const int MaxPeriodDays = 50;

    /// <summary>取得期間開始日（必須。2015-12-01 以降）。</summary>
    public required DateOnly From { get; init; }
    /// <summary>取得期間終了日（必須。開始日を含めて <see cref="MaxPeriodDays"/> 日以内）。</summary>
    public required DateOnly To { get; init; }
    /// <summary>所在地（都道府県コード 2 桁、または都道府県+市区町村コード 5 桁。国外は 99）。</summary>
    public string? Address { get; init; }
    /// <summary>法人種別（最大 4 件）。</summary>
    public IReadOnlyCollection<CorporationCategory>? Kinds { get; init; }
    /// <summary>分割番号（1 始まり）。</summary>
    public int Divide { get; init; } = 1;
}

/// <summary>法人名指定（/name）の条件。</summary>
public sealed record NameQuery {
    /// <summary>商号又は名称（必須）。</summary>
    public required string Name { get; init; }
    /// <summary>検索方式。null なら API の既定（前方一致）。</summary>
    public NameSearchMode? Mode { get; init; }
    /// <summary>検索対象。null なら API の既定（あいまい検索）。</summary>
    public NameSearchTarget? Target { get; init; }
    /// <summary>所在地（都道府県コード 2 桁、または 5 桁）。</summary>
    public string? Address { get; init; }
    /// <summary>法人種別（最大 4 件）。</summary>
    public IReadOnlyCollection<CorporationCategory>? Kinds { get; init; }
    /// <summary>変更履歴を含めるか。null なら API の既定（含めない）。</summary>
    public bool? IncludeHistory { get; init; }
    /// <summary>登記記録の閉鎖等を含めるか。null なら API の既定（含める）。</summary>
    public bool? IncludeClosed { get; init; }
    /// <summary>法人番号指定年月日の開始日（2015-10-05 以降）。</summary>
    public DateOnly? AssignedFrom { get; init; }
    /// <summary>法人番号指定年月日の終了日。</summary>
    public DateOnly? AssignedTo { get; init; }
    /// <summary>分割番号（1 始まり）。</summary>
    public int Divide { get; init; } = 1;
}
