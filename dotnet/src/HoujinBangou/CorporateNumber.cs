namespace HoujinBangou;

/// <summary>法人番号（13 桁）の形式・チェックデジットの検証。</summary>
public static class CorporateNumber {
    /// <summary>
    /// 13 桁の半角数字で、先頭 1 桁のチェックデジットが正しいかどうかを返す。
    /// </summary>
    public static bool IsValid(string? number) {
        if (number is null || !IsThirteenDigits(number)) {
            return false;
        }

        return number[0] - '0' == ComputeCheckDigit(number.AsSpan(1));
    }

    /// <summary>
    /// 基礎番号（12 桁）からチェックデジットを計算する。
    /// 計算式: 9 − (Σ Pn × Qn mod 9)。Pn は基礎番号の下から n 桁目、Qn は n が奇数なら 1、偶数なら 2。
    /// </summary>
    public static int ComputeCheckDigit(ReadOnlySpan<char> baseNumber) {
        if (baseNumber.Length != 12) {
            throw new ArgumentException("基礎番号は 12 桁で指定してください。", nameof(baseNumber));
        }

        var sum = 0;
        for (var n = 1; n <= 12; n++) {
            var c = baseNumber[12 - n];
            if (!IsAsciiDigit(c)) {
                throw new ArgumentException("基礎番号は半角数字で指定してください。", nameof(baseNumber));
            }

            sum += (c - '0') * (n % 2 == 1 ? 1 : 2);
        }
        return 9 - sum % 9;
    }

    /// <summary>13 桁の半角数字か（チェックデジットは見ない）。</summary>
    internal static bool IsThirteenDigits(string? s) => s is { Length: 13 } && !s.AsSpan().ContainsAnyExceptInRange('0', '9');

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
}
