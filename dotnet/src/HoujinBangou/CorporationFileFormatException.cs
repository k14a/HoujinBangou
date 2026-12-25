namespace HoujinBangou;

/// <summary><see cref="CorporationFile"/> がファイルを読めなかった理由。</summary>
public enum CorporationFileError {
    /// <summary>一括ファイルではない（別の種類のファイル、一覧ファイル、別のソフトで保存し直したファイルなど）。</summary>
    NotBulkFile,
    /// <summary>空、途中で切れている、または壊れている。</summary>
    Corrupted,
}

/// <summary>指定されたファイルが、国税庁の一括ファイルとして読めないときの例外。</summary>
public sealed class CorporationFileFormatException(string message, CorporationFileError error, Exception? innerException = null)
    : FormatException(message, innerException) {
    /// <summary>読めなかった理由。</summary>
    public CorporationFileError Error { get; } = error;
}
